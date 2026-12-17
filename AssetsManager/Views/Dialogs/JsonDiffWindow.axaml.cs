using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Highlighting.Xshd;
using AvaloniaEdit.Rendering;
using DiffPlex;
using DiffPlex.DiffBuilder;
using DiffPlex.DiffBuilder.Model;
using AssetsManager.Services.Formatting;
using AssetsManager.Utils;
using AssetsManager.Views.Dialogs.Controls;

namespace AssetsManager.Views.Dialogs
{
    public partial class JsonDiffWindow : Window
    {
        private static readonly IDiffer DifferEngine = new Differ();
        private static IHighlightingDefinition _jsonHighlighting;

        private static readonly IBrush CaretBrush = new SolidColorBrush(Color.Parse("#38BDF8"));
        private static readonly IBrush LinkForegroundBrush = new SolidColorBrush(Color.Parse("#58A6FF"));

        private readonly JsonFormatterService _jsonFormatterService = new();
        private SideBySideDiffModel _originalDiffModel;
        private DiffPaneModel _unifiedModel;
        private List<int> _diffLines = new();
        private ScrollViewer _oldScrollViewer;
        private ScrollViewer _newScrollViewer;
        private ScrollViewer _unifiedScrollViewer;

        private string _oldText = string.Empty;
        private string _newText = string.Empty;
        private bool _isInlineMode;
        private bool _isInitialComparison;
        private bool _isSyncing;
        private int _lastAbsoluteLine = 1;
        private bool _hasPendingRestore;
        private int? _pendingRestoreLine;
        private double? _pendingRestorePercentage;

        private List<(string oldText, string newText, string oldPath, string newPath)> _batchItems;
        private int _batchIndex;

        public JsonDiffWindow()
        {
            InitializeComponent();
            LoadJsonSyntaxHighlighting();
            HookEditorEvents();
            DiffMinimap.ScrollPercentageRequested += ScrollToPercentage;
            KeyDown += JsonDiffWindow_KeyDown;
            Opened += JsonDiffWindow_Opened;
            LayoutUpdated += JsonDiffWindow_LayoutUpdated;
            Closed += (_, _) => Cleanup();
        }

        public void Initialize(string title, string oldText, string newText, string oldLabel = null, string newLabel = null)
        {
            _ = InitializeAsync(title, oldText, newText, oldLabel, newLabel);
        }

        public Task InitializeAsync(string title, string oldText, string newText, string oldLabel = null, string newLabel = null)
        {
            _batchItems = null;
            BatchFilesPanel.IsVisible = false;
            return LoadDiffAsync(oldText, newText, oldLabel ?? title, newLabel ?? title);
        }

        public async Task LoadBatchAsync(List<(string oldText, string newText, string oldPath, string newPath)> items, int startIndex = 0)
        {
            if (items == null || items.Count == 0) return;
            _batchItems = items;
            _batchIndex = Math.Clamp(startIndex, 0, items.Count - 1);
            BatchFilesPanel.IsVisible = items.Count > 1;
            await LoadCurrentBatchItemAsync();
        }

        private async Task LoadCurrentBatchItemAsync()
        {
            if (_batchItems == null || _batchItems.Count == 0) return;
            TxtBatchCounter.Text = $"{_batchIndex + 1} / {_batchItems.Count}";
            var item = _batchItems[_batchIndex];
            await LoadDiffAsync(item.oldText, item.newText, item.oldPath, item.newPath);
        }

        private async Task LoadDiffAsync(string oldText, string newText, string oldFileName, string newFileName)
        {
            _oldText = oldText ?? string.Empty;
            _newText = newText ?? string.Empty;
            _originalDiffModel = null;
            _unifiedModel = null;

            Title = "Text Comparison";
            OldFileNameLabel.Text = oldFileName ?? "OLD";
            NewFileNameLabel.Text = newFileName ?? "NEW";
            UnifiedFileNameLabel.Text = newFileName ?? oldFileName ?? "UNIFIED";

            TxtOldSize.Text = FormatUtils.FormatSize(Encoding.UTF8.GetByteCount(_oldText));
            TxtNewSize.Text = FormatUtils.FormatSize(Encoding.UTF8.GetByteCount(_newText));

            _isInitialComparison = string.IsNullOrEmpty(_oldText) && !string.IsNullOrEmpty(_newText);
            InitialComparisonOverlay.IsVisible = _isInitialComparison;

            var (model, ins, del, mod) = await Task.Run(() =>
            {
                if (_isInitialComparison) return ((SideBySideDiffModel)null, 0, 0, 0);
                var built = new SideBySideDiffBuilder(DifferEngine).BuildDiffModel(_oldText, _newText, false);
                var counts = ComputeInsightCounts(built);
                return (built, counts.Insertions, counts.Deletions, counts.Modifications);
            });

            _originalDiffModel = model;
            TxtInsertionsCount.Text = ins.ToString();
            TxtDeletionsCount.Text = del.ToString();
            TxtModificationsCount.Text = mod.ToString();
            await UpdateDiffViewAsync(percentageToRestore: null, explicitLine: null);
        }

