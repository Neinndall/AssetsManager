using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using AssetsManager.Services.Core;
using AssetsManager.Services.Viewer.Loading;
using AssetsManager.Views.Models.Viewer;

namespace AssetsManager.Views.Controls.Viewer
{
    public partial class ChromaSelectionControl : UserControl
    {
        private readonly ChromaSelectionModel _viewModel;
        private List<ChromaFamilyModel> _currentFamilies = new();
        private List<ChromaFamilyModel> _referenceFamilies = new();
        private string _currentSkinsPath;
        private int _loadGeneration;

        public ChromaSelectionModel ViewModel => _viewModel;
        public ChromaLoadingService ChromaLoadingService { get; set; }
        public CustomMessageBoxService CustomMessageBoxService { get; set; }

        public event Action<IReadOnlyList<ChromaSkinModel>, bool> SelectionRequested;
        public event EventHandler CloseRequested;
        public event EventHandler SourceChangeRequested;

        public ChromaSelectionControl()
        {
            InitializeComponent();
            _viewModel = new ChromaSelectionModel();
            DataContext = _viewModel;
        }

        public async Task InitializeAsync(string skinsPath)
        {
            if (ChromaLoadingService == null) return;
            int generation = ++_loadGeneration;

            _currentSkinsPath = NormalizePath(skinsPath);
            _currentFamilies = new List<ChromaFamilyModel>();
            _referenceFamilies = new List<ChromaFamilyModel>();
            _viewModel.SetScanningState(Path.GetFileName(_currentSkinsPath), _currentSkinsPath);

            try
            {
                var families = await ChromaLoadingService.LoadFamiliesAsync(skinsPath);
                if (generation != _loadGeneration) return;
                TagSource(families, ChromaSourceKind.Current, _currentSkinsPath);
                _currentFamilies = families;
                ApplyCombinedFamilies();

                if (families.Count == 0)
                    _viewModel.SetEmptyState();
                else
                    _viewModel.SetSuccessState();
            }
            catch (Exception ex)
            {
                if (generation != _loadGeneration) return;
                _viewModel.SetErrorState(ex.Message);
            }
        }

        private void FamilyListBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (FamilyListBox.SelectedItem is ChromaFamilyModel family)
                _viewModel.SelectedFamily = family;
        }

        private void ChromaCard_Click(object sender, RoutedEventArgs e) => _viewModel.RefreshSelection();

