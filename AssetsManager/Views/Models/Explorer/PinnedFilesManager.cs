using System.ComponentModel;
using System.Linq;
using AssetsManager.Utils.Framework;
using AssetsManager.Utils;

namespace AssetsManager.Views.Models.Explorer
{
    public class PinnedFilesManager : INotifyPropertyChanged
    {
        public ObservableRangeCollection<PinnedFileModel> PinnedFiles { get; set; }

        private PinnedFileModel _selectedFile;
        public PinnedFileModel SelectedFile
        {
            get => _selectedFile;
            set
            {
                if (_selectedFile != value)
                {
                    if (_selectedFile != null) _selectedFile.IsSelected = false;
                    _selectedFile = value;
                    if (_selectedFile != null) _selectedFile.IsSelected = true;
                    OnPropertyChanged(nameof(SelectedFile));
                }
            }
        }

        public PinnedFilesManager()
        {
            PinnedFiles = new ObservableRangeCollection<PinnedFileModel>();
        }

        public void PinFile(FileSystemNodeModel node, bool isExplicitPin = false)
        {
            if (node == null) return;

            // A tree selection can refer to an already open tab, including a pinned one.
            var existing = PinnedFiles.FirstOrDefault(tab => tab.Node == node);
            if (existing != null)
            {
                if (isExplicitPin) existing.IsPinned = true;
                SelectedFile = existing;
                return;
            }

            if (!isExplicitPin)
            {
                bool isImage = SupportedFileTypes.IsImage(node.Extension);
                var temporary = PinnedFiles.FirstOrDefault(tab =>
                    !tab.IsPinned && SupportedFileTypes.IsImage(tab.Node.Extension) == isImage);
                if (temporary != null)
                {
                    temporary.Node = node;
                    if (SelectedFile == temporary)
                        OnPropertyChanged(nameof(SelectedFile));
                    else
                        SelectedFile = temporary;
                    return;
                }
            }

            var tab = new PinnedFileModel(node) { IsPinned = isExplicitPin };
            PinnedFiles.Add(tab);
            SelectedFile = tab;
        }

        public void UnpinFile(PinnedFileModel fileToUnpin)
        {
            if (fileToUnpin == null) return;

            int index = PinnedFiles.IndexOf(fileToUnpin);
            if (index != -1)
            {
                PinnedFiles.RemoveAt(index);
                if (SelectedFile == fileToUnpin)
                {
                    SelectedFile = PinnedFiles.Count > 0 ? PinnedFiles[System.Math.Max(0, index - 1)] : null;
                }
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected virtual void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}

