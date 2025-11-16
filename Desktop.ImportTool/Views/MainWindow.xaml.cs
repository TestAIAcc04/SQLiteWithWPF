using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Desktop.ImportTool.ViewModels;
using Desktop.ImportTool.Models;
using Desktop.ImportTool.Services;
using Telerik.Windows.Controls;
using Telerik.Windows.Controls.Docking;

namespace Desktop.ImportTool.Views
{
    public partial class MainWindow : Window
    {
        private DockingService _dockingService;
        private const string LayoutFile = "docking_layout.xml";

        public MainWindow()
        {
            InitializeComponent();

            // Avoid biasing DockingService with a single group - pass null
            _dockingService = new DockingService(this, Docking, null);

            DataContext = new MainWindowViewModel(_dockingService);

            Loaded += MainWindow_Loaded;
            Closing += MainWindow_Closing;
            
            // Attach pane close handlers
            AttachPaneCloseHandlers();
        }
        
        private void AttachPaneCloseHandlers()
        {
            try
            {
                // Attach IsHiddenChanged event to panes when they're loaded
                // We'll attach to panes after they're created/restored
                Docking.Loaded += (s, e) =>
                {
                    AttachPaneEvents();
                };
                
                // Also attach immediately if docking is already loaded
                if (Docking.IsLoaded)
                {
                    AttachPaneEvents();
                }
            }
            catch { }
        }
        
        private void AttachPaneEvents()
        {
            try
            {
                var tasksPane = FindAnyPaneByKey("Tasks");
                var historyPane = FindAnyPaneByKey("History");
                
                if (tasksPane != null)
                {
                    AttachPaneHiddenChanged(tasksPane, "Tasks");
                }
                
                if (historyPane != null)
                {
                    AttachPaneHiddenChanged(historyPane, "History");
                }
            }
            catch { }
        }
        
        private void AttachPaneHiddenChanged(RadPane pane, string paneKey)
        {
            if (pane == null || string.IsNullOrEmpty(paneKey)) return;
            
            try
            {
                // Use reflection to attach to IsHiddenChanged event (Telerik 2016 API)
                var eventInfo = pane.GetType().GetEvent("IsHiddenChanged");
                if (eventInfo != null)
                {
                    EventHandler handler = (s, e) =>
                    {
                        try
                        {
                            var p = s as RadPane;
                            if (p == null) return;
                            
                            var vm = DataContext as MainWindowViewModel;
                            if (vm == null) return;
                            
                            // Use DockingService to check if pane is actually open (handles both docked and floating)
                            // This ensures undocked panes are still considered "open"
                            var isActuallyOpen = _dockingService.IsPaneOpen(paneKey);
                            
                            if (string.Equals(paneKey, "Tasks", StringComparison.OrdinalIgnoreCase))
                            {
                                // Sync toggle button with actual pane state (not just IsHidden)
                                if (vm.ViewStateTasks != isActuallyOpen)
                                {
                                    vm.ViewStateTasks = isActuallyOpen;
                                }
                                SavePaneState(p, "Tasks");
                            }
                            else if (string.Equals(paneKey, "History", StringComparison.OrdinalIgnoreCase))
                            {
                                // Sync toggle button with actual pane state (not just IsHidden)
                                if (vm.ViewStateHistory != isActuallyOpen)
                                {
                                    vm.ViewStateHistory = isActuallyOpen;
                                }
                                SavePaneState(p, "History");
                            }
                        }
                        catch { }
                    };
                    
                    eventInfo.AddEventHandler(pane, handler);
                }
            }
            catch { }
        }

        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    // Check if this is first run (no layout file)
                    bool isFirstRun = !System.IO.File.Exists(LayoutFile);
                    
                    if (isFirstRun)
                    {
                        // First run: Initialize panes from XAML before loading layout
                        // This ensures panes have content and are in groups (for tab headers)
                        InitializeFirstRunPanes();
                    }
                    else
                    {
                        // Subsequent runs: Load saved layout first
                        LoadLayout();
                    }
                    
