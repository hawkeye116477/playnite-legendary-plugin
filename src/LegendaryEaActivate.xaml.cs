using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using CliWrap;
using CliWrap.Buffered;
using CliWrap.EventStream;
using CommonPlugin;
using LegendaryLibraryNS.Models;
using Linguini.Shared.Types.Bundle;
using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Data;

namespace LegendaryLibraryNS
{
    /// <summary>
    /// Interaction logic for LegendaryEaActivate.xaml
    /// </summary>
    public partial class LegendaryEaActivate : UserControl
    {
        private ILogger logger = LogManager.GetLogger();
        private IPlayniteAPI playniteAPI = API.Instance;

        public LegendaryEaActivate()
        {
            InitializeComponent();
        }

        private async void UserControl_Loaded(object sender, RoutedEventArgs e)
        {
            CommonHelpers.SetControlBackground(this);
            EaGamesSP.Visibility = Visibility.Collapsed;
            LoadingEaTB.Visibility = Visibility.Visible;
            if (!LegendaryLauncher.IsInstalled)
            {
                playniteAPI.Dialogs.ShowErrorMessage(LocalizationManager.Instance.GetString(LOC.CommonLauncherNotInstalled));
                return;
            }

            var cacheInfoPath = LegendaryLibrary.Instance.GetCachePath("infocache");
            var cacheInfoFile = Path.Combine(cacheInfoPath, "_allEaGames.json");
            var eaGamesOnly = new List<LegendaryMetadata>();
            var correctJson = false;
            if (File.Exists(cacheInfoFile))
            {
                if (File.GetLastWriteTime(cacheInfoFile) < DateTime.Now.AddDays(-7))
                {
                    File.Delete(cacheInfoFile);
                }
            }

            var eaGamesOutput = new List<LegendaryMetadata>();
            string content;
            if (File.Exists(cacheInfoFile))
            {
                content = FileSystem.ReadFileAsStringSafe(cacheInfoFile);
                if (!content.IsNullOrEmpty())
                {
                    if (Serialization.TryFromJson(content, out eaGamesOutput))
                    {
                        foreach (var eaGame in eaGamesOutput)
                        {
                            eaGamesOnly.Add(eaGame);
                        }

                        correctJson = true;
                    }
                }
            }

            if (!correctJson)
            {
                var result = await Cli.Wrap(LegendaryLauncher.ClientExecPath)
                                      .WithArguments(new[] { "-A", "120", "list", "-T", "--json", "--force-refresh" })
                                      .WithEnvironmentVariables(LegendaryLauncher.GetDefaultEnvironmentVariables())
                                      .AddCommandToLog()
                                      .WithValidation(CommandResultValidation.None)
                                      .ExecuteBufferedAsync();
                if (result.StandardOutput.IsNullOrEmpty())
                {
                    logger.Error("[Legendary]" + result.StandardError);
                    if (result.StandardError.Contains("Failed to establish a new connection")
                        || result.StandardError.Contains("Log in failed")
                        || result.StandardError.Contains("Login failed")
                        || result.StandardError.Contains("No saved credentials"))
                    {
                        playniteAPI.Dialogs.ShowErrorMessage(LocalizationManager.Instance.GetString(
                            LOC.ThirdPartyPlayniteMetadataDownloadError,
                            new Dictionary<string, IFluentType>
                                { ["var0"] = (FluentString)LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteLoginRequired) }));
                    }
                    else
                    {
                        playniteAPI.Dialogs.ShowErrorMessage(LocalizationManager.Instance.GetString(
                            LOC.ThirdPartyPlayniteMetadataDownloadError,
                            new Dictionary<string, IFluentType>
                                { ["var0"] = (FluentString)LocalizationManager.Instance.GetString(LOC.CommonCheckLog) }));
                    }
                }
                else
                {
                    var jediFound = false;
                    if (Serialization.TryFromJson(result.StandardOutput, out eaGamesOutput))
                    {
                        foreach (var eaGame in eaGamesOutput)
                        {
                            var thirdPartyManagedApp = eaGame.metadata?.customAttributes?.ThirdPartyManagedApp?.value.ToLower();
                            if (thirdPartyManagedApp == "origin" || thirdPartyManagedApp == "the ea app")
                            {
                                if (thirdPartyManagedApp == "the ea app")
                                {
                                    eaGame.metadata.customAttributes.ThirdPartyManagedApp.value = "Origin";
                                    var metadataFile = Path.Combine(LegendaryLauncher.ConfigPath, "metadata", eaGame.app_name + ".json");
                                    if (File.Exists(metadataFile))
                                    {
                                        content = FileSystem.ReadFileAsStringSafe(metadataFile);
                                        if (!content.IsNullOrEmpty())
                                        {
                                            var contentObject = Serialization.FromJson<LegendaryMetadata>(content);
                                            contentObject.metadata.customAttributes.ThirdPartyManagedApp.value = "Origin";
                                            var strConf = Serialization.ToJson(contentObject, true);
                                            File.WriteAllText(metadataFile, strConf);
                                        }
                                    }
                                }

                                eaGame.app_title = eaGame.app_title.RemoveTrademarks();
                                eaGamesOnly.Add(eaGame);
                                if (!jediFound && eaGame.app_title.Contains("Star Wars"))
                                {
                                    jediFound = true;
                                }
                            }
                        }
                    }

                    if (eaGamesOnly.Count > 0)
                    {
                        if (jediFound)
                        {
                            playniteAPI.Dialogs.ShowMessage(LocalizationManager.Instance.GetString(LOC.LegendaryStarWarsMessage), "",
                                MessageBoxButton.OK, MessageBoxImage.Information);
                        }

                        var commonHelpers = LegendaryLibrary.Instance.commonHelpers;
                        commonHelpers.SaveJsonSettingsToFile(eaGamesOnly, cacheInfoPath, "_allEaGames");
                    }
                }
            }

