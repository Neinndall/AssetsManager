using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AssetsManager.Services.Core;
using AssetsManager.Services.Hashes;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Hashes;
using Material.Icons;

namespace AssetsManager.Views
{
    public sealed class HashMatchDisplayRow
    {
        public string HashText { get; init; }
        public string DisplayValue { get; init; }
        public string DomainText { get; init; }
        public string StrategyText { get; init; }
        public string SourceWad { get; init; }
        public DateTime FoundAtUtc { get; init; }

        public static HashMatchDisplayRow From(HashGuessMatch m) => new()
        {
            HashText = m.HashText,
            DisplayValue = m.Path,
            DomainText = m.DomainText,
            StrategyText = m.StrategyText,
            SourceWad = Path.GetFileName(m.SourceWadPath ?? string.Empty),
            FoundAtUtc = m.FoundAtUtc
        };

        public static HashMatchDisplayRow From(InternalHashGuessMatch m) => new()
        {
            HashText = m.HashText,
            DisplayValue = m.Value,
            DomainText = m.DomainText,
            StrategyText = m.Strategy.ToString(),
            SourceWad = Path.GetFileName(m.SourceWad ?? string.Empty),
            FoundAtUtc = m.FoundAtUtc
        };
    }

    public partial class HashGuessingWindow : UserControl
    {
        private static readonly TimeSpan HashLabProgressUpdateInterval = TimeSpan.FromMilliseconds(100);
        private readonly HashGuessingService _hashGuessingService;
        private readonly BinRstHashGuessingService _binRstHashGuessingService;
        private readonly AppSettings _appSettings;
        private readonly CustomMessageBoxService _messageBoxService;
        private readonly LogService _logService;
        private readonly ProgressUIManager _progressUIManager;
        private readonly TaskCancellationManager _taskCancellationManager;
        private readonly HashGuessLabModel _viewModel = new();
        private readonly List<HashMethodItemModel> _allMethods = new();
        private readonly Button[] _domainButtons;
        private readonly Dictionary<(HashGuessDomain, HashGuessScope), int> _lastResolvedCounts = new();

        private CancellationTokenSource _cancellationTokenSource;
        private int _selectedDomainIndex;
        private int _countRefreshVersion;

        public HashGuessingWindow() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public HashGuessingWindow(
            HashGuessingService hashGuessingService,
            BinRstHashGuessingService binRstHashGuessingService,
            AppSettings appSettings,
            CustomMessageBoxService messageBoxService,
            LogService logService,
            ProgressUIManager progressUIManager,
            TaskCancellationManager taskCancellationManager)
        {
            _hashGuessingService = hashGuessingService;
            _binRstHashGuessingService = binRstHashGuessingService;
            _appSettings = appSettings;
            _messageBoxService = messageBoxService;
            _logService = logService;
            _progressUIManager = progressUIManager;
            _taskCancellationManager = taskCancellationManager;

            InitializeComponent();

            DataContext = _viewModel;
            _domainButtons = new[] { BtnDomainGame, BtnDomainLcu, BtnDomainBin, BtnDomainRst };

            InitializeMethods();
            RefreshMethodsForCurrentDomain();

            Loaded += (_, _) => UpdateUnknownCountAsync();
            DetachedFromVisualTree += (_, _) => CleanupResources();
        }

        private static IBrush B(string hex) => new SolidColorBrush(Color.Parse(hex));

