// url=https://github.com/TestAIAcc/SQLiteWithWPF/blob/main/Desktop.ImportTool/Views/DockingService.cs
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Threading;
using Telerik.Windows.Controls;
using Telerik.Windows.Controls.Docking;
using Desktop.ImportTool.Infrastructure;
using Desktop.ImportTool.Services;

namespace Desktop.ImportTool.Views
{
    public class DockingService : IDockingService, IDisposable
    {
        private readonly Window _owner;
        private readonly RadDocking _docking;
        private readonly RadPaneGroup _toolsGroup;
        private readonly object _paneGroupHint;

        private readonly Dictionary<string, RadPane> _panes = new Dictionary<string, RadPane>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, PlacementInfo> _lastPlacement = new Dictionary<string, PlacementInfo>(StringComparer.OrdinalIgnoreCase);

        // Monitoring timer to detect open/close changes robustly.
        private readonly DispatcherTimer _stateTimer;
        private readonly Dictionary<string, bool> _lastIsOpen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private readonly string[] _paneKeys = new[] { "Tasks", "History" };

        public DockingService(Window owner, RadDocking docking, object paneGroupHint)
        {
            _owner = owner;
            _docking = docking;
            _paneGroupHint = paneGroupHint;
        }

        public event EventHandler<PaneStateChangedEventArgs> PaneStateChanged;

        private void StateTimer_Tick(object sender, EventArgs e)
        {
            UpdatePaneStatesAndRaiseIfChanged();
        }

        private void UpdatePaneStatesAndRaiseIfChanged()
        {
            try
            {
                foreach (var key in _paneKeys)
                {
                    bool isOpen = false;
                    try { isOpen = IsPaneOpen(key); } catch { isOpen = false; }

                    if (!_lastIsOpen.TryGetValue(key, out var last) || last != isOpen)
                    {
                        _lastIsOpen[key] = isOpen;
                        try { PaneStateChanged?.Invoke(this, new PaneStateChangedEventArgs(key, isOpen)); } catch { }
                    }
                }
            }
            catch { /* swallow monitoring errors */ }
        }

