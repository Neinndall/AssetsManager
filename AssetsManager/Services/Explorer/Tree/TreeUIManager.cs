using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using AssetsManager.Utils.Framework;
using AssetsManager.Views.Models.Explorer;

namespace AssetsManager.Services.Explorer.Tree
{
    public class TreeUIManager
    {
        private readonly ConditionalWeakTable<ItemsControl, CancellationTokenSource> _navigation = new();

        public async void SelectAndFocusNode(ItemsControl treeView, ObservableRangeCollection<FileSystemNodeModel> rootNodes,
            FileSystemNodeModel node, bool focusNode = true) =>
            await SelectAndFocusNodeAsync(treeView, rootNodes, node, focusNode);

        public void CancelNavigation(ItemsControl treeView)
        {
            if (treeView != null && _navigation.TryGetValue(treeView, out var source)) source.Cancel();
        }

        public async Task<bool> ScrollToStartAsync(ItemsControl treeView)
        {
            if (treeView == null) return false;
            Dispatcher.UIThread.VerifyAccess();
            CancelNavigation(treeView);
            using var source = new CancellationTokenSource();
            _navigation.Remove(treeView);
            _navigation.Add(treeView, source);
            try
            {
                return await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (source.IsCancellationRequested) return false;
                    treeView.UpdateLayout();
                    var scroll = treeView.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();
                    if (scroll == null) return false;
                    scroll.Offset = new Vector(scroll.Offset.X, 0);
                    return true;
                }, DispatcherPriority.Background);
            }
            catch (OperationCanceledException) when (source.IsCancellationRequested) { return false; }
            finally
            {
                if (_navigation.TryGetValue(treeView, out var current) && ReferenceEquals(current, source))
                    _navigation.Remove(treeView);
            }
        }

        public async Task<bool> SelectAndFocusNodeAsync(ItemsControl treeView,
            ObservableRangeCollection<FileSystemNodeModel> rootNodes, FileSystemNodeModel node,
            bool focusNode = true, CancellationToken cancellationToken = default)
        {
            if (treeView == null) return false;
            Dispatcher.UIThread.VerifyAccess();
            CancelNavigation(treeView);
            var path = FindNodePath(rootNodes, node);
            if (path == null) return false;

            using var source = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _navigation.Remove(treeView);
            _navigation.Add(treeView, source);
            try
            {
                return await NavigatePathAsync(treeView, path, node, focusNode, source.Token);
            }
            catch (OperationCanceledException) when (source.IsCancellationRequested) { return false; }
            finally
            {
                if (_navigation.TryGetValue(treeView, out var current) && ReferenceEquals(current, source))
                    _navigation.Remove(treeView);
            }
        }

        private static async Task<bool> NavigatePathAsync(ItemsControl container, List<FileSystemNodeModel> path,
            FileSystemNodeModel target, bool focus, CancellationToken cancellationToken)
        {
            // Expand all ancestor viewmodels first so Avalonia realizes their containers
            for (int i = 0; i < path.Count - 1; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                path[i].IsExpanded = true;
            }

            await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            cancellationToken.ThrowIfCancellationRequested();
            container.UpdateLayout();

            if (container is TreeView tree)
            {
                tree.SelectedItem = target;
            }
            target.IsSelected = true;

            for (int attempt = 0; attempt < 4; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var item = FindTreeViewItem(container, target);
                if (item != null)
                {
                    item.BringIntoView();
                    item.IsSelected = true;
                    if (focus) item.Focus();
                    return true;
                }

                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                container.UpdateLayout();
            }

            return true;
        }

        private static TreeViewItem FindTreeViewItem(ItemsControl owner, FileSystemNodeModel target)
        {
            if (owner.ContainerFromItem(target) is TreeViewItem direct) return direct;
            return owner.GetVisualDescendants()
                .OfType<TreeViewItem>()
                .FirstOrDefault(tvi => ReferenceEquals(tvi.DataContext, target));
        }

        public List<FileSystemNodeModel> FindNodePath(IEnumerable<FileSystemNodeModel> nodes, FileSystemNodeModel nodeToFind)
        {
            if (nodes == null || nodeToFind == null) return null;
            var path = new List<FileSystemNodeModel>();
            var visited = new HashSet<FileSystemNodeModel>();
            for (var current = nodeToFind; current != null; current = current.Parent)
            {
                if (!visited.Add(current)) return null;
                path.Add(current);
            }
            // A local tree can start below the filesystem parent retained for breadcrumbs.
            var root = nodes.FirstOrDefault(visited.Contains);
            if (root == null) return null;
            int depth = path.IndexOf(root) + 1;
            path.RemoveRange(depth, path.Count - depth);
            path.Reverse();
            return path;
        }

        public void CollapseAll(FileSystemNodeModel node)
        {
            if (node == null) return;
            node.IsExpanded = false;
            var children = node.LoadedChildren;
            if (children != null)
            {
                foreach (var child in children)
                    CollapseAll(child);
            }
        }

        public TreeViewItem SafeVisualUpwardSearch(Visual source)
        {
            return source?.FindAncestorOfType<TreeViewItem>(includeSelf: true);
        }

        public List<FileSystemNodeModel> GetSelectedNodes(IEnumerable<FileSystemNodeModel> rootNodes, FileSystemNodeModel currentSelectedItem)
        {
            var selected = new List<FileSystemNodeModel>();
            FindMultiSelectedNodes(rootNodes, selected);

            if (selected.Count > 0)
            {
                if (currentSelectedItem != null && !selected.Contains(currentSelectedItem) && !selected.Any(n => IsAncestor(currentSelectedItem, n)))
                {
                    selected.Insert(0, currentSelectedItem);
                }
                return selected;
            }

            return currentSelectedItem != null ? new List<FileSystemNodeModel> { currentSelectedItem } : new List<FileSystemNodeModel>();
        }

        private bool IsAncestor(FileSystemNodeModel potentialAncestor, FileSystemNodeModel node)
        {
            for (var p = node.Parent; p != null; p = p.Parent)
            {
                if (p == potentialAncestor) return true;
            }
            return false;
        }

        private void FindMultiSelectedNodes(IEnumerable<FileSystemNodeModel> nodes, List<FileSystemNodeModel> result)
        {
            if (nodes == null) return;
            foreach (var node in nodes)
            {
                if (node.IsMultiSelected) result.Add(node);
                var children = node.LoadedChildren;
                if (children != null) FindMultiSelectedNodes(children, result);
            }
        }
    }
}
