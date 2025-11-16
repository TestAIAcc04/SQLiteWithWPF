using System.IO;
using System.Xml.Serialization;
using Desktop.ImportTool.Models;

namespace Desktop.ImportTool.Services
{
    public static class PaneStateService
    {
        public static string GetFileName(string paneType) => $"{paneType}PaneState.xml";

        public static PaneState LoadPaneState(string paneType)
        {
            string file = GetFileName(paneType);
            if (File.Exists(file))
            {
                var serializer = new XmlSerializer(typeof(PaneState));
                using (var stream = File.OpenRead(file))
                {
                    return (PaneState)serializer.Deserialize(stream);
                }
            }
            // Defaults if nothing saved - panes open by default
            return new PaneState { IsOpen = true, IsDocked = true, Width = 300, Height = 400, Top = 100, Left = 100, DockGroup = $"{paneType}PaneGroup" };
        }

        public static void SavePaneState(string paneType, PaneState state)
        {
            string file = GetFileName(paneType);
            var serializer = new XmlSerializer(typeof(PaneState));
            using (var stream = File.Create(file))
            {
                serializer.Serialize(stream, state);
            }
        }
    }
}