        internal static (int Insertions, int Deletions, int Modifications) ComputeInsightCounts(SideBySideDiffModel model)
        {
            if (model == null) return (0, 0, 0);

            int ins = 0, del = 0, oldMod = 0, newMod = 0;
            foreach (var line in model.NewText.Lines)
            {
                if (line.Type == ChangeType.Inserted) ins++;
                else if (line.Type == ChangeType.Modified) newMod++;
            }
            foreach (var line in model.OldText.Lines)
            {
                if (line.Type == ChangeType.Deleted) del++;
                else if (line.Type == ChangeType.Modified) oldMod++;
            }

            return (ins, del, Math.Max(oldMod, newMod));
        }

        private async Task UpdateDiffViewAsync(double? percentageToRestore, int? explicitLine)
        {
            if (_isInlineMode)
                await RenderInlineViewAsync(percentageToRestore, explicitLine);
            else
                await RenderSideBySideViewAsync(percentageToRestore, explicitLine);
        }

        private async Task RenderSideBySideViewAsync(double? percentageToRestore, int? explicitLine)
        {
            bool hideUnchanged = BtnHideUnchanged.IsChecked == true;
            bool showIns = BtnFilterIns.IsChecked == true;
            bool showDel = BtnFilterDel.IsChecked == true;
            bool showMod = BtnFilterMod.IsChecked == true;
            bool isInitial = _isInitialComparison;
            var existingModel = _originalDiffModel;
            string oldText = _oldText;
            string newText = _newText;

            var prepared = await Task.Run(() =>
            {
                var baseModel = existingModel ?? new SideBySideDiffBuilder(DifferEngine).BuildDiffModel(oldText, newText, false);
                var modelToShow = hideUnchanged ? FilterSideBySideModel(baseModel, showIns, showDel, showMod) : baseModel;
                string[] oldArr = oldText.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
                string[] newArr = newText.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
                string normalizedOld = _jsonFormatterService.NormalizeTextForAlignment(modelToShow.OldText, oldArr);
                string normalizedNew = _jsonFormatterService.NormalizeTextForAlignment(modelToShow.NewText, newArr);
                var diffLines = ComputeDiffLines(modelToShow, null, isInitial);
                var oldSpans = isInitial ? new List<DiffMinimapControl.MinimapSpan>() : DiffMinimapControl.BuildSpans(modelToShow.OldText.Lines);
                var newSpans = isInitial ? new List<DiffMinimapControl.MinimapSpan>() : DiffMinimapControl.BuildSpans(modelToShow.NewText.Lines);
                return (baseModel, modelToShow, normalizedOld, normalizedNew, diffLines, oldSpans, newSpans);
            });

            _originalDiffModel = prepared.baseModel;
            _diffLines = prepared.diffLines;

            OldEditor.Document = new TextDocument(prepared.normalizedOld);
            NewEditor.Document = new TextDocument(prepared.normalizedNew);

            ApplySideBySideHighlighting(prepared.modelToShow);
            DiffMinimap.SetPrecomputedSideBySideSpans(
                prepared.oldSpans,
                prepared.modelToShow.OldText.Lines.Count,
                prepared.newSpans,
                prepared.modelToShow.NewText.Lines.Count,
                isInitial);

            ScheduleRestorePosition(explicitLine, percentageToRestore);
        }

