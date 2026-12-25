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
}