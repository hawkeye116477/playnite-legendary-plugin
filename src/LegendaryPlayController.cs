using CliWrap;
using CliWrap.EventStream;
using CommonPlugin;
using CommonPlugin.Enums;
using LegendaryLibraryNS.Services;
using Linguini.Shared.Types.Bundle;
using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;

namespace LegendaryLibraryNS
{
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

        public async Task OnGameClosed(double sessionLength)
        {
            LegendaryCloud.SyncGameSaves(Game, CloudSyncAction.Upload);
            await LegendaryPendingPlaytime.UploadPendingPlaytime();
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
                clientApi.UploadPlaytime(startTime, now, Game.GameId, Game.Name);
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
                        await OnGameClosed(playTimeS);
                        return;
                    }

                    try
                    {
                        trackingWatch.Restart();
                        if (!trackingAction())
                        {
                            var playTimeS = playTimeMs / 1000;
                            InvokeOnStopped(new GameStoppedEventArgs(playTimeS));
                            await OnGameClosed(playTimeS);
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
}