        private async Task RenderInlineViewAsync(double? percentageToRestore, int? explicitLine)
        {
            bool hideUnchanged = BtnHideUnchanged.IsChecked == true;
            bool showIns = BtnFilterIns.IsChecked == true;
            bool showDel = BtnFilterDel.IsChecked == true;
            bool showMod = BtnFilterMod.IsChecked == true;
            bool isInitial = _isInitialComparison;
            var existingUnified = _unifiedModel;
            string oldText = _oldText;
            string newText = _newText;

            var prepared = await Task.Run(() =>
            {
                var baseUnified = existingUnified ?? new InlineDiffBuilder(DifferEngine).BuildDiffModel(oldText, newText);
                var linesToShow = hideUnchanged
                    ? baseUnified.Lines.Where(l =>
                    {
                        if (l.Type == ChangeType.Unchanged) return false;
                        if (l.Type == ChangeType.Inserted && !showIns) return false;
                        if (l.Type == ChangeType.Deleted && !showDel) return false;
                        if (l.Type == ChangeType.Modified && !showMod) return false;
                        return true;
                    }).ToList()
                    : baseUnified.Lines;

                string combined = string.Join(Environment.NewLine, linesToShow.Select(l => l.Text ?? string.Empty));
                var diffLines = ComputeDiffLines(null, linesToShow, isInitial);
                var spans = isInitial ? new List<DiffMinimapControl.MinimapSpan>() : DiffMinimapControl.BuildSpans(linesToShow);
                return (baseUnified, linesToShow, combined, diffLines, spans);
            });

            _unifiedModel = prepared.baseUnified;
            _diffLines = prepared.diffLines;

            UnifiedEditor.Document = new TextDocument(prepared.combined);
            ReplaceDiffBackgroundRenderer(
                UnifiedEditor.TextArea.TextView.BackgroundRenderers,
                isInitial ? null : new AvaloniaUnifiedDiffBackgroundRenderer(prepared.linesToShow));
            UnifiedEditor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);

            DiffMinimap.SetPrecomputedUnifiedSpans(prepared.spans, prepared.linesToShow.Count, isInitial);

            ScheduleRestorePosition(explicitLine, percentageToRestore);
        }

        private void ApplySideBySideHighlighting(SideBySideDiffModel model)
        {
            bool wordLevel = BtnWordLevel.IsChecked == true;
            ReplaceDiffBackgroundRenderer(
                OldEditor.TextArea.TextView.BackgroundRenderers,
                new AvaloniaDiffBackgroundRenderer(model, wordLevel, isOldEditor: true));
            ReplaceDiffBackgroundRenderer(
                NewEditor.TextArea.TextView.BackgroundRenderers,
                _isInitialComparison ? null : new AvaloniaDiffBackgroundRenderer(model, wordLevel, isOldEditor: false));

            OldEditor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
            NewEditor.TextArea.TextView.InvalidateLayer(KnownLayer.Background);
        }

        // Preserve AvaloniaEdit's built-in renderers (e.g. CurrentLineHighlightRenderer) and draw diff fills underneath them.
        internal static void ReplaceDiffBackgroundRenderer(IList<IBackgroundRenderer> renderers, IBackgroundRenderer nextDiffRenderer)
        {
            for (int i = renderers.Count - 1; i >= 0; i--)
            {
                if (renderers[i] is AvaloniaDiffBackgroundRenderer or AvaloniaUnifiedDiffBackgroundRenderer)
                {
                    renderers.RemoveAt(i);
                }
            }

            if (nextDiffRenderer != null)
            {
                renderers.Insert(0, nextDiffRenderer);
            }
        }

        private SideBySideDiffModel FilterSideBySideModel(SideBySideDiffModel original)
            => FilterSideBySideModel(original, BtnFilterIns.IsChecked == true, BtnFilterDel.IsChecked == true, BtnFilterMod.IsChecked == true);

        internal static SideBySideDiffModel FilterSideBySideModel(SideBySideDiffModel original, bool showIns, bool showDel, bool showMod)
        {
            var filtered = new SideBySideDiffModel();
            int count = Math.Min(original.OldText.Lines.Count, original.NewText.Lines.Count);
            for (int i = 0; i < count; i++)
            {
                var oldLine = original.OldText.Lines[i];
                var newLine = original.NewText.Lines[i];
                if (oldLine.Type == ChangeType.Unchanged && newLine.Type == ChangeType.Unchanged) continue;

                bool keep = false;
                if (oldLine.Type == ChangeType.Deleted || newLine.Type == ChangeType.Deleted) keep = showDel;
                else if (oldLine.Type == ChangeType.Inserted || newLine.Type == ChangeType.Inserted) keep = showIns;
                else if (oldLine.Type == ChangeType.Modified || newLine.Type == ChangeType.Modified) keep = showMod;

                if (keep)
                {
                    filtered.OldText.Lines.Add(oldLine);
                    filtered.NewText.Lines.Add(newLine);
                }
            }
            return filtered;
        }