        public void OpenPane(string paneKey)
        {
            if (string.IsNullOrWhiteSpace(paneKey)) return;

            var vm = _owner.DataContext as dynamic; // loose coupling
            if (vm == null) return;

            // Refresh underlying VM data before showing
            try
            {
                if (paneKey.Equals("Tasks", StringComparison.OrdinalIgnoreCase)) vm.TasksVM?.LoadTasks();
                else if (paneKey.Equals("History", StringComparison.OrdinalIgnoreCase)) vm.HistoryVM?.LoadHistory();
            }
            catch { }

            object viewInstance = null;
            try
            {
                if (paneKey.Equals("Tasks", StringComparison.OrdinalIgnoreCase)) viewInstance = vm.TasksView;
                else if (paneKey.Equals("History", StringComparison.OrdinalIgnoreCase)) viewInstance = vm.HistoryView;
            }
            catch { }

            if (viewInstance == null) return;

            // Load saved state to restore pane position
            var savedState = PaneStateService.LoadPaneState(paneKey);

            // FIRST: Check if pane already exists anywhere (docked or undocked/floating)
            // This prevents creating duplicates when pane is undocked
            var existingPane = FindCanonicalPaneByTagOrHeader(paneKey);
            if (existingPane != null)
            {
                // Pane exists - just make it visible and select it
                try
                {
                    // Set content if needed
                    if (!object.ReferenceEquals(existingPane.Content, viewInstance))
                        existingPane.Content = viewInstance;
                    
                    // Make visible
                    existingPane.IsHidden = false;
                    
                    // Restore to saved group if needed (only if currently in wrong group)
                    if (savedState != null && !string.IsNullOrEmpty(savedState.DockGroup) && savedState.IsDocked)
                    {
                        RestorePaneToGroup(existingPane, paneKey, savedState.DockGroup);
                    }
                    
                    // Select it
                    SelectPane(existingPane);
                    
                    // Update stored reference
                    _panes[paneKey] = existingPane;
                    
                    // Attach watcher if not already attached
                    AttachCloseWatcher(existingPane, paneKey);
                    
                    RaisePaneStateChanged(paneKey, true);
                    return;
                }
                catch { }
            }

            // SECOND: Try to find by content (in case tag/header doesn't match)
            var foundByContent = FindPaneByContent(viewInstance);
            if (foundByContent != null)
            {
                try
                {
                    // Update tag if needed
                    try { RadDocking.SetSerializationTag(foundByContent, paneKey); } catch { }
                    
                    // Make visible
                    foundByContent.IsHidden = false;
                    
                    // Select it
                    SelectPane(foundByContent);
                    
                    // Update stored reference
                    _panes[paneKey] = foundByContent;
                    
                    // Attach watcher
                    AttachCloseWatcher(foundByContent, paneKey);
                    
                    RaisePaneStateChanged(paneKey, true);
                    return;
                }
                catch { }
            }

            // THIRD: If we have a stored pane reference and it's still present anywhere, use it
            if (_panes.TryGetValue(paneKey, out var storedPane) && storedPane != null)
            {
                if (IsPanePresentAnywhere(storedPane))
                {
                    try
                    {
                        storedPane.IsHidden = false;
                        SelectPane(storedPane);
                        RaisePaneStateChanged(paneKey, true);
                        return;
                    }
                    catch { }
                }
                _panes[paneKey] = null;
            }

            // FOURTH: Create new pane only if none exists
            // This should rarely happen as panes should exist from XAML or be restored
            var pane = new RadPane 
            { 
                Header = paneKey, 
                Content = viewInstance, 
                CanUserClose = true,
                CanFloat = true
            };
            try { RadDocking.SetSerializationTag(pane, paneKey); } catch { }

            AttachCloseWatcher(pane, paneKey);

            // Restore to saved group or use default
            var hostGroup = ResolveHostGroupForOpen(paneKey) ?? CreateNewPaneGroupAtStart();
            if (hostGroup == null) throw new InvalidOperationException("No RadPaneGroup found to host panes.");

            try { hostGroup.Items.Insert(0, pane); } catch { try { hostGroup.Items.Add(pane); } catch { } }

            _panes[paneKey] = pane;
            RaisePaneStateChanged(paneKey, true);
            SelectPane(pane);
        }
        
        private void RestorePaneToGroup(RadPane pane, string paneKey, string targetGroupName)
        {
            if (pane == null || string.IsNullOrEmpty(targetGroupName)) return;
            
            try
            {
                var currentGroup = pane.Parent as RadPaneGroup;
                var targetGroup = _owner?.FindName(targetGroupName) as RadPaneGroup;
                
                if (targetGroup != null && !object.ReferenceEquals(currentGroup, targetGroup))
                {
                    // Check if target group exists in docking
                    if (_docking.GetAllChildren().OfType<RadPaneGroup>().Any(g => object.ReferenceEquals(g, targetGroup)))
                    {
                        try
                        {
                            currentGroup?.Items.Remove(pane);
                            targetGroup.Items.Insert(0, pane);
                        }
                        catch { }
                    }
                }
            }
            catch { }
        }

        public void ClosePane(string paneKey)
        {
            if (string.IsNullOrWhiteSpace(paneKey)) return;
            
            // Find the pane (searches both docked and floating)
            var pane = FindCanonicalPaneByTagOrHeader(paneKey);
            if (pane != null)
            {
                try
                {
                    // Hide the pane instead of removing it, so state can be restored
                    pane.IsHidden = true;
                    
                    // Clear stored reference
                    if (_panes.ContainsKey(paneKey))
                        _panes[paneKey] = null;
                    
                    // Raise event
                    RaisePaneStateChanged(paneKey, false);
                    return;
                }
                catch { }
            }
            
            // Fallback: remove all panes with this key
            if (_owner is MainWindow mw)
            {
                mw.RemoveAllPanesForKey(paneKey);
                RaisePaneStateChanged(paneKey, false);
            }
        }