        private async void AddReferenceButton_Click(object sender, RoutedEventArgs e)
        {
            if (ChromaLoadingService == null || string.IsNullOrWhiteSpace(_currentSkinsPath))
                return;

            var top = TopLevel.GetTopLevel(this);
            if (top?.StorageProvider == null) return;

            int generation = _loadGeneration;
            IStorageFolder startLocation = null;
            try
            {
                if (Directory.Exists(_currentSkinsPath))
                    startLocation = await top.StorageProvider.TryGetFolderFromPathAsync(new Uri(_currentSkinsPath));
            }
            catch { }

            var folders = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Select reference skins folder",
                SuggestedStartLocation = startLocation
            });
            if (folders.Count == 0) return;

            string referencePath = NormalizePath(folders[0].Path.LocalPath);
            var owner = top as Window ?? App.MainWindowInstance;
            if (PathsEqual(_currentSkinsPath, referencePath))
            {
                CustomMessageBoxService?.ShowWarning(
                    "Same Chroma Source",
                    "Choose a different skins folder to use as the reference source.",
                    owner);
                return;
            }

            _viewModel.SetReferenceScanningState();
            try
            {
                var families = await ChromaLoadingService.LoadFamiliesAsync(referencePath);
                if (generation != _loadGeneration) return;
                if (families.Count == 0)
                {
                    _viewModel.SetSuccessState();
                    CustomMessageBoxService?.ShowWarning(
                        "Reference Not Found",
                        "No chroma families were found in the selected reference folder.",
                        owner);
                    return;
                }

                TagSource(families, ChromaSourceKind.Reference, referencePath);
                _referenceFamilies = families;
                _viewModel.SetReferenceSource(referencePath);
                ApplyCombinedFamilies();
                _viewModel.SetSuccessState();
            }
            catch (Exception ex)
            {
                if (generation != _loadGeneration) return;
                _viewModel.SetSuccessState();
                CustomMessageBoxService?.ShowWarning(
                    "Reference Load Failed",
                    $"Could not load the reference chromas: {ex.Message}",
                    owner);
            }
        }

        private void RemoveReferenceButton_Click(object sender, RoutedEventArgs e)
        {
            _referenceFamilies = new List<ChromaFamilyModel>();
            _viewModel.ClearReferenceSource();
            ApplyCombinedFamilies();
            _viewModel.SetSuccessState();
        }

        private void SelectFamilyButton_Click(object sender, RoutedEventArgs e) => SetCurrentFamilySelection(true);

        private void ClearFamilyButton_Click(object sender, RoutedEventArgs e) => SetCurrentFamilySelection(false);

        private void SetCurrentFamilySelection(bool isSelected)
        {
            if (_viewModel.SelectedFamily == null) return;
            foreach (ChromaSkinModel chroma in _viewModel.SelectedFamily.Chromas)
                chroma.IsSelected = isSelected;
            _viewModel.RefreshSelection();
        }

        private void LoadSelectedButton_Click(object sender, RoutedEventArgs e) => RequestSelection(false);

        private void AddToSceneButton_Click(object sender, RoutedEventArgs e) => RequestSelection(true);

        private void RequestSelection(bool addToScene)
        {
            var selected = _viewModel.SelectedChromas.ToList();
            if (selected.Count > 0 && !_viewModel.IsLoading)
                SelectionRequested?.Invoke(selected, addToScene);
        }

        private void ChangeSourceButton_Click(object sender, RoutedEventArgs e) =>
            SourceChangeRequested?.Invoke(this, EventArgs.Empty);

        private void CloseButton_Click(object sender, RoutedEventArgs e) =>
            CloseRequested?.Invoke(this, EventArgs.Empty);

        public void Reset()
        {
            _loadGeneration++;
            _currentFamilies.Clear();
            _referenceFamilies.Clear();
            _currentSkinsPath = null;
            _viewModel.Reset();
        }

        private void ApplyCombinedFamilies()
        {
            string selectedFamilyKey = _viewModel.SelectedFamily == null
                ? null
                : GetFamilyKey(_viewModel.SelectedFamily);
            List<ChromaFamilyModel> mergedFamilies = MergeFamilies(_currentFamilies, _referenceFamilies);
            _viewModel.SetFamilies(mergedFamilies);

            if (!string.IsNullOrWhiteSpace(selectedFamilyKey))
            {
                ChromaFamilyModel selectedFamily = mergedFamilies.FirstOrDefault(
                    family => string.Equals(GetFamilyKey(family), selectedFamilyKey, StringComparison.OrdinalIgnoreCase));
                if (selectedFamily != null)
                    _viewModel.SelectedFamily = selectedFamily;
            }
        }

        private static List<ChromaFamilyModel> MergeFamilies(
            IReadOnlyList<ChromaFamilyModel> currentFamilies,
            IReadOnlyList<ChromaFamilyModel> referenceFamilies)
        {
            var referenceByKey = referenceFamilies.ToDictionary(
                GetFamilyKey,
                StringComparer.OrdinalIgnoreCase);
            var merged = new List<ChromaFamilyModel>();
            var consumedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (ChromaFamilyModel currentFamily in currentFamilies)
            {
                string familyKey = GetFamilyKey(currentFamily);
                referenceByKey.TryGetValue(familyKey, out ChromaFamilyModel referenceFamily);
                merged.Add(MergeFamily(currentFamily, referenceFamily));
                consumedKeys.Add(familyKey);
            }

            foreach (ChromaFamilyModel referenceFamily in referenceFamilies)
            {
                string familyKey = GetFamilyKey(referenceFamily);
                if (!consumedKeys.Contains(familyKey))
                    merged.Add(MergeFamily(null, referenceFamily));
            }

            return merged;
        }

        private static string GetFamilyKey(ChromaFamilyModel family)
        {
            if (family == null) return string.Empty;

            string modelIdentity = string.IsNullOrWhiteSpace(family.ModelName)
                ? Path.GetFileNameWithoutExtension(family.ModelPath) ?? string.Empty
                : family.ModelName;

            int skinMarker = modelIdentity.IndexOf("_skin", StringComparison.OrdinalIgnoreCase);
            if (skinMarker > 0)
                modelIdentity = modelIdentity[..skinMarker];

            return $"{family.Name}\u001F{modelIdentity}";
        }

        private static ChromaFamilyModel MergeFamily(
            ChromaFamilyModel currentFamily,
            ChromaFamilyModel referenceFamily)
        {
            ChromaFamilyModel preferredFamily = currentFamily ?? referenceFamily;
            var mergedFamily = new ChromaFamilyModel
            {
                Name = preferredFamily.Name,
                ModelName = preferredFamily.ModelName,
                ModelPath = preferredFamily.ModelPath,
                PreviewImage = preferredFamily.PreviewImage,
                SwatchColor = preferredFamily.SwatchColor
            };

            IEnumerable<ChromaSkinModel> chromas =
                (currentFamily == null ? Enumerable.Empty<ChromaSkinModel>() : currentFamily.Chromas)
                .Concat(referenceFamily == null ? Enumerable.Empty<ChromaSkinModel>() : referenceFamily.Chromas)
                .OrderBy(chroma => GetChromaOrder(chroma.Name))
                .ThenBy(chroma => chroma.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(chroma => chroma.SourceKind);

            mergedFamily.Chromas.ReplaceRange(chromas);
            return mergedFamily;
        }

        private static void TagSource(
            IEnumerable<ChromaFamilyModel> families,
            ChromaSourceKind sourceKind,
            string sourceRoot)
        {
            foreach (ChromaSkinModel chroma in families.SelectMany(family => family.Chromas))
            {
                chroma.SourceKind = sourceKind;
                chroma.SourceRoot = sourceRoot;
            }
        }

        private static int GetChromaOrder(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return int.MaxValue;

            int start = name.Length;
            while (start > 0 && char.IsDigit(name[start - 1]))
                start--;

            return start < name.Length && int.TryParse(name[start..], out int value)
                ? value
                : int.MaxValue;
        }

        private static string NormalizePath(string path)
        {
            return string.IsNullOrWhiteSpace(path)
                ? string.Empty
                : Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        private static bool PathsEqual(string firstPath, string secondPath)
        {
            return string.Equals(
                NormalizePath(firstPath),
                NormalizePath(secondPath),
                StringComparison.OrdinalIgnoreCase);
        }
    }
}