        internal static List<int> ComputeDiffLines(SideBySideDiffModel sbsModel, IList<DiffPiece> unifiedLines, bool isInitialComparison)
        {
            var result = new List<int>();
            if (isInitialComparison) return result;

            var lines = sbsModel?.NewText.Lines ?? unifiedLines;
            if (lines == null) return result;

            int count = sbsModel != null
                ? Math.Min(sbsModel.OldText.Lines.Count, sbsModel.NewText.Lines.Count)
                : lines.Count;

            for (int i = 0; i < count; i++)
            {
                bool isChange = sbsModel != null
                    ? (sbsModel.OldText.Lines[i].Type != ChangeType.Unchanged && sbsModel.OldText.Lines[i].Type != ChangeType.Imaginary) ||
                      (sbsModel.NewText.Lines[i].Type != ChangeType.Unchanged && sbsModel.NewText.Lines[i].Type != ChangeType.Imaginary)
                    : (lines[i].Type != ChangeType.Unchanged && lines[i].Type != ChangeType.Imaginary);

                if (isChange)
                {
                    bool isStart = i == 0 || (sbsModel != null
                        ? sbsModel.OldText.Lines[i].Type != sbsModel.OldText.Lines[i - 1].Type || sbsModel.NewText.Lines[i].Type != sbsModel.NewText.Lines[i - 1].Type
                        : lines[i].Type != lines[i - 1].Type);
                    if (isStart) result.Add(i + 1);
                }
            }

            return result;
        }

        internal static (int? Line, double? Percentage) ResolveRestoreTarget(int? explicitLine, double? percentage, IReadOnlyList<int> diffLines)
        {
            if (explicitLine.HasValue && explicitLine.Value > 0)
                return (explicitLine.Value, null);
            if (percentage.HasValue)
                return (null, percentage.Value);
            if (diffLines != null && diffLines.Count > 0)
                return (diffLines[0], null);
            return (null, null);
        }

        private void ScheduleRestorePosition(int? explicitLine, double? percentage)
        {
            _pendingRestoreLine = explicitLine;
            _pendingRestorePercentage = percentage;
            _hasPendingRestore = true;

            // Pre-position caret right away so TxtCurrentLine and highlight line start on the target line.
            var (targetLine, _) = ResolveRestoreTarget(explicitLine, percentage, _diffLines);
            if (targetLine.HasValue)
            {
                PrePositionCaret(targetLine.Value);
            }

            if (IsVisible)
            {
                if (_isInlineMode)
                {
                    UnifiedEditor.InvalidateMeasure();
                }
                else
                {
                    OldEditor.InvalidateMeasure();
                    NewEditor.InvalidateMeasure();
                }
                Dispatcher.UIThread.Post(TryApplyPendingRestore, DispatcherPriority.Render);
            }
        }

        private void PrePositionCaret(int lineNumber)
        {
            if (_isInlineMode)
            {
                int max = Math.Max(1, UnifiedEditor.Document?.LineCount ?? 1);
                int clamped = Math.Clamp(lineNumber, 1, max);
                UnifiedEditor.TextArea.Caret.Line = clamped;
                TxtCurrentLine.Text = $"Line {clamped:N0}";
                return;
            }

            int maxOld = Math.Max(1, OldEditor.Document?.LineCount ?? 1);
            int maxNew = Math.Max(1, NewEditor.Document?.LineCount ?? 1);
            int clampedOld = Math.Clamp(lineNumber, 1, maxOld);
            int clampedNew = Math.Clamp(lineNumber, 1, maxNew);
            OldEditor.TextArea.Caret.Line = clampedOld;
            NewEditor.TextArea.Caret.Line = clampedNew;
            TxtCurrentLine.Text = $"Line {clampedNew:N0}";
        }

        private void JsonDiffWindow_Opened(object sender, EventArgs e)
        {
            if (_hasPendingRestore)
            {
                Dispatcher.UIThread.Post(TryApplyPendingRestore, DispatcherPriority.Render);
            }
            else
            {
                (_isInlineMode ? UnifiedEditor : NewEditor).TextArea.Focus();
            }
        }

        private void JsonDiffWindow_LayoutUpdated(object sender, EventArgs e)
        {
            if (!_hasPendingRestore || !IsVisible) return;

            if (AreActiveEditorsReadyForScroll())
            {
                TryApplyPendingRestore();
            }
        }

