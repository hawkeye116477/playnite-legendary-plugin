using CsvSwan;

namespace LegendaryLibraryNS.Models
{
    public class LegendaryCheckUpdatesInfo
    {
        public string AppName { get; set; }
        public string AppTitle { get; set; }
        public string InstalledVersion { get; set; }
        public string AvailableVersion { get; set; }
        public bool UpdateAvailable { get; set; }
        public string InstallSize { get; set; }
        public string InstallPath { get; set; }
        public string Platform { get; set; }
    }
}
