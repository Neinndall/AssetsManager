using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AssetsManager.Services.Core;
using AssetsManager.Services.Explorer;
using AssetsManager.Services.Explorer.Tree;
using AssetsManager.Services.Parsers;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Explorer;

namespace AssetsManager.Views.Controls.Explorer
{
    public partial class FilePreviewerControl : UserControl
    {
        public LogService LogService { get; set; }
        public CustomMessageBoxService CustomMessageBoxService { get; set; }
        public DirectoriesCreator DirectoriesCreator { get; set; }
        public ExplorerPreviewService ExplorerPreviewService { get; set; }
        public TreeUIManager TreeUIManager { get; set; }
        public ImageMergerService ImageMergerService { get; set; }
        public FileExplorerControl FileExplorer { get; set; }

        public FilePreviewerModel ViewModel { get; } = new();

        private static readonly IBrush LinkForegroundBrush = new SolidColorBrush(Color.Parse("#58A6FF"));
        private bool _initialized;

        public FilePreviewerControl()
        {
            InitializeComponent();
            CodeTextEditor.TextArea.TextView.LinkTextForegroundBrush = LinkForegroundBrush;
            CodeTextEditor.TextArea.TextView.LinkTextUnderline = false;
            CodeTextEditor.Options.RequireControlModifierForHyperlinkClick = true;
            DataContext = ViewModel;
            Loaded += FilePreviewerControl_Loaded;
            AddHandler(InputElement.KeyDownEvent, FilePreviewerControl_KeyDown, RoutingStrategies.Tunnel);
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;
            ViewModel.PinnedFilesManager.PinnedFiles.CollectionChanged += OnPinnedFilesChanged;
        }