        private bool AreActiveEditorsReadyForScroll()
        {
            if (_isInlineMode)
            {
                return IsEditorReadyForScroll(UnifiedEditor);
            }

            return IsEditorReadyForScroll(OldEditor) && IsEditorReadyForScroll(NewEditor);
        }

        private bool IsEditorReadyForScroll(TextEditor editor)
        {
            var sv = GetScrollViewer(editor);
            if (sv == null || sv.Viewport.Height <= 0) return false;
            int lineCount = editor.Document?.LineCount ?? 0;
            return lineCount <= 1 || sv.Extent.Height > 0;
        }

        private void TryApplyPendingRestore()
        {
            if (!_hasPendingRestore || !IsVisible || !AreActiveEditorsReadyForScroll()) return;

            int? explicitLine = _pendingRestoreLine;
            double? percentage = _pendingRestorePercentage;
            _hasPendingRestore = false;

            RestorePosition(explicitLine, percentage);
            UpdateMinimapViewport();
        }

        private void RestorePosition(int? explicitLine, double? percentage)
        {
            var (targetLine, targetPct) = ResolveRestoreTarget(explicitLine, percentage, _diffLines);
            if (targetLine.HasValue)
            {
                ScrollToLine(targetLine.Value);
            }
            else if (targetPct.HasValue)
            {
                ScrollToPercentage(targetPct.Value);
            }
        }

        private void LoadJsonSyntaxHighlighting()
        {
            try
            {
                if (_jsonHighlighting == null)
                {
                    var asm = Assembly.GetExecutingAssembly();
                    var resName = Array.Find(asm.GetManifestResourceNames(), n => n.EndsWith("JsonSyntaxHighlighting.xshd", StringComparison.OrdinalIgnoreCase));
                    if (resName != null)
                    {
                        using var stream = asm.GetManifestResourceStream(resName);
                        if (stream != null)
                        {
                            using var reader = XmlReader.Create(stream);
                            _jsonHighlighting = HighlightingLoader.Load(reader, HighlightingManager.Instance);
                        }
                    }
                }

                if (_jsonHighlighting != null)
                {
                    OldEditor.SyntaxHighlighting = _jsonHighlighting;
                    NewEditor.SyntaxHighlighting = _jsonHighlighting;
                    UnifiedEditor.SyntaxHighlighting = _jsonHighlighting;
                }
            }
            catch { }
        }

        private void HookEditorEvents()
        {
            ConfigureEditorCaret(OldEditor);
            ConfigureEditorCaret(NewEditor);
            ConfigureEditorCaret(UnifiedEditor);

            OldEditor.TextArea.TextView.ScrollOffsetChanged += OldEditor_ScrollOffsetChanged;
            NewEditor.TextArea.TextView.ScrollOffsetChanged += NewEditor_ScrollOffsetChanged;
            UnifiedEditor.TextArea.TextView.ScrollOffsetChanged += (_, _) => { if (_isInlineMode) UpdateMinimapViewport(); };
            OldEditor.TextArea.Caret.PositionChanged += Caret_PositionChanged;
            NewEditor.TextArea.Caret.PositionChanged += Caret_PositionChanged;
            UnifiedEditor.TextArea.Caret.PositionChanged += Caret_PositionChanged;
        }

        private static void ConfigureEditorCaret(TextEditor editor)
        {
            editor.TextArea.Caret.CaretBrush = CaretBrush;
            editor.TextArea.TextView.LinkTextForegroundBrush = LinkForegroundBrush;
            editor.TextArea.TextView.LinkTextUnderline = false;
            editor.Options.AllowScrollBelowDocument = false;
            editor.Options.RequireControlModifierForHyperlinkClick = true;
        }

        private void OldEditor_ScrollOffsetChanged(object sender, EventArgs e)
        {
            SyncScroll(OldEditor, NewEditor);
            UpdateMinimapViewport();
        }

        private void NewEditor_ScrollOffsetChanged(object sender, EventArgs e)
        {
            SyncScroll(NewEditor, OldEditor);
            UpdateMinimapViewport();
        }

        private ScrollViewer GetScrollViewer(TextEditor editor)
        {
            if (editor == null) return null;
            if (ReferenceEquals(editor, OldEditor))
                return _oldScrollViewer ??= editor.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
            if (ReferenceEquals(editor, NewEditor))
                return _newScrollViewer ??= editor.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
            if (ReferenceEquals(editor, UnifiedEditor))
                return _unifiedScrollViewer ??= editor.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
            return editor.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
        }

