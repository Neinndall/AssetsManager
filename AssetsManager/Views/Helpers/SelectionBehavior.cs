using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace AssetsManager.Views.Helpers
{
    /// <summary>
    /// Shared Avalonia multi-selection orchestrator for TreeViews (<see cref="ISelectableTreeNode"/>)
    /// and flat/grid collections (<see cref="IMultiSelectable"/>).
    /// Centralizes Ctrl+Click toggle, Shift+Click range selection, Ctrl+A, Escape, and right-click preservation.
    /// </summary>
    public static class SelectionBehavior
    {
        public static readonly AttachedProperty<bool> IsMultiSelectedProperty =
            AvaloniaProperty.RegisterAttached<Control, bool>("IsMultiSelected", typeof(SelectionBehavior));

        static SelectionBehavior()
        {
            IsMultiSelectedProperty.Changed.AddClassHandler<Control>((control, e) =>
            {
                control.Classes.Set("multi-selected", e.GetNewValue<bool>());
            });
        }

        public static bool GetIsMultiSelected(Control control) => control.GetValue(IsMultiSelectedProperty);
        public static void SetIsMultiSelected(Control control, bool value) => control.SetValue(IsMultiSelectedProperty, value);
        public static List<TNode> CollectVisibleTreeItems<TNode>(
            IEnumerable<TNode> roots,
            Func<TNode, bool> predicate = null)
            where TNode : class, ISelectableTreeNode
        {
            var result = new List<TNode>();
            if (roots == null) return result;

            void Walk(System.Collections.IEnumerable nodes)
            {
                if (nodes == null) return;
                foreach (var obj in nodes)
                {
                    if (obj is not TNode node) continue;
                    if (!node.IsSelectionVisible) continue;
                    if (predicate != null && !predicate(node)) continue;

                    result.Add(node);
                    if (node.IsExpanded && node.SelectionChildren != null)
                    {
                        Walk(node.SelectionChildren);
                    }
                }
            }

            Walk(roots);
            return result;
        }
    }

    /// <summary>
    /// Tracks active multi-selection state and range anchor for a single TreeView or GridView host.
    /// </summary>
    public sealed class SelectionSession<TItem> where TItem : class, IMultiSelectable
    {
        private readonly List<TItem> _selectedItems = new();
        private readonly HashSet<TItem> _selectedSet = new();

        public IReadOnlyList<TItem> SelectedItems => _selectedItems;
        public int Count => _selectedItems.Count;
        public TItem Anchor { get; set; }

        public bool Contains(TItem item) => item != null && _selectedSet.Contains(item);

        public void SetSelected(TItem item, bool selected)
        {
            if (item == null) return;
            item.IsMultiSelected = selected;
            if (selected)
            {
                if (_selectedSet.Add(item)) _selectedItems.Add(item);
            }
            else if (_selectedSet.Remove(item))
            {
                _selectedItems.Remove(item);
            }
        }

        public void Clear(bool resetAnchor = false)
        {
            for (int i = 0; i < _selectedItems.Count; i++)
            {
                _selectedItems[i].IsMultiSelected = false;
            }
            _selectedItems.Clear();
            _selectedSet.Clear();
            if (resetAnchor) Anchor = null;
        }

        public void SelectAll(IReadOnlyList<TItem> visibleItems)
        {
            if (visibleItems == null || visibleItems.Count == 0) return;
            for (int i = 0; i < visibleItems.Count; i++)
            {
                SetSelected(visibleItems[i], true);
            }
            Anchor ??= visibleItems[0];
        }

        /// <summary>
        /// Handles Ctrl+A (Select All) and Escape (Clear Selection). Returns true if selection changed.
        /// </summary>
        public bool HandleKeyDown(KeyEventArgs e, Func<IReadOnlyList<TItem>> visibleItemsProvider)
        {
            if (e.Key == Key.A && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                SelectAll(visibleItemsProvider?.Invoke());
                e.Handled = true;
                return true;
            }

            if (e.Key == Key.Escape && _selectedItems.Count > 0)
            {
                Clear(resetAnchor: false);
                e.Handled = true;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Preserves an existing multi-selection when right-clicking a selected item;
        /// otherwise clears previous multi-selection and updates the anchor.
        /// Returns true if multi-selection was cleared.
        /// </summary>
        public bool HandleRightClick(TItem target)
        {
            if (target == null) return false;
            if (_selectedSet.Contains(target)) return false;

            Clear(resetAnchor: false);
            Anchor = target;
            return true;
        }

        /// <summary>
        /// Handles left-click with Shift (range) or Ctrl (toggle).
        /// Returns true when consumed as a multi-selection gesture; false for a normal primary click.
        /// </summary>
        public bool HandleLeftClick(
            TItem target,
            KeyModifiers modifiers,
            Func<IReadOnlyList<TItem>> visibleItemsProvider,
            TItem fallbackAnchor = null)
        {
            if (target == null) return false;

            bool isCtrl = modifiers.HasFlag(KeyModifiers.Control);
            bool isShift = modifiers.HasFlag(KeyModifiers.Shift);

            if (isShift)
            {
                var visible = visibleItemsProvider?.Invoke();
                var anchor = Anchor ?? fallbackAnchor;
                int targetIdx = visible != null ? IndexOf(visible, target) : -1;
                int anchorIdx = visible != null && anchor != null ? IndexOf(visible, anchor) : -1;

                if (!isCtrl) Clear(resetAnchor: false);

                if (targetIdx >= 0 && anchorIdx >= 0)
                {
                    int start = Math.Min(anchorIdx, targetIdx);
                    int end = Math.Max(anchorIdx, targetIdx);
                    for (int i = start; i <= end; i++)
                    {
                        SetSelected(visible[i], true);
                    }
                }
                else
                {
                    SetSelected(target, true);
                    Anchor = target;
                }

                return true;
            }

            if (isCtrl)
            {
                var prior = Anchor ?? fallbackAnchor;
                if (_selectedItems.Count == 0 && prior != null && !ReferenceEquals(prior, target))
                {
                    SetSelected(prior, true);
                }

                SetSelected(target, !target.IsMultiSelected);
                Anchor = target;
                return true;
            }

            // Primary click clears multi-selection and establishes the new anchor.
            if (_selectedItems.Count > 0) Clear(resetAnchor: false);
            Anchor = target;
            return false;
        }

        public List<TItem> ResolveBatchTargets(TItem contextItem)
        {
            if (contextItem != null && _selectedSet.Contains(contextItem) && _selectedItems.Count > 0)
            {
                return new List<TItem>(_selectedItems);
            }
            return contextItem != null ? new List<TItem> { contextItem } : new List<TItem>();
        }

        private static int IndexOf(IReadOnlyList<TItem> items, TItem target)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (ReferenceEquals(items[i], target)) return i;
            }
            return -1;
        }
    }
}