        private void FilePreviewerControl_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyModifiers.HasFlag(KeyModifiers.Control) && e.Key == Key.F && ViewModel.IsTextEditorVisible)
            {
                FindBar.Open(CodeTextEditor);
                e.Handled = true;
            }
        }

        private void FilePreviewerControl_Loaded(object sender, RoutedEventArgs e)
        {
            EnsureInitialized();
            UpdateLayoutColumns();
        }

        private void EnsureInitialized()
        {
            if (_initialized || ExplorerPreviewService == null) return;
            ExplorerPreviewService.Initialize(PreviewImage, WebViewContainer, CodeTextEditor, ViewModel);
            _initialized = true;
        }

        private void OnPinnedFilesChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            Dispatcher.UIThread.Post(() =>
            {
                PinnedTabsBar.IsVisible = ViewModel.PinnedFilesManager.PinnedFiles.Count > 0;
            });
        }

        private void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(FilePreviewerModel.IsContentPreviewVisible) or nameof(FilePreviewerModel.IsImagePreviewVisible) or nameof(FilePreviewerModel.IsWelcomeVisible))
            {
                Dispatcher.UIThread.Post(UpdateLayoutColumns);
            }
        }

        private void UpdateLayoutColumns()
        {
            if (PreviewSplitGrid == null || PreviewSplitGrid.ColumnDefinitions.Count < 3) return;

            var contentColumn = PreviewSplitGrid.ColumnDefinitions[0];
            var splitterColumn = PreviewSplitGrid.ColumnDefinitions[1];
            var imageColumn = PreviewSplitGrid.ColumnDefinitions[2];

            bool hasContent = ViewModel.IsContentPreviewVisible;
            bool hasImage = ViewModel.IsImagePreviewVisible;

            if (hasContent && hasImage)
            {
                contentColumn.Width = new GridLength(1, GridUnitType.Star);
                splitterColumn.Width = new GridLength(4);
                imageColumn.Width = new GridLength(1, GridUnitType.Star);
                DualViewSplitter.IsVisible = true;
            }
            else if (hasImage)
            {
                contentColumn.Width = new GridLength(0);
                splitterColumn.Width = new GridLength(0);
                imageColumn.Width = new GridLength(1, GridUnitType.Star);
                DualViewSplitter.IsVisible = false;
            }
            else
            {
                contentColumn.Width = new GridLength(1, GridUnitType.Star);
                splitterColumn.Width = new GridLength(0);
                imageColumn.Width = new GridLength(0);
                DualViewSplitter.IsVisible = false;
            }
        }

        public async Task PreviewNodeAsync(FileSystemNodeModel node, bool explicitPin)
        {
            EnsureInitialized();
            if (node == null || ExplorerPreviewService == null) return;

            bool isContainer = FileSystemNodeModel.CanHaveChildren(node.Type) ||
                               node.Type == NodeType.AudioEvent ||
                               (node.Type == NodeType.SoundBank &&
                                SupportedFileTypes.IsExpandableAudioBank(node.Name) &&
                                node.Children.Count > 0);

            if (!isContainer)
            {
                ViewModel.PinnedFilesManager.PinFile(node, explicitPin);
            }

            await ExplorerPreviewService.ShowPreviewAsync(node);
            UpdateLayoutColumns();
        }

        private async void PinnedTab_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (e.Source is Visual v && (v is Button || v.FindAncestorOfType<Button>() != null)) return;
            if (sender is Control ctl && ctl.DataContext is PinnedFileModel pin && pin.Node != null)
            {
                if (e.GetCurrentPoint(this).Properties.IsMiddleButtonPressed)
                {
                    ClosePin(pin);
                    return;
                }
                if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;

                try
                {
                    await ActivateTabAsync(pin);
                }
                catch (Exception ex)
                {
                    LogService?.LogError(ex, "Failed to switch preview tab.");
                }
            }
        }

        private async Task ActivateTabAsync(PinnedFileModel pin)
        {
            var node = pin.Node;
            ViewModel.PinnedFilesManager.SelectedFile = pin;
            var reveal = FileExplorer?.RevealNodeInTreeAsync(node) ?? Task.CompletedTask;
            await Task.WhenAll(reveal, ExplorerPreviewService.ShowPreviewAsync(node));
            UpdateLayoutColumns();
        }

        private void TogglePinTab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is PinnedFileModel pin)
            {
                pin.IsPinned = !pin.IsPinned;
            }
        }

        private void ClosePinnedTab_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is PinnedFileModel pin)
            {
                ClosePin(pin);
            }
        }

        private async void ClosePin(PinnedFileModel pin)
        {
            if (pin == null) return;
            try
            {
                var node = pin.Node;
                bool wasSelected = ViewModel.PinnedFilesManager.SelectedFile == pin;
                ViewModel.PinnedFilesManager.UnpinFile(pin);

                ExplorerPreviewService?.CloseSlotByCategory(node);

                if (ViewModel.PinnedFilesManager.PinnedFiles.Count == 0)
                {
                    FileExplorer?.CancelTabReveal();
                    ViewModel.PinnedFilesManager.SelectedFile = null;
                    if (ExplorerPreviewService != null) await ExplorerPreviewService.ResetPreviewAsync();
                }
                else if (wasSelected && ViewModel.PinnedFilesManager.SelectedFile is { } nextPin)
                {
                    await ActivateTabAsync(nextPin);
                    return;
                }

                UpdateLayoutColumns();
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to close preview tab.");
            }
        }

        public async Task ResetToDefaultStateAsync()
        {
            FileExplorer?.CancelTabReveal();
            EnsureInitialized();
            ViewModel.PinnedFilesManager.PinnedFiles.Clear();
            ViewModel.PinnedFilesManager.SelectedFile = null;
            if (ExplorerPreviewService != null) await ExplorerPreviewService.ResetPreviewAsync();
            UpdateLayoutColumns();
        }

        private async void CloseAllTabs_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                await ResetToDefaultStateAsync();
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to close all preview tabs.");
            }
        }

        private void OpenFindBar_Click(object sender, RoutedEventArgs e)
        {
            if (ViewModel.IsTextEditorVisible)
            {
                FindBar.Open(CodeTextEditor);
            }
        }

        private void ToggleWordWrap_Click(object sender, RoutedEventArgs e)
        {
            CodeTextEditor.WordWrap = BtnWordWrap.IsChecked == true;
        }

        private async void CopyText_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var top = TopLevel.GetTopLevel(this);
                if (top?.Clipboard != null && !string.IsNullOrEmpty(CodeTextEditor.Text))
                {
                    await top.Clipboard.SetTextAsync(CodeTextEditor.Text);
                    LogService?.Log("Preview text copied to clipboard.");
                }
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to copy preview text.");
            }
        }

        private async void SendImageToMerger_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (ExplorerPreviewService?.VisibleImageNode is { } node && ImageMergerService != null)
                {
                    await ImageMergerService.AddNodeAsync(node);
                }
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to add preview image to Image Merger.");
            }
        }

        private async void ExportPreviewImage_Click(object sender, RoutedEventArgs e)
        {
            var source = PreviewImage.Source;
            if (source is not (Bitmap or SvgPreviewImage) || ExplorerPreviewService?.VisibleImageNode is not { } node) return;
            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;

            try
            {
                using var lease = (source as SvgPreviewImage)?.Retain();
                string baseName = System.IO.Path.GetFileNameWithoutExtension(node.Name);

                var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "Save Preview Image",
                    SuggestedFileName = $"{baseName}.png",
                    FileTypeChoices = new[] { new FilePickerFileType("PNG Image") { Patterns = new[] { "*.png" } } }
                });

                if (file != null)
                {
                    using var rasterizedSvg = source is SvgPreviewImage svg ? await Task.Run(() => svg.ToBitmap()) : null;
                    await ImageExportUtils.SaveBitmapAsPngAsync(rasterizedSvg ?? (Bitmap)source, file.Path.LocalPath);
                    LogService?.LogInteractiveSuccess($"Saved preview image: {System.IO.Path.GetFileName(file.Path.LocalPath)}", file.Path.LocalPath, System.IO.Path.GetFileName(file.Path.LocalPath));
                }
            }
            catch (Exception ex)
            {
                LogService?.LogError(ex, "Failed to export preview image.");
            }
        }

        public void CleanupResources()
        {
            ExplorerPreviewService?.ReleaseResources();
            _initialized = false;
        }
    }
}