        private void SyncScroll(TextEditor source, TextEditor target)
        {
            if (_isSyncing || source == null || target == null) return;
            _isSyncing = true;
            try
            {
                var srcSv = GetScrollViewer(source);
                var dstSv = GetScrollViewer(target);
                if (srcSv != null && dstSv != null)
                {
                    double maxY = Math.Max(0, dstSv.Extent.Height - dstSv.Viewport.Height);
                    double desiredY = Math.Clamp(srcSv.Offset.Y, 0, maxY);
                    if (Math.Abs(dstSv.Offset.Y - desiredY) > 0.5 || Math.Abs(dstSv.Offset.X - srcSv.Offset.X) > 0.5)
                    {
                        dstSv.Offset = new Vector(srcSv.Offset.X, desiredY);
                    }
                }
            }
            catch { }
            finally { _isSyncing = false; }
        }

        private void UpdateMinimapViewport()
        {
            var sv = GetScrollViewer(_isInlineMode ? UnifiedEditor : NewEditor);
            if (sv == null || sv.Extent.Height <= 0) return;

            double topRatio = sv.Offset.Y / sv.Extent.Height;
            double heightRatio = sv.Viewport.Height / sv.Extent.Height;
            DiffMinimap.UpdateViewport(topRatio, heightRatio);
        }

        private void Caret_PositionChanged(object sender, EventArgs e)
        {
            if (sender is AvaloniaEdit.Editing.Caret caret)
            {
                TxtCurrentLine.Text = $"Line {caret.Line:N0}";
            }
        }

        private int GetCurrentLine(TextEditor editor)
        {
            if (editor?.Document == null) return 1;
            int caretLine = editor.TextArea.Caret.Line;
            var tv = editor.TextArea.TextView;
            if (tv.VisualLines.Count > 0)
            {
                int first = tv.VisualLines[0].FirstDocumentLine.LineNumber;
                int last = tv.VisualLines[^1].LastDocumentLine.LineNumber;
                if (caretLine >= first && caretLine <= last && caretLine > 1) return caretLine;
                return first;
            }
            return Math.Max(1, caretLine);
        }

        private double GetScrollPercentage(TextEditor editor)
        {
            var sv = GetScrollViewer(editor);
            if (sv == null || sv.Extent.Height <= sv.Viewport.Height) return 0;
            return Math.Clamp(sv.Offset.Y / (sv.Extent.Height - sv.Viewport.Height), 0, 1);
        }

        public void ScrollToPercentage(double pct)
        {
            pct = Math.Clamp(pct, 0, 1);
            if (_isInlineMode)
            {
                var uSv = GetScrollViewer(UnifiedEditor);
                if (uSv != null)
                {
                    double max = Math.Max(0, uSv.Extent.Height - uSv.Viewport.Height);
                    uSv.Offset = new Vector(uSv.Offset.X, max * pct);
                }
                UpdateMinimapViewport();
                return;
            }

            _isSyncing = true;
            try
            {
                var oldSv = GetScrollViewer(OldEditor);
                var newSv = GetScrollViewer(NewEditor);
                if (oldSv != null)
                {
                    double maxOld = Math.Max(0, oldSv.Extent.Height - oldSv.Viewport.Height);
                    oldSv.Offset = new Vector(oldSv.Offset.X, maxOld * pct);
                }
                if (newSv != null)
                {
                    double maxNew = Math.Max(0, newSv.Extent.Height - newSv.Viewport.Height);
                    newSv.Offset = new Vector(newSv.Offset.X, maxNew * pct);
                }
            }
            finally { _isSyncing = false; }

            UpdateMinimapViewport();
        }

