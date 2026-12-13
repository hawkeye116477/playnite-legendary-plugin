using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CliWrap;
using CliWrap.Buffered;
using CliWrap.EventStream;
using CommonPlugin;
using CommonPlugin.Enums;
using CsvSwan;
using LegendaryLibraryNS.Models;
using LegendaryLibraryNS.Services;
using Linguini.Shared.Types.Bundle;
using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Data;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace LegendaryLibraryNS
{
    public class LegendaryInstallController : InstallController
    {
        public LegendaryInstallController(Game game) : base(game)
        {
            Name = "Install using Legendary client";
        }

        public override void Install(InstallActionArgs args)
        {
            var installProperties = new DownloadProperties { downloadAction = DownloadAction.Install };
            var installData = new List<DownloadManagerData.Download>
            {
                new DownloadManagerData.Download { gameID = Game.GameId, name = Game.Name, downloadProperties = installProperties }
            };
            LaunchInstaller(installData);
            InvokeOnInstallationCancelled(new GameInstallationCancelledEventArgs());
        }

        public static void LaunchInstaller(List<DownloadManagerData.Download> installData)
        {
            var playniteAPI = API.Instance;
            var window = playniteAPI.Dialogs.CreateWindow(new WindowCreationOptions
            {
                ShowMaximizeButton = false
            });
            window.DataContext = installData;
            window.Content = new LegendaryGameInstaller();
            window.Owner = playniteAPI.Dialogs.GetCurrentAppWindow();
            window.SizeToContent = SizeToContent.WidthAndHeight;
            window.MinWidth = 600;
            window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            var title = LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteInstallGame);
            if (installData.Count == 1)
            {
                title = installData[0].name;
            }

            window.Title = title;
            window.ShowDialog();
        }
    }

    public class LegendaryUninstallController : UninstallController
    {
        private static readonly ILogger logger = LogManager.GetLogger();

        public LegendaryUninstallController(Game game) : base(game)
        {
            Name = "Uninstall";
        }

        public override void Uninstall(UninstallActionArgs args)
        {
            Dispose();
            var games = new List<Game>
            {
                Game
            };
            LaunchUninstaller(games);
            Game.IsUninstalling = false;
        }

        public static void LaunchUninstaller(List<Game> games)
        {
            if (!LegendaryLauncher.IsInstalled)
            {
                LegendaryLauncher.ShowNotInstalledError();
                return;
            }

            var playniteAPI = API.Instance;
            var gamesCombined = string.Join(", ", games.Select(item => item.Name));

            var result = MessageCheckBoxDialog.ShowMessage(LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteUninstallGame),
                LocalizationManager.Instance.GetString(LOC.CommonUninstallGameConfirm,
                    new Dictionary<string, IFluentType> { ["gameTitle"] = (FluentString)gamesCombined }),
                LocalizationManager.Instance.GetString(LOC.CommonRemoveGameLaunchSettings), MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (result.Result)
            {
                var canContinue = LegendaryLibrary.Instance.StopDownloadManager(true);
                if (!canContinue)
                {
                    return;
                }

                var uninstalledGames = new List<Game>();
                var notUninstalledGames = new List<Game>();
                var globalProgressOptions =
                    new GlobalProgressOptions($"{LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteUninstalling)}... ", false);
                playniteAPI.Dialogs.ActivateGlobalProgress(async a =>
                {
                    a.IsIndeterminate = false;
                    a.ProgressMaxValue = games.Count;
                    using (playniteAPI.Database.BufferedUpdate())
                    {
                        var counter = 0;
                        foreach (var game in games)
                        {
                            a.Text = $"{LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteUninstalling)} {game.Name}... ";
                            await LegendaryDownloadLogic.WaitUntilLegendaryCloses();
                            var cmd = await Cli.Wrap(LegendaryLauncher.ClientExecPath)
                                               .WithArguments(new[] { "-y", "uninstall", game.GameId })
                                               .WithEnvironmentVariables(LegendaryLauncher.GetDefaultEnvironmentVariables())
                                               .AddCommandToLog()
                                               .WithValidation(CommandResultValidation.None)
                                               .ExecuteBufferedAsync();
                            if (cmd.StandardError.Contains("has been uninstalled"))
                            {
                                if (result.CheckboxChecked)
                                {
                                    var gameSettingsFile = Path.Combine(Path.Combine(LegendaryLibrary.Instance.GetPluginUserDataPath(),
                                        "GamesSettings", $"{game.GameId}.json"));
                                    if (File.Exists(gameSettingsFile))
                                    {
                                        File.Delete(gameSettingsFile);
                                    }
                                }

                                try
                                {
                                    if (Directory.Exists(game.InstallDirectory))
                                    {
                                        Directory.Delete(game.InstallDirectory, true);
                                    }
                                }
                                catch (Exception ex)
                                {
                                    logger.Debug(ex.Message);
                                }

                                game.IsInstalled = false;
                                game.InstallDirectory = "";
                                game.Version = "";
                                playniteAPI.Database.Games.Update(game);
                                uninstalledGames.Add(game);
                            }
                            else
                            {
                                notUninstalledGames.Add(game);
                                logger.Debug("[Legendary] " + cmd.StandardError);
                                logger.Error("[Legendary] exit code: " + cmd.ExitCode);
                            }

                            counter += 1;
                            a.CurrentProgressValue = counter;
                        }
                    }
                }, globalProgressOptions);
                if (uninstalledGames.Count > 0)
                {
                    var uninstalledGamesList = uninstalledGames[0].Name;
                    if (uninstalledGames.Count > 1)
                    {
                        uninstalledGamesList = string.Join(", ", uninstalledGames.Select(item => item.Name));
                    }

                    playniteAPI.Dialogs.ShowMessage(LocalizationManager.Instance.GetString(LOC.CommonUninstallSuccess,
                        new Dictionary<string, IFluentType>
                            { ["appName"] = (FluentString)uninstalledGamesList, ["count"] = (FluentNumber)uninstalledGames.Count }));
                }

                if (notUninstalledGames.Count > 0)
                {
                    if (notUninstalledGames.Count == 1)
                    {
                        playniteAPI.Dialogs.ShowErrorMessage(
                            LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteGameUninstallError,
                                new Dictionary<string, IFluentType>
                                    { ["var0"] = (FluentString)LocalizationManager.Instance.GetString(LOC.CommonCheckLog) }),
                            notUninstalledGames[0].Name);
                    }
                    else
                    {
                        var notUninstalledGamesCombined = string.Join(", ", notUninstalledGames.Select(item => item.Name));
                        playniteAPI.Dialogs.ShowMessage(
                            $"{LocalizationManager.Instance.GetString(LOC.CommonUninstallError, new Dictionary<string, IFluentType> { ["appName"] = (FluentString)notUninstalledGamesCombined, ["count"] = (FluentNumber)notUninstalledGames.Count })} {LocalizationManager.Instance.GetString(LOC.CommonCheckLog)}");
                    }
                }
            }
        }
    }

    public class LegendaryPlayController : PlayController
    {
        private IPlayniteAPI playniteAPI = API.Instance;
        private static ILogger logger = LogManager.GetLogger();
        private CancellationTokenSource watcherToken;
        private CancellationTokenSource ubisoftWatcherToken;

        public LegendaryPlayController(Game game) : base(game)
        {
            Name = LocalizationManager.Instance.GetString(LOC.ThirdPartyEpicStartUsingClient,
                new Dictionary<string, IFluentType> { ["var0"] = (FluentString)"Legendary" });
        }

        public override void Dispose()
        {
            watcherToken?.Dispose();
            watcherToken = null;
            ubisoftWatcherToken?.Dispose();
        }

        public override async void Play(PlayActionArgs args)
        {
            Dispose();
            if (Directory.Exists(Game.InstallDirectory) && LegendaryLauncher.IsInstalled)
            {
                OnGameStarting();
                await LaunchGame();
            }
            else
            {
                InvokeOnStopped(new GameStoppedEventArgs());
                if (!LegendaryLauncher.IsInstalled)
                {
                    LegendaryLauncher.ShowNotInstalledError();
                }
            }
        }

        public void OnGameStarting()
        {
            LegendaryCloud.SyncGameSaves(Game, CloudSyncAction.Download);
        }

        public void OnGameClosed(double sessionLength)
        {
            LegendaryCloud.SyncGameSaves(Game, CloudSyncAction.Upload);
            var playtimeSyncEnabled = false;
            if (playniteAPI.ApplicationSettings.PlaytimeImportMode != PlaytimeImportMode.Never)
            {
                playtimeSyncEnabled = LegendaryLibrary.GetSettings().SyncPlaytime;
                var gameSettings = LegendaryGameSettingsView.LoadGameSettings(Game.GameId);
                if (gameSettings?.AutoSyncPlaytime != null)
                {
                    playtimeSyncEnabled = (bool)gameSettings.AutoSyncPlaytime;
                }
            }

            if (playtimeSyncEnabled)
            {
                var now = DateTime.UtcNow;
                var totalSeconds = sessionLength;
                var startTime = now.AddSeconds(-totalSeconds);
                var clientApi = new EpicAccountClient(playniteAPI);
                clientApi.UploadPlaytime(startTime, now, Game);
            }
        }

        public async Task LaunchGame(bool offline = false)
        {
            Dispose();
            var playArgs = new List<string>();
            playArgs.AddRange(new[] { "launch", Game.GameId });
            playArgs.Add("--skip-version-check");
            var globalSettings = LegendaryLibrary.GetSettings();
            var offlineModeEnabled = globalSettings.LaunchOffline;
            var gameSettings = LegendaryGameSettingsView.LoadGameSettings(Game.GameId);

            if (gameSettings.InstallPrerequisites)
            {
                var installProgressOptions =
                    new GlobalProgressOptions(LocalizationManager.Instance.GetString(LOC.CommonFinishingInstallation), false);
                playniteAPI.Dialogs.ActivateGlobalProgress(a => { LegendaryLauncher.CompleteGameInstallation(Game.GameId); },
                    installProgressOptions);
            }

            if (gameSettings?.LaunchOffline != null)
            {
                offlineModeEnabled = (bool)gameSettings.LaunchOffline;
            }

            var canRunOffline = false;
            if (offlineModeEnabled)
            {
                var appList = LegendaryLauncher.GetInstalledAppList();
                if (appList.ContainsKey(Game.GameId))
                {
                    if (appList[Game.GameId].Can_run_offline)
                    {
                        canRunOffline = true;
                    }
                }
            }

            if (canRunOffline || offline)
            {
                playArgs.Add("--offline");
            }

            if (gameSettings.StartupArguments?.Any() == true)
            {
                foreach (var userArg in gameSettings.StartupArguments)
                {
                    if (userArg.Contains("{"))
                    {
                        playArgs.Add(playniteAPI.ExpandGameVariables(Game, userArg));
                    }
                    else
                    {
                        playArgs.Add(userArg);
                    }
                }
            }

            if (!gameSettings.LanguageCode.IsNullOrEmpty())
            {
                playArgs.AddRange(new[] { "--language", gameSettings.LanguageCode });
            }

            if (!gameSettings.OverrideExe.IsNullOrEmpty())
            {
                playArgs.AddRange(new[] { "--override-exe", gameSettings?.OverrideExe });
            }

            var stdOutBuffer = new StringBuilder();
            var cmd = Cli.Wrap(LegendaryLauncher.ClientExecPath)
                         .WithArguments(playArgs)
                         .WithEnvironmentVariables(LegendaryLauncher.GetDefaultEnvironmentVariables())
                         .AddCommandToLog()
                         .WithValidation(CommandResultValidation.None);
            await foreach (var cmdEvent in cmd.ListenAsync())
            {
                switch (cmdEvent)
                {
                    case StartedCommandEvent started:
                        var monitor = new MonitorDirectory(Game.InstallDirectory);
                        if (monitor.IsTrackable())
                        {
                            if (File.Exists(Path.Combine(Game.InstallDirectory, "UplayLaunch.exe")))
                            {
                                // Borrowed from https://github.com/JosefNemec/PlayniteExtensions/blob/d3b1b50f45aa174751852198172a28a5ae947c6d/source/Libraries/UplayLibrary/UplayGameController.cs#L146
                                logger.Debug($"{Game.Name} requires Ubisoft launcher to run, waiting for it to start properly.");
                                // Solves issues with game process being started/shutdown multiple times during startup via Ubisoft Connect
                                ubisoftWatcherToken = new CancellationTokenSource();
                                while (true)
                                {
                                    if (ubisoftWatcherToken.IsCancellationRequested)
                                    {
                                        return;
                                    }

                                    if (ProcessExtensions.IsRunning("UbisoftGameLauncher"))
                                    {
                                        StartTracking(() => monitor.IsProcessRunning() > 0,
                                            () => monitor.IsProcessRunning());
                                        return;
                                    }

                                    await Task.Delay(5000);
                                }
                            }

                            StartTracking(() => monitor.IsProcessRunning() > 0,
                                () => monitor.IsProcessRunning());
                        }

                        break;
                    case StandardErrorCommandEvent stdErr:
                        stdOutBuffer.AppendLine(stdErr.Text);
                        break;
                    case ExitedCommandEvent exited:
                        if (exited.ExitCode != 0)
                        {
                            var errorMessage = stdOutBuffer.ToString();
                            logger.Debug("[Legendary] " + errorMessage);
                            logger.Error("[Legendary] exit code: " + exited.ExitCode);
                            if (errorMessage.Contains("Failed to establish a new connection")
                                || errorMessage.Contains("Log in failed")
                                || errorMessage.Contains("Login failed")
                                || errorMessage.Contains("No saved credentials"))
                            {
                                var appList = LegendaryLauncher.GetInstalledAppList();
                                if (appList.ContainsKey(Game.GameId))
                                {
                                    if (appList[Game.GameId].Can_run_offline)
                                    {
                                        var tryOfflineResponse =
                                            new MessageBoxOption(LocalizationManager.Instance.GetString(LOC.LegendaryEnableOfflineMode));
                                        var okResponse =
                                            new MessageBoxOption(LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteOkLabel),
                                                true, true);
                                        var offlineConfirm = playniteAPI.Dialogs.ShowMessage(
                                            LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteGameStartError,
                                                new Dictionary<string, IFluentType>
                                                {
                                                    ["var0"] = (FluentString)LocalizationManager.Instance.GetString(
                                                        LOC.ThirdPartyPlayniteLoginRequired)
                                                }), "", MessageBoxImage.Error,
                                            new List<MessageBoxOption> { tryOfflineResponse, okResponse });
                                        if (offlineConfirm == tryOfflineResponse)
                                        {
                                            watcherToken.Cancel();
                                            await LaunchGame(true);
                                            return;
                                        }

                                        InvokeOnStopped(new GameStoppedEventArgs());
                                    }
                                    else
                                    {
                                        InvokeOnStopped(new GameStoppedEventArgs());
                                        playniteAPI.Dialogs.ShowErrorMessage(LocalizationManager.Instance.GetString(
                                            LOC.ThirdPartyPlayniteGameStartError,
                                            new Dictionary<string, IFluentType>
                                            {
                                                ["var0"] = (FluentString)LocalizationManager.Instance.GetString(
                                                    LOC.ThirdPartyPlayniteLoginRequired)
                                            }));
                                    }
                                }
                            }
                            else
                            {
                                InvokeOnStopped(new GameStoppedEventArgs());
                                playniteAPI.Dialogs.ShowErrorMessage(LocalizationManager.Instance.GetString(
                                    LOC.ThirdPartyPlayniteGameStartError,
                                    new Dictionary<string, IFluentType>
                                        { ["var0"] = (FluentString)LocalizationManager.Instance.GetString(LOC.CommonCheckLog) }));
                            }
                        }
                        else
                        {
                            stdOutBuffer = null;
                        }

                        break;
                }
            }
        }

        public void StartTracking(
            Func<bool> trackingAction,
            Func<int> startupCheck = null,
            int trackingFrequency = 2000,
            int trackingStartDelay = 0)
        {
            if (watcherToken != null)
            {
                throw new Exception("Game is already being tracked.");
            }

            watcherToken = new CancellationTokenSource();
            Task.Run(async () =>
            {
                ulong playTimeMs = 0;
                var trackingWatch = new Stopwatch();
                var maxFailCount = 5;
                var failCount = 0;

                if (trackingStartDelay > 0)
                {
                    await Task.Delay(trackingStartDelay, watcherToken.Token).ContinueWith(task => { });
                }

                if (startupCheck != null)
                {
                    while (true)
                    {
                        if (watcherToken.IsCancellationRequested)
                        {
                            return;
                        }

                        if (failCount >= maxFailCount)
                        {
                            InvokeOnStopped(new GameStoppedEventArgs(0));
                            return;
                        }

                        try
                        {
                            var id = startupCheck();
                            if (id > 0)
                            {
                                InvokeOnStarted(new GameStartedEventArgs { StartedProcessId = id });
                                break;
                            }
                        }
                        catch (Exception e)
                        {
                            failCount++;
                            logger.Error(e, "Game startup tracking iteration failed.");
                        }

                        await Task.Delay(trackingFrequency, watcherToken.Token).ContinueWith(task => { });
                    }
                }

                while (true)
                {
                    failCount = 0;
                    if (watcherToken.IsCancellationRequested)
                    {
                        return;
                    }

                    if (failCount >= maxFailCount)
                    {
                        var playTimeS = playTimeMs / 1000;
                        InvokeOnStopped(new GameStoppedEventArgs(playTimeS));
                        OnGameClosed(playTimeS);
                        return;
                    }

                    try
                    {
                        trackingWatch.Restart();
                        if (!trackingAction())
                        {
                            var playTimeS = playTimeMs / 1000;
                            InvokeOnStopped(new GameStoppedEventArgs(playTimeS));
                            OnGameClosed(playTimeS);
                            return;
                        }
                    }
                    catch (Exception e)
                    {
                        failCount++;
                        logger.Error(e, "Game tracking iteration failed.");
                    }

                    await Task.Delay(trackingFrequency, watcherToken.Token).ContinueWith(task => { });
                    trackingWatch.Stop();
                    if (trackingWatch.ElapsedMilliseconds > trackingFrequency + 30_000)
                    {
                        // This is for cases where system is put into sleep or hibernation.
                        // Realistically speaking, one tracking interation should never take 30+ seconds,
                        // but lets use that as safe value in case this runs super slowly on some weird PCs.
                        continue;
                    }

                    playTimeMs += (ulong)trackingWatch.ElapsedMilliseconds;
                }
            });
        }
    }

    public class LegendaryUpdateController
    {
        private IPlayniteAPI playniteAPI = API.Instance;
        private static ILogger logger = LogManager.GetLogger();

        public async Task<Dictionary<string, UpdateInfo>> CheckGameUpdates(string gameTitle, string gameId, bool forceRefreshCache = false)
        {
            var gamesToUpdate = new Dictionary<string, UpdateInfo>();

            if (gameId == "eos-overlay")
            {
                var cacheVersionFile = Path.Combine(LegendaryLauncher.ConfigPath, "overlay_version.json");
                var newVersion = "";
                if (File.Exists(cacheVersionFile))
                {
                    if (File.GetLastWriteTime(cacheVersionFile) < DateTime.Now.AddDays(-7))
                    {
                        File.Delete(cacheVersionFile);
                    }
                }

                var correctJson = false;
                var overlayVersionInfo = new OverlayVersion.Rootobject();
                if (File.Exists(cacheVersionFile))
                {
                    var content = FileSystem.ReadFileAsStringSafe(cacheVersionFile);
                    if (!content.IsNullOrWhiteSpace() && Serialization.TryFromJson(content, out overlayVersionInfo))
                    {
                        if (overlayVersionInfo != null && overlayVersionInfo.Data != null && overlayVersionInfo.Data.BuildVersion != null)
                        {
                            correctJson = true;
                        }
                    }
                }

                if (!correctJson)
                {
                    var cmd = await Cli.Wrap(LegendaryLauncher.ClientExecPath)
                                       .WithArguments(new[] { "status", "--json" })
                                       .WithEnvironmentVariables(LegendaryLauncher.GetDefaultEnvironmentVariables())
                                       .AddCommandToLog()
                                       .WithValidation(CommandResultValidation.None)
                                       .ExecuteBufferedAsync();
                    var errorMessage = cmd.StandardError;
                    if (cmd.ExitCode != 0 || errorMessage.Contains("ERROR") || errorMessage.Contains("CRITICAL") ||
                        errorMessage.Contains("Error"))
                    {
                        logger.Error("[Legendary]" + cmd.StandardError);
                    }
                    else
                    {
                        var content = FileSystem.ReadFileAsStringSafe(cacheVersionFile);
                        if (!content.IsNullOrWhiteSpace() && Serialization.TryFromJson(content, out overlayVersionInfo))
                        {
                            if (overlayVersionInfo != null && overlayVersionInfo.Data != null &&
                                overlayVersionInfo.Data.BuildVersion != null)
                            {
                                correctJson = true;
                            }
                        }
                    }
                }

                if (correctJson)
                {
                    newVersion = overlayVersionInfo.Data.BuildVersion;
                    var overlayInstallFile = Path.Combine(LegendaryLauncher.ConfigPath, "overlay_install.json");
                    var overlayInstallContent = FileSystem.ReadFileAsStringSafe(overlayInstallFile);
                    if (!overlayInstallContent.IsNullOrWhiteSpace() &&
                        Serialization.TryFromJson(overlayInstallContent, out Installed overlayInstallInfo))
                    {
                        if (overlayInstallInfo != null && overlayInstallInfo.Version != null)
                        {
                            if (overlayInstallInfo.Version != newVersion)
                            {
                                var result = await LegendaryLauncher.GetUpdateSizes("eos-overlay");
                                if (result.Download_size != 0)
                                {
                                    var updateInfo = new UpdateInfo
                                    {
                                        Version = newVersion,
                                        Title = gameTitle,
                                        Download_size = result.Download_size,
                                        Disk_size = result.Disk_size,
                                        Install_path = overlayInstallInfo.Install_path,
                                        Old_version = overlayInstallInfo.Version
                                    };
                                    gamesToUpdate.Add(gameId, updateInfo);
                                }
                            }
                        }
                    }
                }
                else
                {
                    logger.Error($"An error occured during checking {gameTitle} updates.");
                }

                return gamesToUpdate;
            }

            var newGameData = new LegendaryGameInfo.Game
            {
                Title = gameTitle,
                App_name = gameId
            };
            var newGameInfo = await LegendaryLauncher.GetGameInfo(newGameData, false, true, forceRefreshCache);
            if (newGameInfo.Game != null)
            {
                var installedAppList = LegendaryLauncher.GetInstalledAppList();
                if (installedAppList.ContainsKey(gameId))
                {
                    var oldGameInfo = installedAppList[gameId];
                    if (oldGameInfo.Version != newGameInfo.Game.Version)
                    {
                        var resultUpdateSizes = await LegendaryLauncher.GetUpdateSizes(gameId);
                        if (resultUpdateSizes.Download_size != 0)
                        {
                            var updateInfo = new UpdateInfo
                            {
                                Version = newGameInfo.Game.Version,
                                Title = newGameInfo.Game.Title,
                                Download_size = resultUpdateSizes.Download_size,
                                Disk_size = resultUpdateSizes.Disk_size,
                                Install_path = oldGameInfo.Install_path,
                                Old_version = oldGameInfo.Version
                            };
                            gamesToUpdate.Add(oldGameInfo.App_name, updateInfo);
                        }
                    }

                    // We need to also check for DLCs updates (see https://github.com/derrod/legendary/issues/506)
                    if (newGameInfo.Game.Owned_dlc.Count > 0)
                    {
                        foreach (var dlc in newGameInfo.Game.Owned_dlc)
                        {
                            if (!dlc.App_name.IsNullOrEmpty())
                            {
                                if (installedAppList.ContainsKey(dlc.App_name))
                                {
                                    var oldDlcInfo = installedAppList[dlc.App_name];
                                    var dlcData = new LegendaryGameInfo.Game
                                    {
                                        Title = dlc.Title.RemoveTrademarks(),
                                        App_name = dlc.App_name
                                    };
                                    var newDlcInfo = await LegendaryLauncher.GetGameInfo(dlcData, false, true, forceRefreshCache);
                                    if (newDlcInfo.Game != null)
                                    {
                                        if (oldDlcInfo.Version != newDlcInfo.Game.Version)
                                        {
                                            var resultDlcUpdateSizes = await LegendaryLauncher.GetUpdateSizes(gameId);
                                            if (resultDlcUpdateSizes.Download_size != 0)
                                            {
                                                var updateDlcInfo = new UpdateInfo
                                                {
                                                    Version = newDlcInfo.Game.Version,
                                                    Title = newDlcInfo.Game.Title,
                                                    Download_size = resultDlcUpdateSizes.Download_size,
                                                    Disk_size = resultDlcUpdateSizes.Disk_size,
                                                    Install_path = oldDlcInfo.Install_path,
                                                    Old_version = oldDlcInfo.Version
                                                };
                                                gamesToUpdate.Add(oldDlcInfo.App_name, updateDlcInfo);
                                            }
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            else
            {
                logger.Error($"An error occured during checking {gameTitle} updates.");
                var updateInfo = new UpdateInfo
                {
                    Version = "0",
                    Title = gameTitle,
                    Download_size = 0,
                    Disk_size = 0,
                    Success = false
                };
                gamesToUpdate.Add(gameId, updateInfo);
            }

            return gamesToUpdate;
        }

        public async Task<Dictionary<string, UpdateInfo>> CheckAllGamesUpdates()
        {
            var cacheInfoPath = LegendaryLibrary.Instance.GetCachePath("updateinfocache");
            var cacheInfoFile = Path.Combine(cacheInfoPath, "allInstalledGames" + ".tsv");
            if (!Directory.Exists(cacheInfoPath))
            {
                Directory.CreateDirectory(cacheInfoPath);
            }
            var correctJson = false;
            var allGamesUpdatesInfo = new LegendaryCheckUpdatesInfo();

            var appList = LegendaryLauncher.GetInstalledAppList().Where(item => !item.Value.Is_dlc).OrderBy(item => item.Value.Title);
            if (File.Exists(cacheInfoFile))
            {
                if (File.GetLastWriteTime(cacheInfoFile) < DateTime.Now.AddDays(-7))
                {
                    File.Delete(cacheInfoFile);
                }
            }
            if (File.Exists(cacheInfoFile))
            {
                var content = FileSystem.ReadFileAsStringSafe(cacheInfoFile);
                if (!content.IsNullOrWhiteSpace())
                {
                    using Csv tsv = Csv.FromString(content, '\t', true);
                    var checkUpdatesInfoTsv = tsv.Map<LegendaryCheckUpdatesInfo>().ToList();
                    var cachedAppNames = new HashSet<string>(checkUpdatesInfoTsv.Select(i => i.AppName));
                    if (checkUpdatesInfoTsv.Count > 0)
                    {
                        correctJson = true;
                        foreach (var game in appList)
                        {
                            if (!cachedAppNames.Contains(game.Value.App_name))
                            {
                                correctJson = false;
                            }
                        }
                    }
                }
            }

            var newContent = "";
            if (!correctJson)
            {
                var cmd = await Cli.Wrap(LegendaryLauncher.ClientExecPath)
                                     .WithArguments(new[] { "-A", "120", "list-installed", "--check-updates", "--tsv" })
                                     .WithEnvironmentVariables(LegendaryLauncher.GetDefaultEnvironmentVariables())
                                     .AddCommandToLog()
                                     .WithValidation(CommandResultValidation.None)
                                     .ExecuteBufferedAsync();
                var errorMessage = cmd.StandardError;
                if (cmd.ExitCode != 0 || errorMessage.Contains("ERROR") || errorMessage.Contains("CRITICAL") || errorMessage.Contains("Error"))
                {
                    if (!errorMessage.Contains("old manifest") && !errorMessage.Contains("EGL ProgramData"))
                    {
                        logger.Error("[Legendary]" + cmd.StandardError);
                    } 
                }
                if (!cmd.StandardOutput.IsNullOrWhiteSpace())
                {
                    File.WriteAllText(cacheInfoFile, cmd.StandardOutput);
                    correctJson = true;
                    newContent = cmd.StandardOutput;
                }
            }

            var gamesToUpdate = new Dictionary<string, UpdateInfo>();
            if (correctJson)
            {
                if (newContent == "")
                {
                    newContent = FileSystem.ReadFileAsStringSafe(cacheInfoFile);
                }
                if (!newContent.IsNullOrWhiteSpace())
                {
                    using Csv tsv = Csv.FromString(newContent, '\t', true);
                    var checkUpdatesInfoTsv = tsv.Map<LegendaryCheckUpdatesInfo>().ToList();
                    foreach (var gameUpdateInfo in checkUpdatesInfoTsv)
                    {
                        if (gameUpdateInfo.UpdateAvailable == false)
                        {
                            continue;
                        }
                        var gameId = gameUpdateInfo.AppName;
                        var gameSettings = LegendaryGameSettingsView.LoadGameSettings(gameId);
                        var canUpdate = true;
                        if (gameSettings.DisableGameVersionCheck == true)
                        {
                            canUpdate = false;
                        }
                        if (!canUpdate)
                        {
                            continue;
                        }
                        var resultUpdateSizes = await LegendaryLauncher.GetUpdateSizes(gameId);
                        if (resultUpdateSizes.Download_size != 0)
                        {
                            var updateInfo = new UpdateInfo
                            {
                                Version = gameUpdateInfo.AvailableVersion,
                                Title = gameUpdateInfo.AppTitle,
                                Download_size = resultUpdateSizes.Download_size,
                                Disk_size = resultUpdateSizes.Disk_size,
                                Install_path = gameUpdateInfo.InstallPath,
                                Old_version = gameUpdateInfo.InstalledVersion,
                            };
                            gamesToUpdate.Add(gameId, updateInfo);
                        }
                    }
                }
            }

            if (LegendaryLauncher.IsEOSOverlayInstalled)
            {
                var legendaryUpdateController = new LegendaryUpdateController();
                var overlayToUpdate = await legendaryUpdateController.CheckGameUpdates(
                    LocalizationManager.Instance.GetString(LOC.CommonOverlay,
                        new Dictionary<string, IFluentType> { ["overlayName"] = (FluentString)"EOS" }), "eos-overlay");
                if (overlayToUpdate.Count > 0)
                {
                    gamesToUpdate.Add("eos-overlay", overlayToUpdate["eos-overlay"]);
                }
            }

            return gamesToUpdate;
        }

        public async Task UpdateGame(
            Dictionary<string, UpdateInfo> gamesToUpdate, string gameTitle = "", bool silently = false,
            DownloadProperties downloadProperties = null)
        {
            var updateTasks = new List<DownloadManagerData.Download>();
            if (gamesToUpdate.Count > 0)
            {
                var canUpdate = true;
                if (canUpdate)
                {
                    if (silently)
                    {
                        var playniteApi = API.Instance;
                        playniteApi.Notifications.Add(new NotificationMessage("LegendaryGamesUpdates",
                            LocalizationManager.Instance.GetString(LOC.CommonGamesUpdatesUnderway), NotificationType.Info));
                    }

                    var installedAppList = LegendaryLauncher.GetInstalledAppList();
                    foreach (var gameToUpdate in gamesToUpdate)
                    {
                        var settings = LegendaryLibrary.GetSettings();
                        var newDownloadProperties = new DownloadProperties
                        {
                            downloadAction = DownloadAction.Update,
                            enableReordering = settings.EnableReordering,
                            maxWorkers = settings.MaxWorkers,
                            maxSharedMemory = settings.MaxSharedMemory
                        };
                        if (downloadProperties != null)
                        {
                            newDownloadProperties = Serialization.GetClone(downloadProperties);
                        }

                        newDownloadProperties.installPath = gameToUpdate.Value.Install_path;

                        var updateTask = new DownloadManagerData.Download
                        {
                            gameID = gameToUpdate.Key,
                            name = gameToUpdate.Value.Title,
                            downloadSizeNumber = gameToUpdate.Value.Download_size,
                            installSizeNumber = gameToUpdate.Value.Disk_size,
                            downloadProperties = newDownloadProperties
                        };
                        if (gameToUpdate.Value.Install_path.IsNullOrEmpty())
                        {
                            logger.Warn($"No install path for {gameToUpdate.Value.Title}, skipping...");
                            continue;
                        }

                        updateTask.downloadProperties.installPath = Directory.GetParent(gameToUpdate.Value.Install_path).FullName;
                        updateTask.fullInstallPath = gameToUpdate.Value.Install_path;
                        if (installedAppList != null)
                        {
                            if (installedAppList.ContainsKey(gameToUpdate.Key))
                            {
                                var installedGameData = installedAppList[gameToUpdate.Key];
                                if (installedGameData.Install_tags != null && installedGameData.Install_tags.Count > 0)
                                {
                                    updateTask.downloadProperties.extraContent = installedGameData.Install_tags;
                                }

                                var requiredTags = await LegendaryLauncher.GetRequiredSdlsTags(updateTask);
                                foreach (var requiredTag in requiredTags)
                                {
                                    updateTask.downloadProperties.extraContent.AddMissing(requiredTag);
                                }
                            }
                        }

                        updateTasks.Add(updateTask);
                    }

                    if (updateTasks.Count > 0)
                    {
                        var downloadLogic = (LegendaryDownloadLogic)LegendaryLibrary.Instance.UnifiedDownloadLogic;
                        await downloadLogic.AddTasks(updateTasks, silently);
                    }
                }
            }
            else if (!silently)
            {
                playniteAPI.Dialogs.ShowMessage(LocalizationManager.Instance.GetString(LOC.CommonNoUpdatesAvailable), gameTitle);
            }
        }
    }
}