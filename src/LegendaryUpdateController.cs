using CliWrap;
using CliWrap.Buffered;
using CommonPlugin;
using CommonPlugin.Enums;
using CsvSwan;
using LegendaryLibraryNS.Models;
using Linguini.Shared.Types.Bundle;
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
            var cacheInfoPath = LegendaryLibrary.Instance.GetCachePath("allGames");
            var cacheInfoFile = Path.Combine(cacheInfoPath, "gamesUpdates.tsv");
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