        public void ScrollToLine(int lineNumber)
        {
            if (lineNumber < 1) return;
            if (_isInlineMode)
            {
                int max = Math.Max(1, UnifiedEditor.Document?.LineCount ?? 1);
                int clamped = Math.Clamp(lineNumber, 1, max);
                UnifiedEditor.ScrollTo(clamped, 0);
                UnifiedEditor.TextArea.Caret.Location = new TextLocation(clamped, 1);
                UnifiedEditor.TextArea.Focus();
                TxtCurrentLine.Text = $"Line {clamped:N0}";
                UpdateMinimapViewport();
                return;
            }

            int maxOld = Math.Max(1, OldEditor.Document?.LineCount ?? 1);
            int maxNew = Math.Max(1, NewEditor.Document?.LineCount ?? 1);
            int clampedOld = Math.Clamp(lineNumber, 1, maxOld);
            int clampedNew = Math.Clamp(lineNumber, 1, maxNew);

            _isSyncing = true;
            try
            {
                OldEditor.ScrollTo(clampedOld, 0);
                NewEditor.ScrollTo(clampedNew, 0);
                OldEditor.TextArea.Caret.Location = new TextLocation(clampedOld, 1);
                NewEditor.TextArea.Caret.Location = new TextLocation(clampedNew, 1);
            }
            finally { _isSyncing = false; }
            NewEditor.TextArea.Focus();
            TxtCurrentLine.Text = $"Line {clampedNew:N0}";
            UpdateMinimapViewport();
        }

        private void JumpToNextDiff()
        {
            if (_diffLines.Count == 0) return;
            int current = GetCurrentLine(_isInlineMode ? UnifiedEditor : NewEditor);
            int next = _diffLines.FirstOrDefault(l => l > current);
            ScrollToLine(next > 0 ? next : _diffLines[0]);
        }

        private void JumpToPreviousDiff()
        {
            if (_diffLines.Count == 0) return;
            int current = GetCurrentLine(_isInlineMode ? UnifiedEditor : NewEditor);
            int prev = _diffLines.LastOrDefault(l => l < current);
            ScrollToLine(prev > 0 ? prev : _diffLines[^1]);
        }

