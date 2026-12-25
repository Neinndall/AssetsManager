using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using Material.Icons;
using AssetsManager.Services.Formatting;
using AssetsManager.Utils;
using AssetsManager.Views.Helpers;
using AssetsManager.Views.Models.Explorer;
using AssetsManager.Views.Models.Wad;

namespace AssetsManager.Views.Models.Dialogs.Controls
{
    public enum NewAssetExportStatus
    {
        NotExported,
        Success,
        Failed
    }

    /// <summary>
    /// Grid card model for the "Results" view. Wraps a diff plus its extraction
    /// outcome and exposes the exact properties the card template binds to.
    /// </summary>
    public class WadResultItemModel : INotifyPropertyChanged, IMultiSelectable
    {
        private static readonly IBrush BrushSuccess = new SolidColorBrush(Color.Parse("#10B981"));
        private static readonly IBrush BrushFailed = new SolidColorBrush(Color.Parse("#EF4444"));
        private static readonly IBrush BrushQueued = new SolidColorBrush(Color.Parse("#1E293B"));
        private static readonly IBrush BrushNew = new SolidColorBrush(Color.Parse("#34D399"));
        private static readonly IBrush BrushModified = new SolidColorBrush(Color.Parse("#38BDF8"));
        private static readonly IBrush BrushRemoved = new SolidColorBrush(Color.Parse("#F87171"));
        private static readonly IBrush BrushRenamed = new SolidColorBrush(Color.Parse("#F59E0B"));

        private ExtractResultItem _result;
        private bool _isSelected;
        private bool _isMultiSelected;
        private readonly WadExportMode _defaultMode;

        public WadResultItemModel(SerializableChunkDiff diff, WadExportMode defaultMode = WadExportMode.Original)
        {
            Diff = diff;
            _defaultMode = defaultMode;
            Diff.PropertyChanged += (s, e) =>
            {
                if (e.PropertyName == nameof(SerializableChunkDiff.ImagePreview))
                {
                    OnPropertyChanged(nameof(ImagePreview));
                }
            };
        }

        public WadResultItemModel(ExtractResultItem result) : this(result.Diff, result.Mode)
        {
            _result = result;
        }

        public SerializableChunkDiff Diff { get; }

        public NewAssetExportStatus Status =>
            _result == null ? NewAssetExportStatus.NotExported
            : _result.Success ? NewAssetExportStatus.Success
            : NewAssetExportStatus.Failed;

        public string FileName => Diff.FileName;
        public string DisplayPath => Diff.DisplayPath;
        public string NewSizeString => Diff.NewSizeString;
        public string DisplaySizeString => Diff.Type == ChunkDiffType.Removed ? Diff.OldSizeString : Diff.NewSizeString;
        public string ErrorMessage => _result?.ErrorMessage;
        public string OutputPath => _result?.OutputPath;

        public WadExportMode Mode => _result?.Mode ?? _defaultMode;

        public string ExtensionDisplay => Path.GetExtension(Diff.FileName).TrimStart('.').ToUpperInvariant();
        public MaterialIconKind IconKind => NodeIconResolver.ResolveByExtension(Path.GetExtension(Diff.FileName)).Kind;
        public IBrush IconColor => NodeIconResolver.ResolveByExtension(Path.GetExtension(Diff.FileName)).Color;

        public bool IsSuccess => Status == NewAssetExportStatus.Success;
        public bool IsFailed => Status == NewAssetExportStatus.Failed;
        public bool IsNotExported => Status == NewAssetExportStatus.NotExported;
        public bool CanExport => Diff.Type is ChunkDiffType.New
            or ChunkDiffType.Modified
            or ChunkDiffType.Renamed
            or ChunkDiffType.Removed;

        public bool CanSmartSave =>
            !SupportedFileTypes.IsAudioBank(Diff.FileName) &&
            !string.Equals(Path.GetExtension(Diff.FileName), ".wem", StringComparison.OrdinalIgnoreCase);

        public string StatusLabel => Status switch
        {
            NewAssetExportStatus.Success => "EXPORTED",
            NewAssetExportStatus.Failed => "FAILED",
            _ when Diff.Type == ChunkDiffType.New => "QUEUED",
            _ => Diff.Type.ToString().ToUpperInvariant()
        };

        public IBrush StatusBrush
        {
            get
            {
                if (Status == NewAssetExportStatus.Success) return BrushSuccess;
                if (Status == NewAssetExportStatus.Failed) return BrushFailed;
                if (Diff.Type == ChunkDiffType.New) return BrushQueued;

                return Diff.Type switch
                {
                    ChunkDiffType.New => BrushNew,
                    ChunkDiffType.Modified => BrushModified,
                    ChunkDiffType.Removed => BrushRemoved,
                    ChunkDiffType.Renamed => BrushRenamed,
                    _ => BrushQueued
                };
            }
        }

        public string ModeText => Mode == WadExportMode.Smart ? "Smart" : "Original";

        public IImage ImagePreview
        {
            get => Diff.ImagePreview;
            set => Diff.ImagePreview = value;
        }

        public bool IsSelected
        {
            get => _isSelected;
            set { if (_isSelected != value) { _isSelected = value; OnPropertyChanged(); } }
        }

        public bool IsMultiSelected
        {
            get => _isMultiSelected;
            set { if (_isMultiSelected != value) { _isMultiSelected = value; OnPropertyChanged(); } }
        }

        public void UpdateResult(ExtractResultItem result)
        {
            _result = result;
            OnPropertyChanged(nameof(Status));
            OnPropertyChanged(nameof(IsSuccess));
            OnPropertyChanged(nameof(IsFailed));
            OnPropertyChanged(nameof(IsNotExported));
            OnPropertyChanged(nameof(ErrorMessage));
            OnPropertyChanged(nameof(OutputPath));
            OnPropertyChanged(nameof(Mode));
            OnPropertyChanged(nameof(ModeText));
            OnPropertyChanged(nameof(StatusLabel));
            OnPropertyChanged(nameof(StatusBrush));
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string name = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
