using LegendaryLibraryNS.Services;
using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Data;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
                if (Serialization.TryFromJson(FileSystem.ReadFileAsStringSafe(dataFile), out PendingPlaytimeData savedPendingPlaytime))
                {
                    if (savedPendingPlaytime != null)
                    {
                        pendingPlaytimeData = savedPendingPlaytime;
                    }
                }
            }
            return pendingPlaytimeData;
        }

        public static void SavePendingPlaytime(PendingPlaytimeData pendingPlaytimeData)
        {
            var commonHelpers = LegendaryLibrary.Instance.commonHelpers;
            commonHelpers.SaveJsonSettingsToFile(pendingPlaytimeData, Path.Combine(LegendaryLibrary.Instance.GetPluginUserDataPath()), "pendingPlaytime");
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