        public bool IsPaneOpen(string paneKey)
        {
            if (string.IsNullOrWhiteSpace(paneKey)) return false;

            // Find the pane (searches both docked and floating)
            var pane = FindCanonicalPaneByTagOrHeader(paneKey);
            if (pane != null)
            {
                // Pane exists - check if it's visible (not hidden)
                // Undocked/floating panes are still considered "open"
                try
                {
                    return !pane.IsHidden;
                }
                catch { return true; } // If we can't check, assume it's open
            }

            return false;
        }

        // Raise event helper
        private void RaisePaneStateChanged(string paneKey, bool isOpen)
        {
            try
            {
                _lastIsOpen[paneKey] = isOpen;
            }
            catch { }
            try { PaneStateChanged?.Invoke(this, new PaneStateChangedEventArgs(paneKey, isOpen)); } catch { }
        }

        // Watch pane Unloaded / removed as best-effort (kept for immediate reaction)
        private void AttachCloseWatcher(RadPane pane, string paneKey)
        {
            if (pane == null || string.IsNullOrWhiteSpace(paneKey)) return;

            try
            {
                RoutedEventHandler unloaded = null;
                unloaded = (s, e) =>
                {
                    try
                    {
                        if (_panes.ContainsKey(paneKey) && object.ReferenceEquals(_panes[paneKey], pane))
                            _panes[paneKey] = null;
                    }
                    catch { }
                    try { RaisePaneStateChanged(paneKey, false); } catch { }
                    try { pane.Unloaded -= unloaded; } catch { }
                };
                pane.Unloaded += unloaded;
            }
            catch { }

            try
            {
                var parentGroup = pane.Parent as RadPaneGroup;
                if (parentGroup != null && parentGroup.Items is System.Collections.Specialized.INotifyCollectionChanged items)
                {
                    System.Collections.Specialized.NotifyCollectionChangedEventHandler handler = null;
                    handler = (s, e) =>
                    {
                        if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Remove ||
                            e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Replace)
                        {
                            var removed = e.OldItems?.OfType<object>().FirstOrDefault(x => object.ReferenceEquals(x, pane));
                            if (removed != null)
                            {
                                try
                                {
                                    if (_panes.ContainsKey(paneKey) && object.ReferenceEquals(_panes[paneKey], pane))
                                        _panes[paneKey] = null;
                                }
                                catch { }
                                try { RaisePaneStateChanged(paneKey, false); } catch { }
                                try { items.CollectionChanged -= handler; } catch { }
                            }
                        }
                    };
                    items.CollectionChanged += handler;
                }
            }
            catch { }
        }

        // Utility helpers (unchanged, robust lookups)

        private RadPane CreateOrFindPaneForKey(string paneKey, object viewInstance)
        {
            var byContent = FindPaneByContent(viewInstance);
            if (byContent != null) return byContent;
            var canonical = FindCanonicalPaneByTagOrHeader(paneKey);
            if (canonical != null) return canonical;
            // no existing - create new
            var pane = new RadPane { Header = paneKey, Content = viewInstance, CanUserClose = true };
            try { RadDocking.SetSerializationTag(pane, paneKey); } catch { }
            return pane;
        }

        private RadPaneGroup CreateNewPaneGroupAtStart()
        {
            try
            {
                var split = _docking.GetAllChildren().OfType<RadSplitContainer>().FirstOrDefault();
                if (split == null)
                {
                    split = new RadSplitContainer();
                    try { _docking.Items.Add(split); } catch { }
                }
                var created = new RadPaneGroup();
                try { split.Items.Insert(0, created); } catch { try { split.Items.Add(created); } catch { } }
                return created;
            }
            catch { return null; }
        }

