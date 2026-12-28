using Playnite.Common;
using Playnite.SDK.Data;
using System;
using System.IO;
using System.Text;

namespace CommonPlugin
{
    public static class PendingPlaytime
    {
        public static T LoadPendingPlaytime<T>(string pluginUserDataPath) where T : class, new()
        {
            var pendingPlaytimeData = new T();
            var dataFile = Path.Combine(pluginUserDataPath, $"pendingPlaytime.json");
            if (File.Exists(dataFile))
            {
                var content = FileSystem.ReadFileAsStringSafe(dataFile);
                if (!content.IsNullOrWhiteSpace())
                {
                    var jsonContent = Convert.FromBase64String(content);
                    if (Serialization.TryFromJson(Encoding.UTF8.GetString(jsonContent), out T savedPendingPlaytime))
                    {
                        if (savedPendingPlaytime != null)
                        {
                            pendingPlaytimeData = savedPendingPlaytime;
                        }
                    }
                }
            }
            return pendingPlaytimeData;
        }

        public static void SavePendingPlaytime(object pendingPlaytimeData, string pluginUserDataPath)
        {
            var bytes = Encoding.UTF8.GetBytes(Serialization.ToJson(pendingPlaytimeData));
            var data = Convert.ToBase64String(bytes);
            var path = pluginUserDataPath;
            Directory.CreateDirectory(path);
            FileSystem.WriteStringToFileSafe(Path.Combine(path, "pendingPlaytime.json"), data);
        }
    }
}