        private void JumpToFirstByType(ChangeType type)
        {
            if (_isInlineMode)
            {
                if (_unifiedModel == null) return;
                for (int i = 0; i < _unifiedModel.Lines.Count; i++)
                {
                    if (_unifiedModel.Lines[i].Type == type) { ScrollToLine(i + 1); return; }
                }
                return;
            }

            if (_originalDiffModel == null) return;
            var model = BtnHideUnchanged.IsChecked == true ? FilterSideBySideModel(_originalDiffModel) : _originalDiffModel;
            var lines = type == ChangeType.Deleted ? model.OldText.Lines : model.NewText.Lines;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Type == type) { ScrollToLine(i + 1); return; }
            }
        }

        private async Task ApplySoloFilterAsync(bool ins, bool del, bool mod)
        {
            if (BtnHideUnchanged.IsChecked != true)
            {
                _lastAbsoluteLine = GetCurrentLine(_isInlineMode ? UnifiedEditor : NewEditor);
                BtnHideUnchanged.IsChecked = true;
            }
            BtnFilterIns.IsChecked = ins;
            BtnFilterDel.IsChecked = del;
            BtnFilterMod.IsChecked = mod;
            await UpdateDiffViewAsync(null, null);
        }

        private async void InsightInsertions_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed) await ApplySoloFilterAsync(true, false, false);
            else JumpToFirstByType(ChangeType.Inserted);
        }

        private async void InsightDeletions_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed) await ApplySoloFilterAsync(false, true, false);
            else JumpToFirstByType(ChangeType.Deleted);
        }

        private async void InsightModifications_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed) await ApplySoloFilterAsync(false, false, true);
            else JumpToFirstByType(ChangeType.Modified);
        }

        private async void SideBySideMode_Click(object sender, RoutedEventArgs e)
        {
            if (!_isInlineMode) return;
            double pct = GetScrollPercentage(UnifiedEditor);
            int line = GetCurrentLine(UnifiedEditor);
            _isInlineMode = false;
            SideBySideGrid.IsVisible = true;
            UnifiedDiffContainer.IsVisible = false;
            BtnWordLevel.IsEnabled = true;
            SetPill(BtnSideBySide, true);
            SetPill(BtnUnified, false);
            await UpdateDiffViewAsync(pct, line);
        }

        private async void UnifiedMode_Click(object sender, RoutedEventArgs e)
        {
            if (_isInlineMode) return;
            double pct = GetScrollPercentage(NewEditor);
            int line = GetCurrentLine(NewEditor);
            _isInlineMode = true;
            SideBySideGrid.IsVisible = false;
            UnifiedDiffContainer.IsVisible = true;
            BtnWordLevel.IsEnabled = false;
            SetPill(BtnSideBySide, false);
            SetPill(BtnUnified, true);
            await UpdateDiffViewAsync(pct, line);
        }

        private static void SetPill(Button btn, bool active)
        {
            if (active) { if (!btn.Classes.Contains("active")) btn.Classes.Add("active"); }
            else btn.Classes.Remove("active");
        }

        private async void FilterToggle_Click(object sender, RoutedEventArgs e)
        {
            if (BtnHideUnchanged.IsChecked != true)
            {
                _lastAbsoluteLine = GetCurrentLine(_isInlineMode ? UnifiedEditor : NewEditor);
                BtnHideUnchanged.IsChecked = true;
            }
            await UpdateDiffViewAsync(null, null);
        }

        private void PreviousDiff_Click(object sender, RoutedEventArgs e) => JumpToPreviousDiff();
        private void NextDiff_Click(object sender, RoutedEventArgs e) => JumpToNextDiff();

        private async void BtnPrevFile_Click(object sender, RoutedEventArgs e)
        {
            if (_batchItems != null && _batchIndex > 0)
            {
                _batchIndex--;
                await LoadCurrentBatchItemAsync();
            }
        }

        private async void BtnNextFile_Click(object sender, RoutedEventArgs e)
        {
            if (_batchItems != null && _batchIndex < _batchItems.Count - 1)
            {
                _batchIndex++;
                await LoadCurrentBatchItemAsync();
            }
        }

        private void WordWrap_Click(object sender, RoutedEventArgs e)
        {
            bool wrap = BtnWordWrap.IsChecked == true;
            int line = GetCurrentLine(_isInlineMode ? UnifiedEditor : NewEditor);
            OldEditor.WordWrap = wrap;
            NewEditor.WordWrap = wrap;
            UnifiedEditor.WordWrap = wrap;
            ScrollToLine(line);
        }

        private void WordLevel_Click(object sender, RoutedEventArgs e)
        {
            if (_isInlineMode || _originalDiffModel == null) return;
            var model = BtnHideUnchanged.IsChecked == true ? FilterSideBySideModel(_originalDiffModel) : _originalDiffModel;
            ApplySideBySideHighlighting(model);
        }

        private async void HideUnchanged_Click(object sender, RoutedEventArgs e)
        {
            if (BtnHideUnchanged.IsChecked == true)
            {
                _lastAbsoluteLine = GetCurrentLine(_isInlineMode ? UnifiedEditor : NewEditor);
                await UpdateDiffViewAsync(null, null);
            }
            else
            {
                await UpdateDiffViewAsync(null, _lastAbsoluteLine);
            }
        }

        private void JsonDiffWindow_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.F)
            {
                var target = _isInlineMode ? UnifiedEditor : (OldEditor.TextArea.IsFocused ? OldEditor : NewEditor);
                FindBar.Open(target);
                e.Handled = true;
                return;
            }
            if (e.KeyModifiers.HasFlag(KeyModifiers.Alt))
            {
                if (e.Key == Key.Down) { JumpToNextDiff(); e.Handled = true; }
                else if (e.Key == Key.Up) { JumpToPreviousDiff(); e.Handled = true; }
                else if (e.Key == Key.Right) { BtnNextFile_Click(null, null); e.Handled = true; }
                else if (e.Key == Key.Left) { BtnPrevFile_Click(null, null); e.Handled = true; }
            }
        }

        private void Cleanup()
        {
            Opened -= JsonDiffWindow_Opened;
            LayoutUpdated -= JsonDiffWindow_LayoutUpdated;
            OldEditor.TextArea.TextView.ScrollOffsetChanged -= OldEditor_ScrollOffsetChanged;
            NewEditor.TextArea.TextView.ScrollOffsetChanged -= NewEditor_ScrollOffsetChanged;
            OldEditor.TextArea.Caret.PositionChanged -= Caret_PositionChanged;
            NewEditor.TextArea.Caret.PositionChanged -= Caret_PositionChanged;
            UnifiedEditor.TextArea.Caret.PositionChanged -= Caret_PositionChanged;
            ReplaceDiffBackgroundRenderer(OldEditor.TextArea.TextView.BackgroundRenderers, null);
            ReplaceDiffBackgroundRenderer(NewEditor.TextArea.TextView.BackgroundRenderers, null);
            ReplaceDiffBackgroundRenderer(UnifiedEditor.TextArea.TextView.BackgroundRenderers, null);
            _oldScrollViewer = null;
            _newScrollViewer = null;
            _unifiedScrollViewer = null;
            _originalDiffModel = null;
            _unifiedModel = null;
        }
    }
}