        private void InitializeMethods()
        {
            var accentCyan = B("#38BDF8");
            var accentTeal = B("#2DD4BF");
            var accentAmber = B("#F59E0B");
            var accentViolet = B("#818CF8");
            var accentGreen = B("#34D399");
            var accentRed = B("#F87171");

            _allMethods.Clear();

            // GAME (Domain 0)
            _allMethods.Add(new HashMethodItemModel { Id = "game-scan", DomainIndex = 0, Name = "Search Unknown Hashes", Description = "Scan game WADs for unknown chunks and build an updated target inventory.", Category = "Inspection", IconKind = MaterialIconKind.Radar, BadgeBrush = accentCyan, EstimatedTime = "~2s" });
            _allMethods.Add(new HashMethodItemModel { Id = "game-grep", DomainIndex = 0, Name = "Game GrepWad", Description = "Extract embedded paths and typed BIN/WAD-link references from local GAME WAD files.", Category = "Inspection", IconKind = MaterialIconKind.FileSearchOutline, BadgeBrush = accentTeal, EstimatedTime = "~5s" });
            _allMethods.Add(new HashMethodItemModel { Id = "game-banner", DomainIndex = 0, Name = "Banner Guess", Description = "Targeted discovery of esports sponsored banners and arena textures.", Category = "Specialized", IconKind = MaterialIconKind.TrophyOutline, BadgeBrush = accentAmber, EstimatedTime = "~3s" });

            var gameBasic = new HashMethodItemModel { Id = "game-basic", DomainIndex = 0, Name = "GAME Basic Suite", Description = "Standard champion paths, skin numbers, character templates, locales and short ranges.", Category = "Core Suites", IconKind = MaterialIconKind.ShieldOutline, BadgeBrush = accentCyan, EstimatedTime = "~10s" };
            gameBasic.SubMethods.Add(new HashMethodSubItemModel { Id = "game-basic-crossdomain", Name = "GuessFromLcuHashes", Description = "Try client hash paths mapped to game structures" });
            gameBasic.SubMethods.Add(new HashMethodSubItemModel { Id = "game-basic-characters", Name = "GuessCharactersFiles", Description = "Champion and skin assets" });
            gameBasic.SubMethods.Add(new HashMethodSubItemModel { Id = "game-basic-regalia", Name = "GuessRegaliaAssets", Description = "Ranked banners, crests, borders and loadout assets" });
            gameBasic.SubMethods.Add(new HashMethodSubItemModel { Id = "game-basic-shaders", Name = "GuessShaderVariants", Description = "Permutations across HLSL families and platform variants" });
            gameBasic.SubMethods.Add(new HashMethodSubItemModel { Id = "game-basic-copies", Name = "GuessIdenticalCopies", Description = "Reuse file names of known chunks with identical content" });
            gameBasic.SubMethods.Add(new HashMethodSubItemModel { Id = "game-basic-locales", Name = "SubstituteLang", Description = "28 region and language translations" });
            gameBasic.SubMethods.Add(new HashMethodSubItemModel { Id = "game-basic-extensions", Name = "SubstituteExtensions", Description = "Cross-extension permutations (.dds, .tex, .bin, .anm)" });
            gameBasic.SubMethods.Add(new HashMethodSubItemModel { Id = "game-basic-prefixes", Name = "CheckBasenamePrefixes", Description = "Basename prefixes (2x_, 4x_, sd_, tft_, common_, base_, sru_, icon_)" });
            gameBasic.SubMethods.Add(new HashMethodSubItemModel { Id = "game-basic-tokenremoval", Name = "RemoveBasenameTokens", Description = "Shorter texture and animation filenames" });
            gameBasic.SubMethods.Add(new HashMethodSubItemModel { Id = "game-basic-numbers", Name = "SubstituteBasicNumbers", Description = "Sequential numbers (1-200) and padded variants (01-99)" });
            _allMethods.Add(gameBasic);

            var gameExtended = new HashMethodItemModel { Id = "game-extended", DomainIndex = 0, Name = "GAME Extended", Description = "Combinatorial skin groups, chromas from skins.json, suffixes and character substitutions.", Category = "Deep Search", IconKind = MaterialIconKind.CrownOutline, BadgeBrush = accentAmber, EstimatedTime = "~1m" };
            gameExtended.SubMethods.Add(new HashMethodSubItemModel { Id = "game-ext-skingroups", Name = "SubstituteSkinGroups", Description = "Combinatorial skin groups from known character skins" });
            gameExtended.SubMethods.Add(new HashMethodSubItemModel { Id = "game-ext-chromas", Name = "GuessChromaGroups", Description = "Chroma groupings parsed from local skins catalog" });
            gameExtended.SubMethods.Add(new HashMethodSubItemModel { Id = "game-ext-suffixes", Name = "SubstituteSuffixes", Description = "Common asset suffixes substitution" });
            gameExtended.SubMethods.Add(new HashMethodSubItemModel { Id = "game-ext-skinnumbers", Name = "SubstituteSkinNumbers", Description = "Skin combinations and companion theme assets" });
            gameExtended.SubMethods.Add(new HashMethodSubItemModel { Id = "game-ext-characters", Name = "SubstituteCharacter", Description = "Champion name substitutions" });
            gameExtended.SubMethods.Add(new HashMethodSubItemModel { Id = "game-ext-wordaddition", Name = "AddBasenameWord", Description = "Basename dictionary word insertion" });
            _allMethods.Add(gameExtended);

            var gameCustom = new HashMethodItemModel { Id = "game-custom", DomainIndex = 0, Name = "Game Custom Guess", Description = "Exhaustive permutations across BIN, DDS, TEX, shader and animation paths.", Category = "Deep Search", IconKind = MaterialIconKind.FlaskOutline, BadgeBrush = accentAmber, EstimatedTime = "Deep" };
            gameCustom.SubMethods.Add(new HashMethodSubItemModel { Id = "game-custom-shaders", Name = "SubstituteShaderVocabWords", Description = "Custom shader vocabulary and compound names" });
            gameCustom.SubMethods.Add(new HashMethodSubItemModel { Id = "game-custom-animation-bin", Name = "GuessBinReferencedAnimations", Description = "Learned animation names in BIN-referenced skins" });
            gameCustom.SubMethods.Add(new HashMethodSubItemModel { Id = "game-custom-animations", Name = "SubstituteAnimationBuildListWords", Description = "Learned animation actions and local filename patterns" });
            gameCustom.SubMethods.Add(new HashMethodSubItemModel { Id = "game-custom-textures", Name = "SubstituteTextureBuildListWords", Description = "Texture families across skins, maps and particle roles" });
            _allMethods.Add(gameCustom);

            // LCU (Domain 1)
            _allMethods.Add(new HashMethodItemModel { Id = "lcu-scan", DomainIndex = 1, Name = "Search Unknown Hashes", Description = "Scan client WADs for unknown chunks and build an updated target inventory.", Category = "Inspection", IconKind = MaterialIconKind.Radar, BadgeBrush = accentViolet, EstimatedTime = "~2s" });
            _allMethods.Add(new HashMethodItemModel { Id = "lcu-grep", DomainIndex = 1, Name = "Lcu GrepWad", Description = "Extract client paths and bundle references embedded in client WAD chunks.", Category = "Inspection", IconKind = MaterialIconKind.FileSearchOutline, BadgeBrush = accentViolet, EstimatedTime = "~5s" });

            var lcuCustom = new HashMethodItemModel { Id = "lcu-custom", DomainIndex = 1, Name = "LCU Custom Guess", Description = "Find client assets using plugin aliases, duplicate checksums, shared folders and UI naming patterns.", Category = "Core Suites", IconKind = MaterialIconKind.FlaskOutline, BadgeBrush = accentTeal, EstimatedTime = "~15s" };
            lcuCustom.SubMethods.Add(new HashMethodSubItemModel { Id = "lcu-custom-aliases", Name = "GuessPluginAssetAliases", Description = "Alternate client asset folders, filenames and shared role icons" });
            lcuCustom.SubMethods.Add(new HashMethodSubItemModel { Id = "lcu-custom-duplicates", Name = "GuessDuplicateAssets", Description = "Identical WAD checksum copies across learned and dynamic plugin folders" });
            lcuCustom.SubMethods.Add(new HashMethodSubItemModel { Id = "lcu-custom-families", Name = "GuessEvidenceFamilies", Description = "Evidence-driven LCU asset families" });
            lcuCustom.SubMethods.Add(new HashMethodSubItemModel { Id = "lcu-custom-scoped", Name = "GuessScopedPlugins", Description = "Intra-plugin directory topology and vocabulary" });
            lcuCustom.SubMethods.Add(new HashMethodSubItemModel { Id = "lcu-custom-mirroring", Name = "MirrorDirectories", Description = "Deep directory mirroring across /images/ and /assets/" });
            lcuCustom.SubMethods.Add(new HashMethodSubItemModel { Id = "lcu-custom-modifiers", Name = "GuessUniversalModifiers", Description = "Riot UI states (hover, active, disabled, tier1-4)" });
            _allMethods.Add(lcuCustom);

            var lcuBasic = new HashMethodItemModel { Id = "lcu-basic", DomainIndex = 1, Name = "LCU Basic Suite", Description = "Structural client patterns, plugin variants, numeric sequences & GAME cross-domain.", Category = "Core Suites", IconKind = MaterialIconKind.FileCabinet, BadgeBrush = accentViolet, EstimatedTime = "~10s" };
            lcuBasic.SubMethods.Add(new HashMethodSubItemModel { Id = "lcu-basic-extensions", Name = "SubstituteExtensions", Description = "Client file extensions" });
            lcuBasic.SubMethods.Add(new HashMethodSubItemModel { Id = "lcu-basic-patterns", Name = "GuessKnownPatterns", Description = "Common structural client URL patterns" });
            lcuBasic.SubMethods.Add(new HashMethodSubItemModel { Id = "lcu-basic-crossdomain", Name = "GuessFromGameHashes", Description = "Game paths mapped into LCU plugins" });
            lcuBasic.SubMethods.Add(new HashMethodSubItemModel { Id = "lcu-basic-plugins", Name = "SubstitutePlugins", Description = "Substitutions across rcp-fe-* and rcp-be-*" });
            lcuBasic.SubMethods.Add(new HashMethodSubItemModel { Id = "lcu-basic-numbers", Name = "SubstituteNumbers", Description = "Numeric sequences (1 to 10,000)" });
            lcuBasic.SubMethods.Add(new HashMethodSubItemModel { Id = "lcu-basic-locales", Name = "SubstituteLang", Description = "Regional and language token substitutions" });
            lcuBasic.SubMethods.Add(new HashMethodSubItemModel { Id = "lcu-basic-basenames", Name = "SubstituteBasenames", Description = "Direct basename substitutions across plugins" });
            lcuBasic.SubMethods.Add(new HashMethodSubItemModel { Id = "lcu-basic-basenamewords", Name = "SubstituteBasenameWords", Description = "Word substitution in basenames" });
            _allMethods.Add(lcuBasic);

            var lcuExtended = new HashMethodItemModel { Id = "lcu-extended", DomainIndex = 1, Name = "LCU Extended", Description = "Deep dictionary word insertion and legacy TFT word-pair patterns.", Category = "Deep Search", IconKind = MaterialIconKind.Sparkles, BadgeBrush = accentRed, EstimatedTime = "~1m" };
            lcuExtended.SubMethods.Add(new HashMethodSubItemModel { Id = "lcu-ext-wordaddition", Name = "AddBasenameWord", Description = "Deep dictionary word insertion across client paths" });
            lcuExtended.SubMethods.Add(new HashMethodSubItemModel { Id = "lcu-ext-v1tft", Name = "GuessV1TftPaths", Description = "Legacy TFT word-pair combinations" });
            _allMethods.Add(lcuExtended);

            // BIN (Domain 2)
            _allMethods.Add(new HashMethodItemModel { Id = "bin-inventory", DomainIndex = 2, Name = "Search Unknown Hashes", Description = "Scan BIN WAD chunks and loose BIN files to build the unknown hash inventory.", Category = "Inspection", IconKind = MaterialIconKind.Radar, BadgeBrush = accentCyan, EstimatedTime = "~3s" });

            var binContext = new HashMethodItemModel { Id = "bin-context", DomainIndex = 2, Name = "BIN Context Attack", Description = "Discover hashes using verified BIN relationships, resolved links and property patterns.", Category = "Core Suites", IconKind = MaterialIconKind.CodeBraces, BadgeBrush = accentGreen, EstimatedTime = "~5s" };
            binContext.SubMethods.Add(new HashMethodSubItemModel { Id = "bin-context-filepath", Name = "BinFilePaths", Description = "Name root and nested entries after their BIN file path" });
            binContext.SubMethods.Add(new HashMethodSubItemModel { Id = "bin-context-owning", Name = "OwningEntryStrings", Description = "Resolve object entry names from embedded strings" });
            binContext.SubMethods.Add(new HashMethodSubItemModel { Id = "bin-context-objectlocal", Name = "ObjectLocalHashPairs", Description = "Correlate strings and hash pairs inside the same struct" });
            binContext.SubMethods.Add(new HashMethodSubItemModel { Id = "bin-context-pathleaf", Name = "ResolvedHashPathLeaf", Description = "Infer child property names from resolved child hashes" });
            binContext.SubMethods.Add(new HashMethodSubItemModel { Id = "bin-context-structures", Name = "ContextualStructures", Description = "CommunityDragon patterns for characters, spells, TFT and maps" });
            binContext.SubMethods.Add(new HashMethodSubItemModel { Id = "bin-context-learned", Name = "LearnedTemplates", Description = "Learn naming templates from resolved hashes" });
            binContext.SubMethods.Add(new HashMethodSubItemModel { Id = "bin-context-strings", Name = "LiteralBinStrings", Description = "Scan binary strings against local target domains" });
            binContext.SubMethods.Add(new HashMethodSubItemModel { Id = "bin-context-xxh3", Name = "XXH3-64 Names", Description = "Match 64-bit BIN values against local strings and entry names" });
            _allMethods.Add(binContext);

            var binSchema = new HashMethodItemModel { Id = "bin-schema", DomainIndex = 2, Name = "Meta Schema Guess", Description = "Generate review-only type and field name candidates with zero noise explosion.", Category = "Core Suites", IconKind = MaterialIconKind.ToyBrickOutline, BadgeBrush = accentViolet, EstimatedTime = "~5s" };
            binSchema.SubMethods.Add(new HashMethodSubItemModel { Id = "bin-schema-reverse-suffix", Name = "SuffixFoldingEngine", Description = "Reverse-fold 45+ class/field suffixes" });
            binSchema.SubMethods.Add(new HashMethodSubItemModel { Id = "bin-schema-family-lattice", Name = "BaseClassFamilyLattice", Description = "Inherit sibling suffixes from base classes" });
            binSchema.SubMethods.Add(new HashMethodSubItemModel { Id = "bin-schema-container-def", Name = "ContainerElementSynthesizer", Description = "Synthesize [Class][PropertySingular]Definition/Data" });
            binSchema.SubMethods.Add(new HashMethodSubItemModel { Id = "bin-schema-dual-stem", Name = "DualStemAffixCracker", Description = "Crack shared stems for interface & field pairs" });
            binSchema.SubMethods.Add(new HashMethodSubItemModel { Id = "bin-schema-bracket-audit", Name = "RegistrationBracketAudit", Description = "Audit candidate types against RTTI reflection brackets" });
            binSchema.SubMethods.Add(new HashMethodSubItemModel { Id = "bin-schema-crossdomain", Name = "CrossDomainDictionary", Description = "Known types as fields, known fields as types, 3D bones" });
            binSchema.SubMethods.Add(new HashMethodSubItemModel { Id = "bin-schema-object-lattice", Name = "BinObjectLattices", Description = "Lattice discovery for challenges, gear and augments" });
            _allMethods.Add(binSchema);

            // RST (Domain 3)
            _allMethods.Add(new HashMethodItemModel { Id = "rst-inventory", DomainIndex = 3, Name = "Search Unknown Hashes", Description = "Scan RST assets and build the unknown hash inventory.", Category = "Inspection", IconKind = MaterialIconKind.Radar, BadgeBrush = accentCyan, EstimatedTime = "~3s" });

            var rstContent = new HashMethodItemModel { Id = "rst-content", DomainIndex = 3, Name = "RST Content GREP", Description = "Extract valid font/translation string keys from BIN payloads and text resources.", Category = "Core Suites", IconKind = MaterialIconKind.FormatLetterCase, BadgeBrush = accentGreen, EstimatedTime = "~5s" };
            rstContent.SubMethods.Add(new HashMethodSubItemModel { Id = "rst-content-binstrings", Name = "BinStringExtraction", Description = "Extract font, tooltip and translation keys from BIN payloads" });
            rstContent.SubMethods.Add(new HashMethodSubItemModel { Id = "rst-content-text", Name = "TextResourceGrep", Description = "Scan JSON, XML, YAML, INI and script text resources" });
            _allMethods.Add(rstContent);

            var rstStructural = new HashMethodItemModel { Id = "rst-structural", DomainIndex = 3, Name = "RST Structural Attack", Description = "Cross-version and numeric key variations across localized string tables.", Category = "Core Suites", IconKind = MaterialIconKind.Numeric, BadgeBrush = accentGreen, EstimatedTime = "~10s" };
            rstStructural.SubMethods.Add(new HashMethodSubItemModel { Id = "rst-struct-crossversion", Name = "CrossVersionKeys", Description = "Test known XXH3 against XXH64 and vice versa" });
            rstStructural.SubMethods.Add(new HashMethodSubItemModel { Id = "rst-struct-binkeys", Name = "BinDictionaryKeys", Description = "Test known BIN property/entry names as RST keys" });
            rstStructural.SubMethods.Add(new HashMethodSubItemModel { Id = "rst-struct-gamepaths", Name = "GamePathsToRst", Description = "Cross-reference GAME and LCU asset paths against RST keys" });
            _allMethods.Add(rstStructural);
        }