        private void MovePaneToPreferredGroupIfNeeded(RadPane pane, string paneKey)
        {
            if (pane == null || string.IsNullOrWhiteSpace(paneKey)) return;
            try
            {
                RadPaneGroup preferred = null;
                if (_owner != null)
                {
                    preferred = _owner.FindName(paneKey + "PaneGroup") as RadPaneGroup;
                    if (preferred != null)
                    {
                        if (!_docking.GetAllChildren().OfType<RadPaneGroup>().Any(g => object.ReferenceEquals(g, preferred)))
                            preferred = null;
                    }
                }

                if (preferred != null)
                {
                    var current = pane.Parent as RadPaneGroup;
                    if (!object.ReferenceEquals(current, preferred))
                    {
                        try { current?.Items.Remove(pane); } catch { }
                        try { preferred.Items.Insert(0, pane); } catch { try { preferred.Items.Add(pane); } catch { } }
                        try { RadDocking.SetSerializationTag(pane, paneKey); } catch { }
                    }
                }
            }
            catch { }
        }

        private RadPane FindCanonicalPaneByTagOrHeader(string paneKey)
        {
            if (string.IsNullOrWhiteSpace(paneKey)) return null;
            try
            {
                // First search in docking control
                var panes = _docking.GetAllChildren().OfType<RadPane>().Where(p =>
                {
                    try
                    {
                        var tag = (RadDocking.GetSerializationTag(p) ?? p.Header)?.ToString() ?? string.Empty;
                        var hdr = (p.Header ?? string.Empty).ToString() ?? string.Empty;
                        return string.Equals(tag, paneKey, StringComparison.OrdinalIgnoreCase) ||
                               string.Equals(hdr, paneKey, StringComparison.OrdinalIgnoreCase);
                    }
                    catch { return false; }
                }).ToList();

                // Also search in floating windows
                try
                {
                    foreach (Window w in Application.Current.Windows)
                    {
                        if (w == _owner) continue; // Skip main window
                        var floatingPanes = FindPaneInVisualOrLogicalTree(w, paneKey);
                        if (floatingPanes != null)
                        {
                            panes.Add(floatingPanes);
                        }
                    }
                }
                catch { }

                if (!panes.Any()) return null;

                try
                {
                    var namedPane = _owner?.FindName(paneKey + "Pane") as RadPane;
                    var namedGroup = _owner?.FindName(paneKey + "PaneGroup") as RadPaneGroup;
                    if (namedPane != null && namedGroup != null)
                    {
                        if (panes.Any(p => object.ReferenceEquals(p, namedPane) && p.Parent is RadPaneGroup parent && object.ReferenceEquals(parent, namedGroup)))
                            return panes.First(p => object.ReferenceEquals(p, namedPane));
                    }
                }
                catch { }

                // Prefer non-hidden panes, but also return hidden ones (they can be shown)
                var nonHidden = panes.FirstOrDefault(p => { try { return !p.IsHidden; } catch { return true; } });
                if (nonHidden != null) return nonHidden;

                return panes.First();
            }
            catch { return null; }
        }

        private RadPane FindPaneByContent(object content)
        {
            if (content == null) return null;
            try
            {
                var groups = _docking.GetAllChildren().OfType<RadPaneGroup>();
                foreach (var g in groups)
                {
                    try
                    {
                        var p = g.Items.OfType<RadPane>().FirstOrDefault(x => object.ReferenceEquals(x.Content, content));
                        if (p != null) return p;
                    }
                    catch { }
                }
            }
            catch { }
            return null;
        }

