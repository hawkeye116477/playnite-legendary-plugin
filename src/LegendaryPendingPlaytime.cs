using LegendaryLibraryNS.Services;
using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;


namespace LegendaryLibraryNS
{
    public class PendingPlaytimeData
    {
        public Dictionary<string, string> Games { get; set; }
        public Dictionary<string, List<PendingSession>> Sessions { get; set; }
    }

    public class PendingSession
    {
        public DateTime StartTime { get; set; }
        public DateTime EndTime { get; set; }
    }

    public static class LegendaryPendingPlaytime
    {
        public static PendingPlaytimeData LoadPendingPlaytime()
        {
            var pendingPlaytimeData = new PendingPlaytimeData();
            var dataFile = Path.Combine(LegendaryLibrary.Instance.GetPluginUserDataPath(), $"pendingPlaytime.json");
            if (File.Exists(dataFile))
            {
                var content = FileSystem.ReadFileAsStringSafe(dataFile);
                if (!content.IsNullOrWhiteSpace())
                {
                    var jsonContent = Convert.FromBase64String(content);
                    if (Serialization.TryFromJson(Encoding.UTF8.GetString(jsonContent), out PendingPlaytimeData savedPendingPlaytime))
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

        public static void SavePendingPlaytime(PendingPlaytimeData pendingPlaytimeData)
        {
            var bytes = Encoding.UTF8.GetBytes(Serialization.ToJson(pendingPlaytimeData));
            var data = Convert.ToBase64String(bytes);
            var path = LegendaryLibrary.Instance.GetPluginUserDataPath();
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "pendingPlaytime.json"), data);
        }

        public static async Task UploadPendingPlaytime()
        {
            var clientApi = new EpicAccountClient(API.Instance);
            if (!LegendaryLibrary.Instance.uploadPendingPlaytimeActive && await clientApi.GetIsUserLoggedIn())
            {
                LegendaryLibrary.Instance.uploadPendingPlaytimeActive = true;
                bool changesDone = false;
                var pendingPlaytimeData = LoadPendingPlaytime();
                if (pendingPlaytimeData.Sessions?.Count > 0)
                {
                    foreach (var gameSessions in pendingPlaytimeData.Sessions.ToDictionary(e => e.Key, e => e.Value))
                    {
                        if (gameSessions.Value != null)
                        {
                            foreach (var gameSession in gameSessions.Value)
                            {
                                var uploaded = clientApi.UploadPlaytime(gameSession.StartTime, gameSession.EndTime, gameSessions.Key, pendingPlaytimeData.Games[gameSessions.Key]);
                                if (uploaded)
                                {
                                    pendingPlaytimeData.Sessions[gameSessions.Key].Remove(gameSession);
                                    changesDone = true;
                                }
                            }
                            if (gameSessions.Value == null || gameSessions.Value.Count == 0)
                            {
                                pendingPlaytimeData.Sessions.Remove(gameSessions.Key);
                                pendingPlaytimeData.Games.Remove(gameSessions.Key);
                                changesDone = true;
                            }
                        }
                    }
                    if (changesDone)
                    {
                        SavePendingPlaytime(pendingPlaytimeData);
                    }
                }
            }

        }
    }
}