            EaGamesLB.ItemsSource = eaGamesOnly;
            LoadingEaTB.Visibility = Visibility.Collapsed;
            if (eaGamesOnly.Count > 0)
            {
                EaGamesSP.Visibility = Visibility.Visible;
            }
            else
            {
                NoEaGamesTB.Visibility = Visibility.Visible;
            }
        }

        private void EaGamesLB_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (EaGamesLB.SelectedIndex == -1)
            {
                ActivateBtn.IsEnabled = false;
            }
            else
            {
                ActivateBtn.IsEnabled = true;
            }
        }

        private void SelectAllBtn_Click(object sender, RoutedEventArgs e)
        {
            if (EaGamesLB.Items.Count > 0)
            {
                if (EaGamesLB.Items.Count == EaGamesLB.SelectedItems.Count)
                {
                    EaGamesLB.UnselectAll();
                }
                else
                {
                    EaGamesLB.SelectAll();
                }
            }
        }

        private async void ActivateBtn_Click(object sender, RoutedEventArgs e)
        {
            playniteAPI.Dialogs.ShowMessage(LocalizationManager.Instance.GetString(LOC.LegendaryEaNotice), "", MessageBoxButton.OK,
                MessageBoxImage.Information);
            var errorDisplayed = false;
            var i = 0;
            foreach (var selectedGame in EaGamesLB.SelectedItems.Cast<LegendaryMetadata>())
            {
                var canActivate = true;
                i++;
                if (i > 1)
                {
                    var confirmActivate = playniteAPI.Dialogs.ShowMessage(
                        LocalizationManager.Instance.GetString(LOC.LegendaryActivateNextConfirm),
                        "",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);
                    if (confirmActivate == MessageBoxResult.No)
                    {
                        canActivate = false;
                    }
                }

                if (canActivate)
                {
                    var stdOutBuffer = new StringBuilder();
                    var cmd = Cli.Wrap(LegendaryLauncher.ClientExecPath)
                                 .WithArguments(new[] { "launch", selectedGame.app_name, "--origin" })
                                 .WithEnvironmentVariables(LegendaryLauncher.GetDefaultEnvironmentVariables())
                                 .AddCommandToLog()
                                 .WithValidation(CommandResultValidation.None);
                    await foreach (var cmdEvent in cmd.ListenAsync())
                    {
                        switch (cmdEvent)
                        {
                            case StartedCommandEvent started:
                                break;
                            case StandardErrorCommandEvent stdErr:
                                stdOutBuffer.AppendLine(stdErr.Text);
                                break;
                            case ExitedCommandEvent exited:
                                if (exited.ExitCode != 0)
                                {
                                    var errorMessage = stdOutBuffer.ToString();
                                    if (errorMessage.Contains("ERROR") || errorMessage.Contains("WARNING") ||
                                        errorMessage.Contains("exceptions"))
                                    {
                                        errorDisplayed = true;
                                        logger.Error(errorMessage);
                                    }
                                    else if (errorMessage.Contains("Failed to establish a new connection")
                                             || errorMessage.Contains("Log in failed")
                                             || errorMessage.Contains("Login failed")
                                             || errorMessage.Contains("No saved credentials"))
                                    {
                                        playniteAPI.Dialogs.ShowErrorMessage(
                                            LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteLoginRequired));
                                    }
                                }

                                break;
                        }
                    }
                }
            }

            if (errorDisplayed)
            {
                playniteAPI.Dialogs.ShowErrorMessage(LocalizationManager.Instance.GetString(LOC.LegendaryGamesActivateFailure,
                    new Dictionary<string, IFluentType>
                    {
                        ["companyAccount"] = (FluentString)"EA",
                        ["reason"] = (FluentString)LocalizationManager.Instance.GetString(LOC.CommonCheckLog)
                    }));
            }
            else
            {
                playniteAPI.Dialogs.ShowMessage(LocalizationManager.Instance.GetString(LOC.LegendaryGamesActivateSuccess,
                    new Dictionary<string, IFluentType> { ["companyAccount"] = (FluentString)"EA" }));
            }
        }
    }
}