        private RadPane FindPaneInVisualOrLogicalTree(DependencyObject root, string paneKey)
        {
            if (root == null || string.IsNullOrWhiteSpace(paneKey)) return null;
            try
            {
                var stack = new Stack<DependencyObject>();
                stack.Push(root);
                while (stack.Count > 0)
                {
                    var node = stack.Pop();
                    if (node is RadPane rp)
                    {
                        try
                        {
                            var tag = (RadDocking.GetSerializationTag(rp) ?? rp.Header)?.ToString() ?? string.Empty;
                            var hdr = (rp.Header ?? string.Empty).ToString() ?? string.Empty;
                            if (string.Equals(tag, paneKey, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(hdr, paneKey, StringComparison.OrdinalIgnoreCase))
                                return rp;
                        }
                        catch { }
                    }

                    try
                    {
                        foreach (var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
                            stack.Push(child);
                    }
                    catch { }
                }
            }
            catch { }
            return null;
        }

        private bool IsPanePresentAnywhere(RadPane pane)
        {
            if (pane == null) return false;

            try
            {
                var parent = pane.Parent as RadPaneGroup;
                if (parent != null && _docking.GetAllChildren().OfType<RadPaneGroup>().Any(g => object.ReferenceEquals(g, parent)))
                {
                    try { return parent.Items.OfType<object>().Any(i => object.ReferenceEquals(i, pane)); } catch { }
                }
            }
            catch { }

            try
            {
                foreach (Window w in Application.Current.Windows)
                {
                    var found = FindPaneInVisualOrLogicalTree(w, (RadDocking.GetSerializationTag(pane) ?? pane.Header)?.ToString() ?? string.Empty);
                    if (found != null && object.ReferenceEquals(found, pane)) return true;
                }
            }
            catch { }

            return false;
        }

        private void SelectPane(RadPane pane)
        {
            if (pane == null) return;
            try { pane.IsSelected = true; } catch { }
            try { (pane as FrameworkElement)?.BringIntoView(); } catch { }
        }

        private RadPaneGroup ResolveHostGroupForOpen(string paneKey)
        {
            try
            {
                // First, try to load saved state to get the correct group
                var savedState = PaneStateService.LoadPaneState(paneKey);
                if (savedState != null && !string.IsNullOrEmpty(savedState.DockGroup))
                {
                    if (_owner != null)
                    {
                        var savedGroup = _owner.FindName(savedState.DockGroup) as RadPaneGroup;
                        if (savedGroup != null && _docking.GetAllChildren().OfType<RadPaneGroup>().Any(g => object.ReferenceEquals(g, savedGroup)))
                            return savedGroup;
                    }
                }
                
                // Fallback to named group
                if (_owner != null)
                {
                    var named = _owner.FindName(paneKey + "PaneGroup") as RadPaneGroup;
                    if (named != null && _docking.GetAllChildren().OfType<RadPaneGroup>().Any(g => object.ReferenceEquals(g, named)))
                        return named;
                }

                // Try to find group that already has this pane
                var groups = _docking.GetAllChildren().OfType<RadPaneGroup>();
                foreach (var g in groups)
                {
                    try
                    {
                        var has = g.Items.OfType<RadPane>().Any(p =>
                        {
                            var tag = (RadDocking.GetSerializationTag(p) ?? p.Header)?.ToString() ?? string.Empty;
                            var hdr = (p.Header ?? string.Empty).ToString() ?? string.Empty;
                            return string.Equals(tag, paneKey, StringComparison.OrdinalIgnoreCase)
                                || string.Equals(hdr, paneKey, StringComparison.OrdinalIgnoreCase);
                        });
                        if (has) return g;
                    }
                    catch { }
                }

                if (_lastPlacement.TryGetValue(paneKey, out var placement) && placement != null && placement.Group != null)
                {
                    if (_docking.GetAllChildren().OfType<RadPaneGroup>().Any(g => object.ReferenceEquals(g, placement.Group)))
                        return placement.Group;
                }
            }
            catch { }

            return _docking.GetAllChildren().OfType<RadPaneGroup>().FirstOrDefault();
        }

        // IDisposable
        public void Dispose()
        {
            try
            {
                _stateTimer?.Stop();
                _stateTimer.Tick -= StateTimer_Tick;
            }
            catch { }
        }

        private class PlacementInfo { public RadPaneGroup Group; public int Index; }
    }
}