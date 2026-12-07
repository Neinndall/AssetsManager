using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using AssetsManager.Views.Models.Viewer;

namespace AssetsManager.Views.Controls.Viewer
{
    public partial class StudioBrowserControl : UserControl
    {
        internal StudioControl Owner { get; set; }
        internal TreeView BrowserTree => StudioBrowser;

        public StudioBrowserControl()
        {
            InitializeComponent();
            StudioBrowser.AddHandler(InputElement.PointerPressedEvent, BrowserTree_PointerPressed, RoutingStrategies.Tunnel);
            StudioBrowser.ContainerPrepared += BrowserTree_ContainerPrepared;
        }

        private void BrowserTree_ContainerPrepared(object sender, ContainerPreparedEventArgs e)
        {
            if (e.Container is TreeViewItem item)
            {
                item.PropertyChanged -= TreeViewItem_PropertyChanged;
                item.PropertyChanged += TreeViewItem_PropertyChanged;
                item.ContainerPrepared -= BrowserTree_ContainerPrepared;
                item.ContainerPrepared += BrowserTree_ContainerPrepared;
            }
        }

        private void TreeViewItem_PropertyChanged(object sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == TreeViewItem.IsExpandedProperty && e.NewValue is true && sender is TreeViewItem item)
            {
                Owner?.BrowserItem_Expanded(item);
            }
        }

        private void BrowserTree_PointerPressed(object sender, PointerPressedEventArgs e)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            if (e.Source is Visual v)
            {
                // Do not toggle expand if user clicked an interactive button (e.g. eye or add-to-scene)
                if (v is Button or ToggleButton || v.FindAncestorOfType<Button>() != null || v.FindAncestorOfType<ToggleButton>() != null)
                    return;
                var tvi = v as TreeViewItem ?? v.FindAncestorOfType<TreeViewItem>();
                if (tvi != null && tvi.DataContext is StudioBrowserFolder or StudioSkinItem or StudioBrowserSection or MapBrowserNode)
                {
                    if (tvi.DataContext is MapBrowserNode mapNode && mapNode.Children.Count == 0)
                        return;
                    StudioBrowser.SelectedItem = tvi.DataContext;
                    tvi.IsExpanded = !tvi.IsExpanded;
                    e.Handled = true;
                }
            }
        }

        private void AddSkinToScene_Click(object sender, RoutedEventArgs e) => Owner?.AddSkinToScene_Click(sender, e);
        private void BrowseRoot_Click(object sender, RoutedEventArgs e) => Owner?.BrowseRoot_Click(sender, e);
        private void RemoveFolder_Click(object sender, RoutedEventArgs e) => Owner?.RemoveFolder_Click(sender, e);
        private void CloseProject_Click(object sender, RoutedEventArgs e) => Owner?.CloseProject_Click(sender, e);
        private void ExitStudio_Click(object sender, RoutedEventArgs e) => Owner?.ExitStudio_Click(sender, e);
        private void MapBrowserEye_Click(object sender, RoutedEventArgs e) => Owner?.MapBrowserEye_Click(sender, e);
        private void MapBrowserEye_PointerPressed(object sender, PointerPressedEventArgs e) => Owner?.MapBrowserEye_PreviewMouseLeftButtonDown(sender, e);
        private void OpenChromaLibrary_Click(object sender, RoutedEventArgs e) => Owner?.OpenChromaLibrary_Click(sender, e);
        private void OpenSkinInNewTab_Click(object sender, RoutedEventArgs e) => Owner?.OpenSkinInNewTab_Click(sender, e);
        private void SearchQuery_TextChanged(object sender, TextChangedEventArgs e) => Owner?.SearchQuery_TextChanged(sender, e);
        private void StudioBrowser_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            object selected = e.AddedItems.Count > 0 ? e.AddedItems[0] : StudioBrowser.SelectedItem;
            Owner?.StudioBrowser_SelectedItemChanged(selected);
        }
        private void StudioOptions_Click(object sender, RoutedEventArgs e) => Owner?.StudioOptions_Click(sender, e);
    }
}