        private HashGuessScope SelectedScope => (HashGuessScope)Math.Max(0, ScopeSelector?.SelectedIndex ?? 0);

        private void DomainButton_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || btn.Tag is not string tag || !int.TryParse(tag, out int idx)) return;
            _selectedDomainIndex = idx;

            foreach (var b in _domainButtons)
            {
                if (b == btn) { if (!b.Classes.Contains("active")) b.Classes.Add("active"); }
                else b.Classes.Remove("active");
            }

            ScopeSelector.IsVisible = _selectedDomainIndex < 2;
            RefreshMethodsForCurrentDomain();
            UpdateUnknownCountAsync();
        }

        private void ScopeSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            UpdateUnknownCountAsync();
        }

        private void RefreshMethodsForCurrentDomain()
        {
            var filtered = _allMethods.Where(m => m.DomainIndex == _selectedDomainIndex).ToList();
            _viewModel.AvailableMethods.ReplaceRange(filtered);
            _viewModel.SelectedMethod = _viewModel.AvailableMethods.FirstOrDefault();
        }

        private async void UpdateUnknownCountAsync()
        {
            if (_viewModel.IsRunning) return;
            int refreshVersion = ++_countRefreshVersion;
            int selectedIndex = _selectedDomainIndex;
            var scope = SelectedScope;

            try
            {
                if (selectedIndex < 2)
                {
                    var domain = selectedIndex == 0 ? HashGuessDomain.Game : HashGuessDomain.Lcu;
                    var count = await Task.Run(() => _hashGuessingService.GetUnknownCountAsync(domain, CancellationToken.None, scope));
                    if (refreshVersion == _countRefreshVersion && !_viewModel.IsRunning && _selectedDomainIndex == selectedIndex && SelectedScope == scope)
                    {
                        ShowLiveUnknownCount(count, _lastResolvedCounts.GetValueOrDefault((domain, scope)));
                    }
                }
                else
                {
                    var summary = await Task.Run(() => _binRstHashGuessingService.GetSummaryAsync(CancellationToken.None));
                    if (refreshVersion == _countRefreshVersion && !_viewModel.IsRunning && _selectedDomainIndex == selectedIndex)
                    {
                        if (selectedIndex == 2)
                        {
                            TxtUnknownCount.Text = $"{summary.BinTotal:N0} unknowns";
                            TxtUnknownBreakdown.Text = $"Entries: {summary.BinEntries:N0} · Types: {summary.BinTypes:N0} · Fields: {summary.BinFields:N0} · Hashes: {summary.BinHashes:N0} · XXH3-64: {summary.BinXxh3:N0}";
                        }
                        else
                        {
                            TxtUnknownCount.Text = $"{summary.RstTotal:N0} unknowns";
                            TxtUnknownBreakdown.Text = $"XXH3: {summary.RstXxh3:N0} · XXH64: {summary.RstXxh64:N0}";
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logService.LogError(ex, "Hash Lab could not refresh unknown hash count.");
            }
        }

        private void ShowLiveUnknownCount(int remaining, int resolved)
        {
            var domain = _selectedDomainIndex == 0 ? HashGuessDomain.Game : HashGuessDomain.Lcu;
            _lastResolvedCounts[(domain, SelectedScope)] = resolved;
            TxtUnknownCount.Text = $"{remaining:N0} unknowns";
            TxtUnknownBreakdown.Text = $"Resolved: {resolved:N0} · Remaining: {remaining:N0}";
        }

        private void SelectAllSubMethods_Click(object sender, RoutedEventArgs e) => _viewModel.SelectedMethod?.SelectAllSubMethods(true);
        private void DeselectAllSubMethods_Click(object sender, RoutedEventArgs e) => _viewModel.SelectedMethod?.SelectAllSubMethods(false);

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            _taskCancellationManager?.CancelCurrentOperation();
            _cancellationTokenSource?.Cancel();
        }

        private void ResultsDataGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ResultsDataGrid?.SelectedItem is HashMatchDisplayRow row)
            {
                TxtSelectedMatchPath.Text = row.DisplayValue;
                var metaParts = new List<string>(4);
                if (!string.IsNullOrWhiteSpace(row.HashText)) metaParts.Add(row.HashText);
                if (!string.IsNullOrWhiteSpace(row.DomainText)) metaParts.Add(row.DomainText);
                if (!string.IsNullOrWhiteSpace(row.StrategyText)) metaParts.Add(row.StrategyText);
                if (!string.IsNullOrWhiteSpace(row.SourceWad)) metaParts.Add(row.SourceWad);
                TxtSelectedMatchMeta.Text = string.Join("  •  ", metaParts);
                SelectedMatchBar.IsVisible = true;
            }
            else if (SelectedMatchBar != null)
            {
                SelectedMatchBar.IsVisible = false;
            }
        }

        private async void CopySelectedPath_Click(object sender, RoutedEventArgs e)
        {
            if (ResultsDataGrid?.SelectedItem is not HashMatchDisplayRow row || string.IsNullOrEmpty(row.DisplayValue)) return;
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null) await clipboard.SetTextAsync(row.DisplayValue);
        }

        private async void CopySelectedHash_Click(object sender, RoutedEventArgs e)
        {
            if (ResultsDataGrid?.SelectedItem is not HashMatchDisplayRow row || string.IsNullOrEmpty(row.HashText)) return;
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard != null) await clipboard.SetTextAsync(row.HashText);
        }

        public void CleanupResources()
        {
            if (!_viewModel.IsRunning)
            {
                _hashGuessingService?.ReleaseMemory();
            }
        }

        private async void RunSelectedMethod_Click(object sender, RoutedEventArgs e)
        {
            if (_viewModel.SelectedMethod == null || _viewModel.IsRunning) return;
            string methodId = _viewModel.SelectedMethod.Id;

            IReadOnlySet<string> selectedSubMethods = _viewModel.SelectedMethod.HasSubMethods
                ? _viewModel.SelectedMethod.SubMethods.Where(s => s.IsSelected).Select(s => s.Id).ToHashSet()
                : null;

            switch (methodId)
            {
                case "game-scan": await RunScanUnknownsAsync(0); break;
                case "game-grep": await RunAsync(HashGuessMode.GrepGame); break;
                case "game-banner": await RunAsync(HashGuessMode.BannerGuess); break;
                case "game-basic": await RunAsync(HashGuessMode.GameBasic); break;
                case "game-extended": await RunAsync(HashGuessMode.GameExtended); break;
                case "game-custom": await RunAsync(HashGuessMode.GameCustom); break;

                case "lcu-scan": await RunScanUnknownsAsync(1); break;
                case "lcu-grep": await RunAsync(HashGuessMode.GrepLcu); break;
                case "lcu-custom": await RunAsync(HashGuessMode.LcuCustom); break;
                case "lcu-basic": await RunAsync(HashGuessMode.LcuBasic); break;
                case "lcu-extended": await RunAsync(HashGuessMode.LcuExtended); break;

                case "bin-inventory": await RunScanUnknownsAsync(2); break;
                case "bin-context": await RunInternalAsync(InternalHashAction.Content, selectedSubMethods); break;
                case "bin-schema": await RunInternalAsync(InternalHashAction.Structural, selectedSubMethods); break;

                case "rst-inventory": await RunScanUnknownsAsync(3); break;
                case "rst-content": await RunInternalAsync(InternalHashAction.Content, selectedSubMethods); break;
                case "rst-structural": await RunInternalAsync(InternalHashAction.Structural, selectedSubMethods); break;
            }
        }

        private async void ExportJson_Click(object sender, RoutedEventArgs e)
        {
            var owner = TopLevel.GetTopLevel(this) as Window;
            if (_viewModel.Matches.Count == 0)
            {
                _messageBoxService.ShowWarning("Export JSON", "There are no resolved matches to export.", owner);
                return;
            }

            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel?.StorageProvider == null) return;

            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export Resolved Hashes as JSON",
                DefaultExtension = "json",
                SuggestedFileName = $"resolved_hashes_{DateTime.Now:yyyyMMdd_HHmmss}.json"
            });

            if (file?.Path?.LocalPath is not string fileName) return;

            try
            {
                var rows = _viewModel.Matches.OfType<HashMatchDisplayRow>().ToArray();
                await Task.Run(async () =>
                {
                    var exportData = new
                    {
                        exportedAt = DateTime.UtcNow.ToString("o"),
                        totalMatches = rows.Length,
                        matches = rows.Select(r => new
                        {
                            hash = r.HashText,
                            path = r.DisplayValue,
                            domain = r.DomainText,
                            strategy = r.StrategyText,
                            sourceWad = r.SourceWad,
                            foundAtUtc = r.FoundAtUtc
                        })
                    };
                    string json = JsonSerializer.Serialize(exportData, new JsonSerializerOptions { WriteIndented = true });
                    await File.WriteAllTextAsync(fileName, json);
                });
                _logService.LogInteractiveSuccess($"Exported {rows.Length:N0} matches to", fileName, Path.GetFileName(fileName));
            }
            catch (Exception ex)
            {
                _logService.LogError(ex, "Failed to export hash matches to JSON.");
                _messageBoxService.ShowError("Export Error", $"Failed to export JSON: {ex.Message}", owner);
            }
        }

        private async Task RunAsync(HashGuessMode mode)
        {
            if (_viewModel.IsRunning) return;
            var owner = TopLevel.GetTopLevel(this) as Window;
            var scope = SelectedScope;

            string rootPath = _appSettings.LolPbeDirectory?.Trim();
            if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
            {
                _messageBoxService.ShowError("Hash Guessing Lab", "Please configure the LoL PBE Install Directory in Settings first.", owner);
                return;
            }

            var selectedSubMethods = _viewModel.SelectedMethod?.SubMethods?
                .Where(s => s.IsSelected).Select(s => s.Id).ToHashSet();

            if (_viewModel.SelectedMethod?.HasSubMethods == true && (selectedSubMethods == null || selectedSubMethods.Count == 0))
            {
                _messageBoxService.ShowWarning("Hash Guessing Lab", "Please select at least one sub-algorithm to execute.", owner);
                return;
            }

            var taskToken = _taskCancellationManager?.PrepareNewOperation() ?? CancellationToken.None;
            using var runCancellation = new CancellationTokenSource();
            _cancellationTokenSource = runCancellation;
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(runCancellation.Token, taskToken);
            var effectiveToken = linkedCts.Token;

            _viewModel.IsRunning = true;
            _viewModel.ProgressValue = 0;
            _viewModel.ProgressText = "Scanning";
            _viewModel.IsProgressIndeterminate = mode is not HashGuessMode.GrepGame and not HashGuessMode.GrepLcu;
            _viewModel.Matches.Clear();

            string currentStage = mode == HashGuessMode.GrepGame
                ? "Extracting GAME paths and typed BIN references..."
                : mode == HashGuessMode.GrepLcu
                    ? "Building unknown hash inventory..."
                    : "Preparing candidates...";
            _viewModel.StatusText = currentStage;
            int foundMatches = 0;
            int sessionTargets = 0;
            var displayedMatchHashes = new HashSet<ulong>();
            var stopwatch = Stopwatch.StartNew();
            bool acceptProgressUpdates = true;

            _progressUIManager?.OnHashGuessingStarted(_viewModel.SelectedMethod?.Name ?? mode.ToString(), currentStage, initialBadge: "0 found");

            try
            {
                var uiProgress = new Progress<HashGuessProgress>(value =>
                {
                    if (!acceptProgressUpdates) return;
                    currentStage = !string.IsNullOrEmpty(value.CurrentWad) ? value.CurrentWad : currentStage;
                    foundMatches = Math.Max(foundMatches, value.FoundMatches);
                    if (value.RemainingUnknowns >= 0)
                    {
                        sessionTargets = Math.Max(sessionTargets, value.RemainingUnknowns + foundMatches);
                        ShowLiveUnknownCount(Math.Max(0, sessionTargets - foundMatches), foundMatches);
                    }

                    _viewModel.IsProgressIndeterminate = value.TotalWads == 0;
                    if (value.TotalWads > 0)
                    {
                        _viewModel.ProgressValue = value.ProcessedWads * 100d / value.TotalWads;
                        _viewModel.ProgressText = $"{_viewModel.ProgressValue:F0}%";
                        string statusMsg = $"Scanning {value.ProcessedWads} of {value.TotalWads} WADs: {currentStage} · {foundMatches:N0} found";
                        _viewModel.StatusText = $"{statusMsg} · {FormatElapsedTime(stopwatch.Elapsed)}";
                        _progressUIManager?.OnHashGuessingProgressChanged(statusMsg, value.ProcessedWads, value.TotalWads, currentStage, null, foundMatches);
                    }
                    else
                    {
                        long checkedCount = value.CheckedCandidates > 0 ? value.CheckedCandidates : value.ProcessedChunks;
                        _viewModel.ProgressText = $"{checkedCount:N0} checked";
                        _viewModel.StatusText = $"{currentStage} · {foundMatches:N0} found · {FormatElapsedTime(stopwatch.Elapsed)}";
                        _progressUIManager?.OnHashGuessingProgressChanged($"Hash Lab: {currentStage} · {foundMatches:N0} found", 0, 0, currentStage, _viewModel.ProgressText, foundMatches);
                    }
                });

                var progressLimiter = new ProgressUpdateLimiter<HashGuessProgress>(uiProgress, HashLabProgressUpdateInterval);
                using var matchProgress = new DispatcherBatchProgress<HashGuessMatch>(Dispatcher.UIThread, HashLabProgressUpdateInterval, match =>
                {
                    if (displayedMatchHashes.Add(match.Hash))
                    {
                        _viewModel.Matches.Add(HashMatchDisplayRow.From(match));
                        foundMatches = Math.Max(foundMatches, displayedMatchHashes.Count);
                    }
                });

                HashGuessRunResult result;
                try
                {
                    result = await Task.Run(async () => mode switch
                    {
                        HashGuessMode.GameBasic => await _hashGuessingService.RunGameBasicGuessingAsync(rootPath, progressLimiter, effectiveToken, matchProgress, selectedSubMethods, scope: scope),
                        HashGuessMode.GameExtended => await _hashGuessingService.RunGameExtendedGuessingAsync(rootPath, progressLimiter, effectiveToken, matchProgress, selectedSubMethods, scope: scope),
                        HashGuessMode.BannerGuess => await _hashGuessingService.RunGameBannerGuessingAsync(rootPath, progressLimiter, effectiveToken, matchProgress, scope: scope),
                        HashGuessMode.GameCustom => await _hashGuessingService.RunGameCustomGuessingAsync(rootPath, progressLimiter, effectiveToken, matchProgress, selectedSubMethods, scope: scope),
                        HashGuessMode.LcuBasic => await _hashGuessingService.RunLcuBasicGuessingAsync(rootPath, progressLimiter, effectiveToken, matchProgress, selectedSubMethods, scope: scope),
                        HashGuessMode.LcuExtended => await _hashGuessingService.RunLcuExtendedGuessingAsync(rootPath, progressLimiter, effectiveToken, matchProgress, selectedSubMethods, scope: scope),
                        HashGuessMode.LcuCustom => await _hashGuessingService.RunLcuCustomGuessingAsync(rootPath, progressLimiter, effectiveToken, matchProgress, selectedSubMethods, scope: scope),
                        HashGuessMode.GrepGame => await _hashGuessingService.RunEmbeddedPathGrepAsync(HashGuessDomain.Game, rootPath, progressLimiter, effectiveToken, matchProgress, scope: scope),
                        HashGuessMode.GrepLcu => await _hashGuessingService.RunEmbeddedPathGrepAsync(HashGuessDomain.Lcu, rootPath, progressLimiter, effectiveToken, matchProgress, scope: scope),
                        _ => throw new ArgumentOutOfRangeException(nameof(mode))
                    }, effectiveToken);
                }
                finally
                {
                    acceptProgressUpdates = false;
                    await matchProgress.DrainAsync();
                }

                stopwatch.Stop();
                var remaining = result.Matches.Where(m => displayedMatchHashes.Add(m.Hash)).Select(HashMatchDisplayRow.From);
                _viewModel.Matches.AddRange(remaining);
                ShowLiveUnknownCount(Math.Max(0, result.UnknownHashesAtStart - result.Matches.Count), result.Matches.Count);
                _viewModel.ProgressValue = 100;
                _viewModel.ProgressText = "100%";
                _viewModel.IsProgressIndeterminate = false;
                _viewModel.StatusText = result.Matches.Count > 0
                    ? $"Completed in {FormatElapsedTime(stopwatch.Elapsed)}: {result.Matches.Count:N0} hashes resolved and saved."
                    : $"Completed in {FormatElapsedTime(stopwatch.Elapsed)}: 0 hashes resolved.";
            }
            catch (OperationCanceledException)
            {
                stopwatch.Stop();
                _viewModel.ProgressText = "";
                _viewModel.ProgressValue = 0;
                _viewModel.IsProgressIndeterminate = false;
                _viewModel.StatusText = "Operation was canceled by user.";
            }
            catch (InvalidOperationException ex)
            {
                stopwatch.Stop();
                _viewModel.ProgressText = "";
                _viewModel.ProgressValue = 0;
                _viewModel.IsProgressIndeterminate = false;
                _logService.LogWarning(ex.Message);
                _viewModel.StatusText = "Pre-validation failed. Run WAD Path Grep first.";
                _messageBoxService.ShowWarning("Hash Guessing Lab", ex.Message, owner);
            }
            catch (DirectoryNotFoundException ex)
            {
                stopwatch.Stop();
                _viewModel.ProgressText = "";
                _viewModel.ProgressValue = 0;
                _viewModel.IsProgressIndeterminate = false;
                _logService.LogWarning(ex.Message);
                _viewModel.StatusText = "Selected directory does not exist.";
                _messageBoxService.ShowWarning("Hash Guessing Lab", ex.Message, owner);
            }
            catch (Exception ex)
            {
                stopwatch.Stop();
                _viewModel.ProgressText = "";
                _viewModel.ProgressValue = 0;
                _viewModel.IsProgressIndeterminate = false;
                _logService.LogError(ex, "Hash guessing failed.");
                _viewModel.StatusText = $"Error: {ex.Message}";
                _messageBoxService.ShowError("Hash Guessing Lab", ex.Message, owner);
            }
            finally
            {
                _viewModel.IsRunning = false;
                _viewModel.IsProgressIndeterminate = false;
                _cancellationTokenSource = null;
                _hashGuessingService?.ReleaseMemory();
                UpdateUnknownCountAsync();
                if (_progressUIManager != null) await _progressUIManager.OnHashGuessingCompletedAsync();
            }
        }

        private async Task RunInternalAsync(InternalHashAction action, IReadOnlySet<string> selectedSubMethods)
        {
            if (_viewModel.IsRunning) return;
            var owner = TopLevel.GetTopLevel(this) as Window;

            string rootPath = _appSettings.LolPbeDirectory?.Trim();
            if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
            {
                _messageBoxService.ShowError("Hash Guessing Lab", "Please configure the LoL PBE Install Directory in Settings first.", owner);
                return;
            }

            bool includeBin = _selectedDomainIndex == 2;
            bool includeRst = _selectedDomainIndex == 3;
            string domainName = includeBin ? "BIN" : "RST";

            var taskToken = _taskCancellationManager?.PrepareNewOperation() ?? CancellationToken.None;
            using var runCancellation = new CancellationTokenSource();
            _cancellationTokenSource = runCancellation;
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(runCancellation.Token, taskToken);
            var effectiveToken = linkedCts.Token;

            _viewModel.IsRunning = true;
            _viewModel.ProgressValue = 0;
            _viewModel.ProgressText = "Running";
            _viewModel.IsProgressIndeterminate = true;
            _viewModel.StatusText = $"Executing {domainName} {action}...";
            _viewModel.Matches.Clear();

            var displayedMatchHashes = new HashSet<ulong>();
            var stopwatch = Stopwatch.StartNew();
            bool acceptProgressUpdates = true;
            _progressUIManager?.OnHashGuessingStarted(_viewModel.SelectedMethod?.Name ?? $"{domainName} {action}", "Preparing Hashes...", initialBadge: "0 found");

            try
            {
                using var matchProgress = new DispatcherBatchProgress<InternalHashGuessMatch>(Dispatcher.UIThread, HashLabProgressUpdateInterval, match =>
                {
                    if (displayedMatchHashes.Add(match.Hash))
                        _viewModel.Matches.Add(HashMatchDisplayRow.From(match));
                });

                var uiProgress = new Progress<InternalHashProgress>(p =>
                {
                    if (!acceptProgressUpdates) return;
                    if (p.TotalWads > 0)
                    {
                        _viewModel.IsProgressIndeterminate = false;
                        _viewModel.ProgressValue = p.ProcessedWads * 100d / p.TotalWads;
                        _viewModel.ProgressText = $"{_viewModel.ProgressValue:F0}%";
                        _progressUIManager?.OnHashGuessingProgressChanged($"Hash Lab: {p.CurrentStage} · {p.FoundMatches:N0} found", p.ProcessedWads, p.TotalWads, p.CurrentStage, _viewModel.ProgressText, p.FoundMatches);
                    }
                    else
                    {
                        _viewModel.IsProgressIndeterminate = true;
                        _viewModel.ProgressText = p.CheckedCandidates > 0 ? $"{p.CheckedCandidates:N0} checked" : "Running";
                        _progressUIManager?.OnHashGuessingProgressChanged($"Hash Lab: {p.CurrentStage} · {p.FoundMatches:N0} found", 0, 0, p.CurrentStage, _viewModel.ProgressText, p.FoundMatches);
                    }
                    _viewModel.StatusText = $"{p.CurrentStage} · {p.FoundMatches:N0} found · {FormatElapsedTime(stopwatch.Elapsed)}";
                });

                var limiter = new ProgressUpdateLimiter<InternalHashProgress>(uiProgress, HashLabProgressUpdateInterval);
                InternalHashRunResult result;
                try
                {
                    result = await Task.Run(async () => action switch
                    {
                        InternalHashAction.Content => await _binRstHashGuessingService.RunContentGuessingAsync(rootPath, includeBin, includeRst, limiter, effectiveToken, selectedSubMethods: selectedSubMethods, matchProgress: matchProgress),
                        InternalHashAction.Structural => await _binRstHashGuessingService.RunStructuralGuessingAsync(rootPath, includeBin, includeRst, limiter, effectiveToken, selectedSubMethods: selectedSubMethods, matchProgress: matchProgress),
                        _ => throw new ArgumentOutOfRangeException(nameof(action))
                    }, effectiveToken);
                }
                finally
                {
                    acceptProgressUpdates = false;
                    await matchProgress.DrainAsync();
                }

                stopwatch.Stop();
                _viewModel.Matches.AddRange(result.Matches.Where(m => displayedMatchHashes.Add(m.Hash)).Select(HashMatchDisplayRow.From));
                _viewModel.ProgressValue = 100;
                _viewModel.ProgressText = "100%";
                _viewModel.IsProgressIndeterminate = false;
                _viewModel.StatusText = $"Completed {domainName} {action} in {FormatElapsedTime(stopwatch.Elapsed)}: {result.Matches.Count:N0} matches discovered.";
            }
            catch (OperationCanceledException)
            {
                _viewModel.StatusText = $"{domainName} operation cancelled.";
            }
            catch (Exception ex)
            {
                _logService.LogError(ex, $"Failed to execute {domainName} {action}.");
                _viewModel.StatusText = $"Error: {ex.Message}";
                _messageBoxService.ShowError("Hash Guessing Lab", ex.Message, owner);
            }
            finally
            {
                _viewModel.IsRunning = false;
                _viewModel.IsProgressIndeterminate = false;
                _cancellationTokenSource = null;
                UpdateUnknownCountAsync();
                if (_progressUIManager != null) await _progressUIManager.OnHashGuessingCompletedAsync();
            }
        }

        private async Task RunScanUnknownsAsync(int domainIndex)
        {
            if (_viewModel.IsRunning) return;
            var owner = TopLevel.GetTopLevel(this) as Window;

            string rootPath = _appSettings.LolPbeDirectory?.Trim();
            if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
            {
                _messageBoxService.ShowError("Hash Guessing Lab", "Please configure the LoL PBE Install Directory in Settings first.", owner);
                return;
            }

            string domainName = domainIndex switch { 0 => "Game", 1 => "Lcu", 2 => "Bin", _ => "Rst" };
            var taskToken = _taskCancellationManager?.PrepareNewOperation() ?? CancellationToken.None;
            using var runCancellation = new CancellationTokenSource();
            _cancellationTokenSource = runCancellation;
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(runCancellation.Token, taskToken);
            var effectiveToken = linkedCts.Token;

            _viewModel.IsRunning = true;
            _viewModel.ProgressValue = 0;
            _viewModel.ProgressText = "Scanning";
            _viewModel.IsProgressIndeterminate = true;
            _viewModel.StatusText = $"Scanning {domainName} WADs for unknown chunks...";
            _progressUIManager?.OnHashGuessingStarted($"Scanning {domainName} Unknowns", "Preparing WADs...");
            var stopwatch = Stopwatch.StartNew();
            bool acceptProgressUpdates = true;

            try
            {
                if (domainIndex < 2)
                {
                    var domain = domainIndex == 0 ? HashGuessDomain.Game : HashGuessDomain.Lcu;
                    var uiProgress = new Progress<HashGuessProgress>(p =>
                    {
                        if (!acceptProgressUpdates) return;
                        if (p.TotalWads > 0)
                        {
                            _viewModel.IsProgressIndeterminate = false;
                            _viewModel.ProgressValue = p.ProcessedWads * 100d / p.TotalWads;
                            _viewModel.ProgressText = $"{_viewModel.ProgressValue:F0}%";
                            _viewModel.StatusText = $"Scanning {p.ProcessedWads} of {p.TotalWads} WADs: {p.CurrentWad}";
                            _progressUIManager?.OnHashGuessingProgressChanged(_viewModel.StatusText, p.ProcessedWads, p.TotalWads, p.CurrentWad, _viewModel.ProgressText);
                        }
                    });
                    var limiter = new ProgressUpdateLimiter<HashGuessProgress>(uiProgress, HashLabProgressUpdateInterval);
                    var count = await Task.Run(() => _hashGuessingService.ScanUnknownHashesAsync(domain, rootPath, limiter, effectiveToken), effectiveToken);
                    acceptProgressUpdates = false;
                    stopwatch.Stop();
                    _viewModel.IsProgressIndeterminate = false;
                    _viewModel.ProgressValue = 100;
                    _viewModel.ProgressText = "100%";
                    _viewModel.StatusText = $"Completed in {FormatElapsedTime(stopwatch.Elapsed)}: {count:N0} unknown hashes pending.";
                }
                else
                {
                    bool includeBin = domainIndex == 2;
                    bool includeRst = domainIndex == 3;
                    var uiProgress = new Progress<InternalHashProgress>(p =>
                    {
                        if (!acceptProgressUpdates) return;
                        if (p.TotalWads > 0)
                        {
                            _viewModel.IsProgressIndeterminate = false;
                            _viewModel.ProgressValue = p.ProcessedWads * 100d / p.TotalWads;
                            _viewModel.ProgressText = $"{_viewModel.ProgressValue:F0}%";
                            _viewModel.StatusText = $"Scanning {p.ProcessedWads} of {p.TotalWads} WADs: {p.CurrentStage}";
                            _progressUIManager?.OnHashGuessingProgressChanged(_viewModel.StatusText, p.ProcessedWads, p.TotalWads, p.CurrentStage, _viewModel.ProgressText);
                        }
                    });
                    var limiter = new ProgressUpdateLimiter<InternalHashProgress>(uiProgress, HashLabProgressUpdateInterval);
                    await Task.Run(() => _binRstHashGuessingService.BuildInventoryAsync(rootPath, includeBin, includeRst, limiter, effectiveToken), effectiveToken);
                    acceptProgressUpdates = false;
                    var summary = await Task.Run(() => _binRstHashGuessingService.GetSummaryAsync(effectiveToken), effectiveToken);
                    stopwatch.Stop();
                    _viewModel.IsProgressIndeterminate = false;
                    _viewModel.ProgressValue = 100;
                    _viewModel.ProgressText = "100%";
                    _viewModel.StatusText = includeBin
                        ? $"Completed in {FormatElapsedTime(stopwatch.Elapsed)}: {summary.BinTotal:N0} unknown BIN hashes."
                        : $"Completed in {FormatElapsedTime(stopwatch.Elapsed)}: {summary.RstTotal:N0} unknown RST hashes.";
                }
            }
            catch (OperationCanceledException)
            {
                acceptProgressUpdates = false;
                _viewModel.StatusText = "Scan cancelled.";
            }
            catch (Exception ex)
            {
                acceptProgressUpdates = false;
                _logService.LogError(ex, "Unknown-hash scan failed.");
                _viewModel.StatusText = $"Error: {ex.Message}";
                _messageBoxService.ShowError("Hash Guessing Lab", ex.Message, owner);
            }
            finally
            {
                acceptProgressUpdates = false;
                _viewModel.IsRunning = false;
                _viewModel.IsProgressIndeterminate = false;
                _cancellationTokenSource = null;
                _hashGuessingService?.ReleaseMemory();
                UpdateUnknownCountAsync();
                if (_progressUIManager != null) await _progressUIManager.OnHashGuessingCompletedAsync();
            }
        }

        private static string FormatElapsedTime(TimeSpan elapsed)
        {
            if (elapsed.TotalHours >= 1) return $"{elapsed.Hours}h {elapsed.Minutes:D2}m {elapsed.Seconds:D2}s";
            if (elapsed.TotalMinutes >= 1) return $"{elapsed.Minutes}m {elapsed.Seconds:D2}s";
            return $"{elapsed.TotalSeconds:F1}s";
        }

        private enum HashGuessMode { GrepGame, GrepLcu, GameBasic, GameExtended, BannerGuess, GameCustom, LcuBasic, LcuExtended, LcuCustom }
        private enum InternalHashAction { Content, Structural }
    }
}
