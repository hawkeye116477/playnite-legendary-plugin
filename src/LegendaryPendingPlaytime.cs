using CommonPlugin;
using System;
using System.Collections.Generic;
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
            return PendingPlaytime.LoadPendingPlaytime<PendingPlaytimeData>(LegendaryLibrary.Instance.GetPluginUserDataPath());
        }

        public static void SavePendingPlaytime(PendingPlaytimeData pendingPlaytimeData)
        {
            PendingPlaytime.SavePendingPlaytime(pendingPlaytimeData, LegendaryLibrary.Instance.GetPluginUserDataPath());
        }

        public static async Task UploadPendingPlaytime()
        {
            var cloudApi = new LegendaryCloud();
            if (!LegendaryLibrary.Instance.uploadPendingPlaytimeActive)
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
                                var uploaded = cloudApi.UploadPlaytime(gameSession.StartTime, gameSession.EndTime, gameSessions.Key, pendingPlaytimeData.Games[gameSessions.Key]);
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
