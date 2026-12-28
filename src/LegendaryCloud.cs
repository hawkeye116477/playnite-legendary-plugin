using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using CliWrap;
using CliWrap.EventStream;
using CommonPlugin;
using CommonPlugin.Enums;
using LegendaryLibraryNS.Models;
using LegendaryLibraryNS.Services;
using Linguini.Shared.Types.Bundle;
using Playnite.SDK;
using Playnite.SDK.Data;
using Playnite.SDK.Models;

namespace LegendaryLibraryNS
{
    public class LegendaryCloud
    {
        private IPlayniteAPI playniteApi = API.Instance;
        public static readonly RetryHandler retryHandler = new(new HttpClientHandler());
        public static readonly HttpClient httpClient = new(retryHandler);
        private ILogger logger = LogManager.GetLogger();


        internal static string CalculateGameSavesPath(
            string gameName, string gameID, string gameInstallDir, bool skipRefreshingMetadata = true)
        {
            var cloudSaveFolder = "";
            var playniteAPI = API.Instance;
            var metadataProgressOptions =
                new GlobalProgressOptions(LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteProgressMetadata), false);

            var manifest = new LegendaryGameInfo.Rootobject();
            var gameData = new LegendaryGameInfo.Game
            {
                Title = gameName,
                App_name = gameID
            };
            playniteAPI.Dialogs.ActivateGlobalProgress(
                async a => { manifest = await LegendaryLauncher.GetGameInfo(gameData, skipRefreshingMetadata); },
                metadataProgressOptions);

            if (manifest.Game != null)
            {
                cloudSaveFolder = manifest.Game.Cloud_save_folder;
            }

            if (!cloudSaveFolder.IsNullOrEmpty())
            {
                var clientApi = new EpicAccountClient(playniteAPI);
                var userData = clientApi.LoadTokens();
                if (!userData.account_id.IsNullOrEmpty())
                {
                    var pathVariables = new Dictionary<string, string>
                    {
                        { "{installdir}", gameInstallDir },
                        { "{epicid}", userData.account_id },
                        { "{appdata}", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) },
                        { "{userdir}", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) },
                        { "{userprofile}", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) },
                        {
                            "{usersavedgames}",
                            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games")
                        }
                    };
                    foreach (var pathVar in pathVariables)
                    {
                        if (cloudSaveFolder.Contains(pathVar.Key, StringComparison.OrdinalIgnoreCase))
                        {
                            cloudSaveFolder = cloudSaveFolder.Replace(pathVar.Key, pathVar.Value, StringComparison.OrdinalIgnoreCase);
                        }
                    }

