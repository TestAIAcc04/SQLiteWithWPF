using System;

namespace Desktop.ImportTool.Models
{
    [Serializable]
    public class PaneState
    {
        public bool IsOpen { get; set; }
        public bool IsDocked { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
        public double Top { get; set; }
        public double Left { get; set; }
        public string DockGroup { get; set; } // e.g. "TasksPaneGroup" or "HistoryPaneGroup"
    }
}