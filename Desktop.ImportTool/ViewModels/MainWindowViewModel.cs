using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Desktop.ImportTool.Infrastructure;
using Desktop.ImportTool.Models;
using Desktop.ImportTool.Services;
using Desktop.ImportTool.Views;

namespace Desktop.ImportTool.ViewModels
{
    public partial class MainWindowViewModel : INotifyPropertyChanged
    {
        private readonly string dbFilePath = "C:\\ProgramData\\Cinegy\\Cinegy Convert\\CinegyImportTool.db";
        private readonly DBManager manager;
        private int _addTaskCounter = 1;

        public TasksViewModel TasksVM { get; }
        public HistoryViewModel HistoryVM { get; }
        public object TasksView { get; }
        public object HistoryView { get; }
        public ICommand FinishTaskCommand { get; }
        public ICommand FailTaskCommand { get; }
        public ICommand AddTaskCommand { get; }

        private bool _isTasksSelected = true;
        public bool IsTasksSelected
        {
            get => _isTasksSelected;
            set { _isTasksSelected = value; OnPropertyChanged(nameof(IsTasksSelected)); }
        }

        private bool _isHistorySelected = false;
        public bool IsHistorySelected
        {
            get => _isHistorySelected;
            set { _isHistorySelected = value; OnPropertyChanged(nameof(IsHistorySelected)); }
        }

        private readonly IDockingService _dockingService;
        public PaneState TasksPaneState { get; set; }
        public PaneState HistoryPaneState { get; set; }

        private bool _viewStateTasks;
        public bool ViewStateTasks
        {
            get => _viewStateTasks;
            set
            {
                if (_viewStateTasks != value)
                {
                    _viewStateTasks = value;
                    OnPropertyChanged(nameof(ViewStateTasks));
                    
                    // Use DockingService to show/hide pane
                    if (value)
                    {
                        _dockingService?.OpenPane("Tasks");
                    }
                    else
                    {
                        _dockingService?.ClosePane("Tasks");
                    }
                }
            }
        }

        private bool _viewStateHistory;
        public bool ViewStateHistory
        {
            get => _viewStateHistory;
            set
            {
                if (_viewStateHistory != value)
                {
                    _viewStateHistory = value;
                    OnPropertyChanged(nameof(ViewStateHistory));
                    
                    // Use DockingService to show/hide pane
                    if (value)
                    {
                        _dockingService?.OpenPane("History");
                    }
                    else
                    {
                        _dockingService?.ClosePane("History");
                    }
                }
            }
        }

        public MainWindowViewModel(IDockingService dockingService)
        {
            _dockingService = dockingService;

            manager = new DBManager(dbFilePath);
            TasksVM = new TasksViewModel();
            HistoryVM = new HistoryViewModel();

            // VM creates view instances and sets their DataContext
            TasksView = new TasksView { DataContext = TasksVM };
            HistoryView = new HistoryView { DataContext = HistoryVM };

            FinishTaskCommand = new RelayCommand(_ => FinishTask());
            FailTaskCommand = new RelayCommand(_ => FailTask());
            AddTaskCommand = new RelayCommand(_ => AddTask());

            TasksPaneState = PaneStateService.LoadPaneState("Tasks");
            HistoryPaneState = PaneStateService.LoadPaneState("History");

            // Subscribe to PaneStateChanged to sync ToggleButton state when panes open/close.
            if (_dockingService != null)
            {
                _dockingService.PaneStateChanged += (s, e) =>
                {
                    // Sync ToggleButton state with actual pane state
                    if (string.Equals(e.PaneKey, "Tasks", StringComparison.OrdinalIgnoreCase))
                    {
                        if (_viewStateTasks != e.IsOpen)
                        {
                            _viewStateTasks = e.IsOpen;
                            OnPropertyChanged(nameof(ViewStateTasks));
                            TasksPaneState.IsOpen = e.IsOpen;
                            PaneStateService.SavePaneState("Tasks", TasksPaneState);
                        }
                    }
                    else if (string.Equals(e.PaneKey, "History", StringComparison.OrdinalIgnoreCase))
                    {
                        if (_viewStateHistory != e.IsOpen)
                        {
                            _viewStateHistory = e.IsOpen;
                            OnPropertyChanged(nameof(ViewStateHistory));
                            HistoryPaneState.IsOpen = e.IsOpen;
                            PaneStateService.SavePaneState("History", HistoryPaneState);
                        }
                    }
                };
            }
            
            // Initialize ToggleButton states from loaded pane states
            _viewStateTasks = TasksPaneState.IsOpen;
            _viewStateHistory = HistoryPaneState.IsOpen;
        }
        private void FinishTask()
        {

            try
            {
                var currentUser = Environment.UserName;
                var tasks = manager.GetTasks()
                                   .Where(t => t.CreatedBy == currentUser && t.Status != TaskStatus.Paused)
                                   .OrderBy(t => t.TaskOrder)
                                   .ToList();

                var taskToFinish = tasks.FirstOrDefault();
                if (taskToFinish == null) return;

                taskToFinish.Status = TaskStatus.Finished;
                taskToFinish.FinishingTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                manager.AddHistoryRow(taskToFinish);
                manager.DeleteTask(taskToFinish.Id);

                TasksVM.LoadTasks();
                HistoryVM.LoadHistory();
            }
            catch (Exception)
            {
                //TODO after logger will be added
            }
        }

        private void FailTask()
        {
            try
            {
                var currentUser = Environment.UserName;
                var tasks = manager.GetTasks()
                                   .Where(t => t.CreatedBy == currentUser && t.Status != TaskStatus.Paused)
                                   .OrderBy(t => t.TaskOrder)
                                   .ToList();

                var taskToFail = tasks.FirstOrDefault();
                if (taskToFail == null) return;

                taskToFail.Status = TaskStatus.Failed;
                taskToFail.FinishingTime = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                manager.AddHistoryRow(taskToFail);
                manager.DeleteTask(taskToFail.Id);

                TasksVM.LoadTasks();
                HistoryVM.LoadHistory();
            }
            catch (Exception)
            {
                //TODO after logger will be added
            }
        }
        private void AddTask()
        {
            try
            {
                var currentUser = Environment.UserName;
                manager.AddTask("Source" + _addTaskCounter, "Target" + _addTaskCounter, "Metadata" + _addTaskCounter, "Settings" + _addTaskCounter);
                _addTaskCounter++;
                TasksVM.LoadTasks();
            }
            catch (Exception)
            {
                //TODO after logger will be added
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}