using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AssetsManager.Services.Explorer;
using AssetsManager.Views.Models.Dialogs;

namespace AssetsManager.Views.Dialogs
{
    public partial class ImageMergerWindow : Window
    {
        private readonly ImageMergerService _imageMergerService;
        public ImageMergerModel ViewModel { get; }

        public ImageMergerWindow() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public ImageMergerWindow(ImageMergerService imageMergerService)
        {
            _imageMergerService = imageMergerService;
            ViewModel = new ImageMergerModel(_imageMergerService.Items);

            InitializeComponent();
            DataContext = ViewModel;

            _imageMergerService.Items.CollectionChanged += OnItemsChanged;
            ViewModel.PropertyChanged += OnViewModelPropertyChanged;

            Opened += async (_, _) =>
            {
                UpdateZoomLabel();
                await _imageMergerService.RenderMergedImageAsync(ViewModel);
            };
            Closing += (_, _) =>
            {
                _imageMergerService.Items.CollectionChanged -= OnItemsChanged;
                ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
            };
        }

        private void OnItemsChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            Dispatcher.UIThread.Post(async () =>
            {
                await _imageMergerService.RenderMergedImageAsync(ViewModel);
            });
        }

        private async void OnViewModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(ImageMergerModel.Columns) or nameof(ImageMergerModel.Margin))
            {
                await _imageMergerService.RenderMergedImageAsync(ViewModel);
            }
            else if (e.PropertyName == nameof(ImageMergerModel.Zoom))
            {
                UpdateZoomLabel();
            }
        }

        private void UpdateZoomLabel()
        {
            if (TxtZoomPercent != null)
            {
                TxtZoomPercent.Text = $"{(int)Math.Round(ViewModel.Zoom * 100)}%";
            }
        }

        private async void AddImages_Click(object sender, RoutedEventArgs e)
            => await _imageMergerService.AddImagesFromDialogAsync(this);

        private void MoveUp_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is ImageMergerItem item)
            {
                int idx = _imageMergerService.Items.IndexOf(item);
                if (idx > 0) _imageMergerService.Items.Move(idx, idx - 1);
            }
        }

        private void MoveDown_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is ImageMergerItem item)
            {
                int idx = _imageMergerService.Items.IndexOf(item);
                if (idx >= 0 && idx < _imageMergerService.Items.Count - 1)
                    _imageMergerService.Items.Move(idx, idx + 1);
            }
        }

        private void RemoveItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is ImageMergerItem item)
            {
                _imageMergerService.Items.Remove(item);
            }
        }

        private void ClearAll_Click(object sender, RoutedEventArgs e) => _imageMergerService.Clear();

        private async void ExportPng_Click(object sender, RoutedEventArgs e)
            => await _imageMergerService.ExportImageAsync(ViewModel.PreviewImage, this);
    }
}