                    cloudSaveFolder = Path.GetFullPath(cloudSaveFolder);
                }
            }

            return cloudSaveFolder;
        }


        internal static void SyncGameSaves(
            Game game, CloudSyncAction cloudSyncAction, bool force = false, bool manualSync = false,
            bool skipRefreshingMetadata = true, string cloudSaveFolder = "")
        {
            var cloudSyncEnabled = LegendaryLibrary.GetSettings().SyncGameSaves;
            var gameSettings = LegendaryGameSettingsView.LoadGameSettings(game.GameId);
            var errorDisplayed = false;
            var loginErrorDisplayed = false;
            if (gameSettings?.AutoSyncSaves != null)
            {
                cloudSyncEnabled = (bool)gameSettings.AutoSyncSaves;
            }

            if (manualSync)
            {
                cloudSyncEnabled = true;
            }

            if (cloudSyncEnabled)
            {
                if (cloudSaveFolder == "")
                {
                    if (!gameSettings.CloudSaveFolder.IsNullOrEmpty())
                    {
                        cloudSaveFolder = gameSettings.CloudSaveFolder;
                    }
                    else
                    {
                        var installedList = LegendaryLauncher.GetInstalledAppList();
                        if (installedList.ContainsKey(game.GameId))
                        {
                            var installedGame = installedList[game.GameId];
                            if (!installedGame.Save_path.IsNullOrEmpty())
                            {
                                cloudSaveFolder = installedGame.Save_path;
                            }
                        }
                    }

                    if (cloudSaveFolder == "" || !Directory.Exists(cloudSaveFolder))
                    {
                        cloudSaveFolder = CalculateGameSavesPath(game.Name, game.GameId, game.InstallDirectory, skipRefreshingMetadata);
                    }
                }

                if (cloudSaveFolder != null)
                {
                    if (Directory.Exists(cloudSaveFolder))
                    {
                        var playniteAPI = API.Instance;
                        var logger = LogManager.GetLogger();
                        var globalProgressOptions = new GlobalProgressOptions(
                            LocalizationManager.Instance.GetString(LOC.CommonSyncing,
                                new Dictionary<string, IFluentType> { ["gameTitle"] = (FluentString)game.Name }), false);
                        playniteAPI.Dialogs.ActivateGlobalProgress(async a =>
                        {
                            a.ProgressMaxValue = 100;
                            a.CurrentProgressValue = 0;
                            var cloudArgs = new List<string>();
                            cloudArgs.AddRange(new[] { "-y", "sync-saves", game.GameId });
                            var skippedActivity = "--skip-upload";
                            if (cloudSyncAction == CloudSyncAction.Upload)
                            {
                                skippedActivity = "--skip-download";
                            }

                            cloudArgs.Add(skippedActivity);
                            if (cloudSyncAction == CloudSyncAction.Download && force)
                            {
                                cloudArgs.Add("--force-download");
                            }
                            else if (cloudSyncAction == CloudSyncAction.Upload && force)
                            {
                                cloudArgs.Add("--force-upload");
                            }

                            cloudArgs.AddRange(new[] { "--save-path", cloudSaveFolder });
                            var cmd = Cli.Wrap(LegendaryLauncher.ClientExecPath)
                                         .WithEnvironmentVariables(LegendaryLauncher.GetDefaultEnvironmentVariables())
                                         .WithArguments(cloudArgs)
                                         .AddCommandToLog();
                            await foreach (var cmdEvent in cmd.ListenAsync())
                            {
                                switch (cmdEvent)
                                {
                                    case StartedCommandEvent started:
                                        a.CurrentProgressValue = 1;
                                        break;
                                    case StandardErrorCommandEvent stdErr:
                                        var errorMessage = stdErr.Text;
                                        if (errorMessage.Contains("ERROR") || errorMessage.Contains("CRITICAL") ||
                                            errorMessage.Contains("Error"))
                                        {
                                            if (errorMessage.Contains("Failed to establish a new connection")
                                                || errorMessage.Contains("Log in failed")
                                                || errorMessage.Contains("Login failed")
                                                || errorMessage.Contains("No saved credentials"))
                                            {
                                                loginErrorDisplayed = true;
                                            }

                                            logger.Error($"[Legendary] {errorMessage}");
                                            errorDisplayed = true;
                                        }
                                        else if (errorMessage.Contains("WARNING"))
                                        {
                                            logger.Warn($"[Legendary] {errorMessage}");
                                        }
                                        else
                                        {
                                            logger.Debug("[Legendary] " + stdErr);
                                        }

                                        break;
                                    case ExitedCommandEvent exited:
                                        a.CurrentProgressValue = 100;
                                        if (exited.ExitCode != 0 || errorDisplayed)
                                        {
                                            if (loginErrorDisplayed)
                                            {
                                                playniteAPI.Dialogs.ShowErrorMessage(
                                                    $"{LocalizationManager.Instance.GetString(LOC.CommonSyncError, new Dictionary<string, IFluentType> { ["gameTitle"] = (FluentString)game.Name })} {LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteLoginRequired)}.");
                                            }
                                            else
                                            {
                                                playniteAPI.Dialogs.ShowErrorMessage(
                                                    $"{LocalizationManager.Instance.GetString(LOC.CommonSyncError, new Dictionary<string, IFluentType> { ["gameTitle"] = (FluentString)game.Name })} {LocalizationManager.Instance.GetString(LOC.CommonCheckLog)}");
                                            }
                                        }

                                        break;
                                }
                            }
                        }, globalProgressOptions);
                    }
                }
            }
        }

        public bool UploadPlaytime(DateTime startTime, DateTime endTime, string gameId, string gameTitle)
        {
            var globalProgressOptions =
                new GlobalProgressOptions(
                    LocalizationManager.Instance.GetString(LOC.CommonUploadingPlaytime,
                        new Dictionary<string, IFluentType> { ["gameTitle"] = (FluentString)gameTitle }), false);
            bool canUploadPlaytime = false;
            playniteApi.Dialogs.ActivateGlobalProgress(async a =>
            {
                a.IsIndeterminate = true;
                var accountClient = new EpicAccountClient(playniteApi);
                var userLoggedIn = await accountClient.GetIsUserLoggedIn();
                if (userLoggedIn)
                {
                    var userData = accountClient.LoadTokens();
                    if (userData != null)
                    {
                        var uri =
                            $"https://library-service.live.use1a.on.epicgames.com/library/api/public/playtime/account/{userData.account_id}";
                        var playtimePayload = new PlaytimePayload
                        {
                            artifactId = gameId,
                            machineId = Helpers.GetMachineGuid(),
                        };
                        var now = DateTime.UtcNow;
                        playtimePayload.endTime = endTime;
                        playtimePayload.startTime = startTime;
                        var playtimeJson = Serialization.ToJson(playtimePayload);
                        var content = new StringContent(playtimeJson, Encoding.UTF8, "application/json");
                        var request = new HttpRequestMessage(HttpMethod.Put, uri)
                        {
                            Content = content
                        };
                        request.Headers.Add("User-Agent", EpicAccountClient.userAgent);
                        request.Headers.Add("Authorization", userData.token_type + " " + userData.access_token);
                        try
                        {
                            using var response = await httpClient.SendAsync(request);
                            response.EnsureSuccessStatusCode();
                            canUploadPlaytime = true;
                        }
                        catch (Exception ex)
                        {
                            playniteApi.Dialogs.ShowErrorMessage(LocalizationManager.Instance.GetString(LOC.CommonUploadPlaytimeError,
                                new Dictionary<string, IFluentType> { ["gameTitle"] = (FluentString)gameTitle }));
                            logger.Error(ex, "An error occured during uploading playtime to the cloud.");
                        }
                    }
                }
                else
                {
                    logger.Error("Can't upload playtime, because user is not authenticated.");
                    playniteApi.Dialogs.ShowErrorMessage(LocalizationManager.Instance.GetString(LOC.ThirdPartyEpicNotLoggedInError));
                }
                if (!canUploadPlaytime)
                {
                    var pendingPlaytimeData = LegendaryPendingPlaytime.LoadPendingPlaytime();
                    pendingPlaytimeData.Sessions ??= new();
                    if (!pendingPlaytimeData.Sessions.ContainsKey(gameId))
                    {
                        pendingPlaytimeData.Sessions.Add(gameId, new List<PendingSession>());
                    }
                    var currentGameSessions = pendingPlaytimeData.Sessions[gameId];
                    var session = new PendingSession
                    {
                        EndTime = endTime,
                        StartTime = startTime
                    };
                    currentGameSessions.AddMissing(session);
                    pendingPlaytimeData.Games ??= new();
                    if (!pendingPlaytimeData.Games.ContainsKey(gameId))
                    {
                        pendingPlaytimeData.Games.Add(gameId, gameTitle);
                    }
                    LegendaryPendingPlaytime.SavePendingPlaytime(pendingPlaytimeData);
                }
            }, globalProgressOptions);
            return canUploadPlaytime;
        }
    }
}