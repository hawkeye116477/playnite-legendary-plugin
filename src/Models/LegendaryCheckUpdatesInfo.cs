using CsvSwan;

namespace LegendaryLibraryNS.Models
{
    public class LegendaryCheckUpdatesInfo
    {
        [CsvColumnOrder(0)]
        public string App_name { get; set; }

        [CsvColumnOrder(1)]
        public string App_title { get; set; }

        [CsvColumnOrder(2)]
        public string Installed_version { get; set; }

        [CsvColumnOrder(3)]
        public string Available_version { get; set; }

        [CsvColumnOrder(4)]
        public bool Update_available { get; set; }

        [CsvColumnOrder(5)]
        public string Install_size { get; set; }

        [CsvColumnOrder(6)]
        public string Install_path { get; set; }

        [CsvColumnOrder(7)]
        public string Platform { get; set; }
    }
}