                    // Ensure pane contents are set (for both first run and subsequent runs)
                    RestorePaneContents();
                    
                    // Ensure all panes have consistent properties
                    EnsurePaneProperties();
                    
                    // Attach pane events after panes are loaded
                    AttachPaneEvents();
                    
                    // Sync ToggleButton states with actual pane states (check both docked and floating)
                    SyncToggleButtonStates();
                    
                    // If panes should be open but aren't visible, open them
                    var vm = DataContext as MainWindowViewModel;
                    if (vm != null)
                    {
                        if (vm.ViewStateTasks && !_dockingService.IsPaneOpen("Tasks"))
                        {
                            _dockingService.OpenPane("Tasks");
                        }
                        if (vm.ViewStateHistory && !_dockingService.IsPaneOpen("History"))
                        {
                            _dockingService.OpenPane("History");
                        }
                    }
                    
                    // Ensure panes are stretched properly
                    EnsurePanesStretched();
                    
                    // Update layout
                    Docking.UpdateLayout();
                    
                    // Final sync of toggle buttons after everything is set up
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            SyncToggleButtonStates();
                            EnsurePanesStretched();
                        }
                        catch { }
                    }), DispatcherPriority.Loaded);
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Load error: {ex}");
                    // Fallback: restore pane contents
                    try { RestorePaneContents(); } catch { }
                }
            }), DispatcherPriority.Loaded);
        }
        
        private void SyncToggleButtonStates()
        {
            try
            {
                var vm = DataContext as MainWindowViewModel;
                if (vm == null) return;
                
                // Check actual pane states and sync ToggleButtons
                // Use DockingService to check if panes are open (handles both docked and floating)
                var tasksOpen = _dockingService.IsPaneOpen("Tasks");
                var historyOpen = _dockingService.IsPaneOpen("History");
                
                if (vm.ViewStateTasks != tasksOpen)
                {
                    vm.ViewStateTasks = tasksOpen;
                }
                
                if (vm.ViewStateHistory != historyOpen)
                {
                    vm.ViewStateHistory = historyOpen;
                }
            }
            catch { }
        }
        
        private void EnsurePanesStretched()
        {
            try
            {
                // Ensure RadPaneGroups stretch to fill their containers
                var groups = Docking.GetAllChildren().OfType<RadPaneGroup>().ToList();
                foreach (var group in groups)
                {
                    try
                    {
                        // Remove fixed sizes to allow stretching
                        if (!double.IsNaN(group.Width) && group.Width > 0)
                        {
                            group.Width = double.NaN; // Auto - allows stretching
                        }
                        if (!double.IsNaN(group.Height) && group.Height > 0)
                        {
                            group.Height = double.NaN; // Auto - allows stretching
                        }
                        
                        // Ensure HorizontalAlignment and VerticalAlignment are set for stretching
                        var fe = group as FrameworkElement;
                        if (fe != null)
                        {
                            fe.HorizontalAlignment = HorizontalAlignment.Stretch;
                            fe.VerticalAlignment = VerticalAlignment.Stretch;
                        }
                    }
                    catch { }
                }
                
                // Also ensure RadSplitContainers stretch
                var containers = Docking.GetAllChildren().OfType<RadSplitContainer>().ToList();
                foreach (var container in containers)
                {
                    try
                    {
                        var fe = container as FrameworkElement;
                        if (fe != null)
                        {
                            fe.HorizontalAlignment = HorizontalAlignment.Stretch;
                            fe.VerticalAlignment = VerticalAlignment.Stretch;
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        private void MainWindow_Closing(object sender, CancelEventArgs e)
        {
            try
            {
                // Save pane states before closing
                SaveAllPaneStates();
                
                // Save Telerik layout
                SaveLayout();
            }
            catch { }
        }
        
        private void SaveAllPaneStates()
        {
            try
            {
                var tasksPane = FindAnyPaneByKey("Tasks");
                var historyPane = FindAnyPaneByKey("History");
                
                if (tasksPane != null)
                {
                    SavePaneState(tasksPane, "Tasks");
                }
                
                if (historyPane != null)
                {
                    SavePaneState(historyPane, "History");
                }
            }
            catch { }
        }
        
        private void SavePaneState(RadPane pane, string paneKey)
        {
            try
            {
                if (pane == null || string.IsNullOrEmpty(paneKey)) return;
                
                var state = new PaneState
                {
                    IsOpen = !pane.IsHidden,
                    IsDocked = true, // Default to docked, Telerik layout will handle actual state
                    Width = pane.ActualWidth > 0 ? pane.ActualWidth : (pane.Width > 0 ? pane.Width : 300),
                    Height = pane.ActualHeight > 0 ? pane.ActualHeight : (pane.Height > 0 ? pane.Height : 400)
                };
                
                // Try to get position if pane is in a floating window
                try
                {
                    var window = Window.GetWindow(pane);
                    if (window != null && window != this)
                    {
                        state.Top = window.Top;
                        state.Left = window.Left;
                        state.IsDocked = false; // Floating window means undocked
                    }
                }
                catch { }
                
                // Get parent group name
                var parentGroup = pane.Parent as RadPaneGroup;
                if (parentGroup != null)
                {
                    var groupName = parentGroup.Name;
                    if (string.IsNullOrEmpty(groupName))
                    {
                        // Try to find named group
                        var namedGroup = this.FindName(paneKey + "PaneGroup") as RadPaneGroup;
                        if (namedGroup != null && object.ReferenceEquals(parentGroup, namedGroup))
                        {
                            state.DockGroup = paneKey + "PaneGroup";
                        }
                        else
                        {
                            state.DockGroup = paneKey + "PaneGroup";
                        }
                    }
                    else
                    {
                        state.DockGroup = groupName;
                    }
                }
                else
                {
                    // Default to expected group
                    state.DockGroup = paneKey + "PaneGroup";
                }
                
                PaneStateService.SavePaneState(paneKey, state);
            }
            catch { }
        }
        
        private void SaveLayout()
        {
            try
            {
                using (var fs = new System.IO.FileStream(LayoutFile, System.IO.FileMode.Create, System.IO.FileAccess.Write))
                {
                    Docking.SaveLayout(fs);
                }
            }
            catch { }
        }
        
        private void LoadLayout()
        {
            try
            {
                if (System.IO.File.Exists(LayoutFile))
                {
                    using (var fs = new System.IO.FileStream(LayoutFile, System.IO.FileMode.Open, System.IO.FileAccess.Read))
                    {
                        Docking.LoadLayout(fs);
                    }
                    
                    // After loading layout, ensure floating panes are visible
                    RestoreFloatingPanes();
                }
                // Note: First run initialization is handled in MainWindow_Loaded
            }
            catch { }
        }
        
        private void InitializeFirstRunPanes()
        {
            try
            {
                var vm = DataContext as MainWindowViewModel;
                if (vm == null) return;
                
                // Get panes from XAML
                var tasksPane = this.FindName("TasksPane") as RadPane;
                var historyPane = this.FindName("HistoryPane") as RadPane;
                var tasksGroup = this.FindName("TasksPaneGroup") as RadPaneGroup;
                var historyGroup = this.FindName("HistoryPaneGroup") as RadPaneGroup;
                
                // Initialize Tasks pane
                if (tasksPane != null && tasksGroup != null)
                {
                    // Always set content (replace empty Grid with actual view)
                    tasksPane.Content = vm.TasksView;
                    
                    // Ensure pane is in group (for tab-style header, not window-style)
                    // This is critical for consistent header appearance
                    if (tasksPane.Parent != tasksGroup)
                    {
                        try
                        {
                            var currentParent = tasksPane.Parent as RadPaneGroup;
                            currentParent?.Items.Remove(tasksPane);
                            if (!tasksGroup.Items.OfType<object>().Any(x => object.ReferenceEquals(x, tasksPane)))
                            {
                                tasksGroup.Items.Insert(0, tasksPane);
                            }
                        }
                        catch { }
                    }
                    
                    // Set visibility based on saved state (default is open)
                    tasksPane.IsHidden = !vm.TasksPaneState.IsOpen;
                    
                    // Ensure properties
                    tasksPane.CanUserClose = true;
                    tasksPane.CanFloat = true;
                    TrySetSerializationTag(tasksPane, "Tasks");
                }
                
                // Initialize History pane
                if (historyPane != null && historyGroup != null)
                {
                    // Always set content (replace empty Grid with actual view)
                    historyPane.Content = vm.HistoryView;
                    
                    // Ensure pane is in group (for tab-style header, not window-style)
                    // This is critical for consistent header appearance
                    if (historyPane.Parent != historyGroup)
                    {
                        try
                        {
                            var currentParent = historyPane.Parent as RadPaneGroup;
                            currentParent?.Items.Remove(historyPane);
                            if (!historyGroup.Items.OfType<object>().Any(x => object.ReferenceEquals(x, historyPane)))
                            {
                                historyGroup.Items.Insert(0, historyPane);
                            }
                        }
                        catch { }
                    }
                    
                    // Set visibility based on saved state (default is open)
                    historyPane.IsHidden = !vm.HistoryPaneState.IsOpen;
                    
                    // Ensure properties
                    historyPane.CanUserClose = true;
                    historyPane.CanFloat = true;
                    TrySetSerializationTag(historyPane, "History");
                }
            }
            catch { }
        }
        
        private void RestoreFloatingPanes()
        {
            try
            {
                var vm = DataContext as MainWindowViewModel;
                if (vm == null) return;
                
                // Check Tasks pane
                var tasksState = PaneStateService.LoadPaneState("Tasks");
                if (tasksState != null && tasksState.IsOpen && !tasksState.IsDocked)
                {
                    // Pane was floating - ensure it's visible
                    var tasksPane = FindAnyPaneByKey("Tasks");
                    if (tasksPane != null)
                    {
                        tasksPane.IsHidden = false;
                        // Ensure content is set
                        if (!object.ReferenceEquals(tasksPane.Content, vm.TasksView))
                            tasksPane.Content = vm.TasksView;
                    }
                }
                
                // Check History pane
                var historyState = PaneStateService.LoadPaneState("History");
                if (historyState != null && historyState.IsOpen && !historyState.IsDocked)
                {
                    // Pane was floating - ensure it's visible
                    var historyPane = FindAnyPaneByKey("History");
                    if (historyPane != null)
                    {
                        historyPane.IsHidden = false;
                        // Ensure content is set
                        if (!object.ReferenceEquals(historyPane.Content, vm.HistoryView))
                            historyPane.Content = vm.HistoryView;
                    }
                }
            }
            catch { }
        }
        
        private void EnsurePaneProperties()
        {
            try
            {
                var allPanes = Docking.GetAllChildren().OfType<RadPane>().ToList();
                foreach (var pane in allPanes)
                {
                    try
                    {
                        var tag = RadDocking.GetSerializationTag(pane)?.ToString() ?? pane.Header?.ToString();
                        if (string.Equals(tag, "Tasks", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(tag, "History", StringComparison.OrdinalIgnoreCase))
                        {
                            // Ensure consistent properties
                            pane.CanUserClose = true;
                            pane.CanFloat = true;
                            
                            // Ensure header is set
                            if (string.IsNullOrEmpty(pane.Header?.ToString()))
                            {
                                pane.Header = tag;
                            }
                            
                            // Ensure pane is in a group (not standalone) to get tab-style header
                            if (pane.Parent == null || !(pane.Parent is RadPaneGroup))
                            {
                                var targetGroup = this.FindName(tag + "PaneGroup") as RadPaneGroup;
                                if (targetGroup != null)
                                {
                                    try
                                    {
                                        if (!targetGroup.Items.OfType<object>().Any(x => object.ReferenceEquals(x, pane)))
                                        {
                                            targetGroup.Items.Insert(0, pane);
                                        }
                                    }
                                    catch { }
                                }
                            }
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        // Old simple layout methods removed - now using Telerik's SaveLayout/LoadLayout

        // ... all your existing methods ...

        // At the same indentation as other methods in your MainWindow class
        public void RemoveAllPanesForKey(string key)
        {
            try
            {
                var matches = Docking.GetAllChildren().OfType<RadPane>().Where(p =>
                {
                    var t = (RadDocking.GetSerializationTag(p) ?? p.Header)?.ToString() ?? string.Empty;
                    var h = (p.Header ?? string.Empty).ToString() ?? string.Empty;
                    return string.Equals(t, key, StringComparison.OrdinalIgnoreCase) || string.Equals(h, key, StringComparison.OrdinalIgnoreCase);
                }).ToList();

                foreach (var extra in matches)
                {
                    try { if (extra.Parent is RadPaneGroup pg) pg.Items.Remove(extra); } catch { }
                }
            }
            catch { }
        }

        // ... the rest of your methods in the MainWindow class ...

        // Find any pane with matching tag/header (first found) - searches both docked and floating
        private RadPane FindAnyPaneByKey(string paneKey)
        {
            try
            {
                // Search in docking control
                var all = Docking.GetAllChildren().OfType<RadPane>();
                foreach (var p in all)
                {
                    try
                    {
                        var tag = (RadDocking.GetSerializationTag(p) ?? p.Header)?.ToString() ?? string.Empty;
                        var hdr = (p.Header ?? string.Empty).ToString() ?? string.Empty;
                        if (string.Equals(tag, paneKey, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(hdr, paneKey, StringComparison.OrdinalIgnoreCase))
                            return p;
                    }
                    catch { }
                }
                
                // Also search in floating windows
                try
                {
                    foreach (Window w in Application.Current.Windows)
                    {
                        if (w == this) continue; // Skip main window
                        var found = FindPaneInWindow(w, paneKey);
                        if (found != null) return found;
                    }
                }
                catch { }
            }
            catch { }
            return null;
        }
        
        private RadPane FindPaneInWindow(Window window, string paneKey)
        {
            if (window == null || string.IsNullOrEmpty(paneKey)) return null;
            try
            {
                var stack = new Stack<DependencyObject>();
                stack.Push(window);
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

        // RestorePaneContents kept as defensive fallback (attach VM views to any restored panes)
        private void RestorePaneContents()
        {
            var vm = DataContext as MainWindowViewModel;
            if (vm == null) return;

            try
            {
                var all = Docking.GetAllChildren().OfType<RadPane>().ToList();
                foreach (var pane in all)
                {
                    try
                    {
                        var headerText = (pane.Header ?? string.Empty).ToString();
                        var serTag = (RadDocking.GetSerializationTag(pane) ?? string.Empty).ToString();

                        if (string.Equals(headerText, "Tasks", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(serTag, "Tasks", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!object.ReferenceEquals(pane.Content, vm.TasksView))
                                pane.Content = vm.TasksView;
                            TrySetSerializationTag(pane, "Tasks");
                        }
                        else if (string.Equals(headerText, "History", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(serTag, "History", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!object.ReferenceEquals(pane.Content, vm.HistoryView))
                                pane.Content = vm.HistoryView;
                            TrySetSerializationTag(pane, "History");
                        }
                    }
                    catch { }
                }
            }
            catch { }
        }

        // Add this method inside the MainWindow class (near other helper methods)
        private RadPane FindCanonicalPaneByTagOrHeader(string paneKey)
        {
            if (string.IsNullOrWhiteSpace(paneKey)) return null;

            try
            {
                var panes = Docking.GetAllChildren().OfType<RadPane>().Where(p =>
                {
                    try
                    {
                        var tag = (RadDocking.GetSerializationTag(p) ?? p.Header)?.ToString() ?? string.Empty;
                        var hdr = (p.Header ?? string.Empty).ToString() ?? string.Empty;
                        return string.Equals(tag, paneKey, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(hdr, paneKey, StringComparison.OrdinalIgnoreCase);
                    }
                    catch { return false; }
                }).ToList();

                if (!panes.Any()) return null;

                // 1) prefer XAML-named pane inside named group
                try
                {
                    var namedPane = this.FindName(paneKey + "Pane") as RadPane;
                    var namedGroup = this.FindName(paneKey + "PaneGroup") as RadPaneGroup;
                    if (namedPane != null && namedGroup != null)
                    {
                        if (panes.Any(p => object.ReferenceEquals(p, namedPane) && p.Parent is RadPaneGroup parent && object.ReferenceEquals(parent, namedGroup)))
                            return panes.First(p => object.ReferenceEquals(p, namedPane));
                    }
                }
                catch { }

                // 2) prefer first non-hidden pane
                var nonHidden = panes.FirstOrDefault(p =>
                {
                    try { return !p.IsHidden; } catch { return true; }
                });
                if (nonHidden != null) return nonHidden;

                // 3) fallback: first
                return panes.First();
            }
            catch { }
            return null;
        }

        // Deduplicate panes with same tag/header, keeping one canonical instance
        private void DeduplicateLayout()
        {
            try
            {
                var panes = Docking.GetAllChildren().OfType<RadPane>().ToList();
                if (!panes.Any()) return;
                var keys = new[] { "Tasks", "History" };

                foreach (var key in keys)
                {
                    var matches = panes.Where(p =>
                    {
                        var tag = (RadDocking.GetSerializationTag(p) ?? p.Header)?.ToString() ?? string.Empty;
                        var hdr = (p.Header ?? string.Empty).ToString() ?? string.Empty;
                        return string.Equals(tag, key, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(hdr, key, StringComparison.OrdinalIgnoreCase);
                    }).ToList();

                    if (matches.Count <= 1) continue;

                    RadPane keeper = null;

                    try
                    {
                        var namedPane = this.FindName(key + "Pane") as RadPane;
                        var namedGroup = this.FindName(key + "PaneGroup") as RadPaneGroup;
                        if (namedPane != null && namedGroup != null)
                        {
                            if (matches.Any(p => object.ReferenceEquals(p, namedPane) && p.Parent is RadPaneGroup parent && object.ReferenceEquals(parent, namedGroup)))
                                keeper = matches.First(p => object.ReferenceEquals(p, namedPane));
                        }
                    }
                    catch { }

                    if (keeper == null)
                        keeper = matches.FirstOrDefault(p => { try { return !p.IsHidden; } catch { return true; } });

                    if (keeper == null)
                        keeper = matches.First();

                    foreach (var extra in matches.Where(p => !object.ReferenceEquals(p, keeper)).ToList())
                    {
                        try { if (extra.Parent is RadPaneGroup parent) parent.Items.Remove(extra); } catch { }
                    }

                    panes = Docking.GetAllChildren().OfType<RadPane>().ToList();
                }
            }
            catch { }
        }

        private static void TrySetSerializationTag(RadPane pane, string tag)
        {
            try { RadDocking.SetSerializationTag(pane, tag); } catch { }
        }

        private void MovePaneToGroupIfNotAlready(RadPane pane, RadPaneGroup targetGroup, string tag)
        {
            try
            {
                if (pane == null || targetGroup == null) return;
                var currentParent = pane.Parent as RadPaneGroup;
                if (object.ReferenceEquals(currentParent, targetGroup)) return;
                try { currentParent?.Items.Remove(pane); } catch { }
                try { targetGroup.Items.Insert(0, pane); } catch { try { targetGroup.Items.Add(pane); } catch { } }
                TrySetSerializationTag(pane, tag);
            }
            catch { }
        }


    }
}