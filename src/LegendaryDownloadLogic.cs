using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using CliWrap;
using CliWrap.EventStream;
using CommonPlugin;
using CommonPlugin.Enums;
using LegendaryLibraryNS.Models;
using LegendaryLibraryNS.Services;
using Linguini.Shared.Types.Bundle;
using Microsoft.Win32;
using Playnite.Commands;
using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Models;
using UnifiedDownloadManagerApiNS;
using UnifiedDownloadManagerApiNS.Interfaces;
using UnifiedDownloadManagerApiNS.Models;

namespace LegendaryLibraryNS
{
    public class LegendaryDownloadLogic : IUnifiedDownloadLogic
    {
        private static readonly RetryHandler retryHandler = new RetryHandler(new HttpClientHandler());
        private static readonly HttpClient client = new HttpClient(retryHandler);
        private static readonly ILogger logger = LogManager.GetLogger();
        private IPlayniteAPI playniteAPI = API.Instance;

        public static async Task WaitUntilLegendaryCloses()
        {
            var installedLockPath = Path.Combine(LegendaryLauncher.ConfigPath, "installed.json.lock");
            if (File.Exists(installedLockPath) && Helpers.IsFileLocked(installedLockPath))
            {
                await Task.Delay(1000);
                await WaitUntilLegendaryCloses();
            }
        }

        public static bool CheckIfUdmInstalled()
        {
            var playniteAPI = API.Instance;
            var installed = playniteAPI.Addons.Plugins.Any(plugin => plugin.Id.Equals(UnifiedDownloadManagerSharedProperties.Id));
            if (!installed)
            {
                var options = new List<MessageBoxOption>
                {
                    new MessageBoxOption(LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteInstallGame)),
                    new MessageBoxOption(LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteOkLabel))
                };
                var result = playniteAPI.Dialogs.ShowMessage(
                    LocalizationManager.Instance.GetString(LOC.CommonLauncherNotInstalled,
                        new Dictionary<string, IFluentType> { ["launcherName"] = (FluentString)"Unified Download Manager" }),
                    "Legendary (Epic Games) library integration", MessageBoxImage.Error, options);
                if (result == options[0])
                {
                    GlobalCommands.NavigateUrl("playnite://playnite/installaddon/UnifiedDownloadManager");
                }
            }

            return installed;
        }

        public async Task AddTasks(List<DownloadManagerData.Download> downloadTasks, bool silently = false)
        {
            var unifiedTasks = new List<UnifiedDownload>();
            var downloadItemsAlreadyAdded = new List<string>();
            var unifiedDownloadManagerApi = new UnifiedDownloadManagerApi();
            foreach (var downloadTask in downloadTasks)
            {
                var completedDownload = true;
                var wantedUnifiedItem = unifiedDownloadManagerApi.GetTask(downloadTask.gameID, LegendaryLibrary.Instance.Id.ToString());
                if (wantedUnifiedItem != null)
                {
                    if (wantedUnifiedItem.status != UnifiedDownloadStatus.Completed)
                    {
                        completedDownload = false;
                    }
                }

                if (completedDownload)
                {
                    var wantedPluginItem =
                        LegendaryLibrary.Instance.pluginDownloadData.downloads.FirstOrDefault(item => item.gameID == downloadTask.gameID);
                    if (wantedPluginItem != null)
                    {
                        LegendaryLibrary.Instance.pluginDownloadData.downloads.Remove(wantedPluginItem);
                        wantedPluginItem =
                            LegendaryLibrary.Instance.pluginDownloadData.downloads.FirstOrDefault(item =>
                                item.gameID == downloadTask.gameID);
                    }

                    if (wantedUnifiedItem != null)
                    {
                        unifiedDownloadManagerApi.RemoveTask(wantedUnifiedItem);
                        wantedUnifiedItem = unifiedDownloadManagerApi.GetTask(downloadTask.gameID, LegendaryLibrary.Instance.Id.ToString());
                    }
                }

                if (wantedUnifiedItem != null)
                {
                    downloadItemsAlreadyAdded.Add(wantedUnifiedItem.name);
                    continue;
                }

                LegendaryLibrary.Instance.pluginDownloadData.downloads.Add(downloadTask);
                var unifiedTask = new UnifiedDownload
                {
                    gameID = downloadTask.gameID,
                    name = downloadTask.name,
                    downloadSizeBytes = downloadTask.downloadSizeNumber,
                    installSizeBytes = downloadTask.installSizeNumber,
                    fullInstallPath = downloadTask.fullInstallPath,
                    pluginId = LegendaryLibrary.Instance.Id.ToString(),
                    sourceName = "Epic",
                    addedTime = downloadTask.addedTime
                };
                unifiedTasks.Add(unifiedTask);
            }

            await unifiedDownloadManagerApi.AddTasks(unifiedTasks);
            LegendaryLibrary.Instance.SaveDownloadData();

            if (!silently && unifiedTasks.Count == 0)
            {
                if (downloadItemsAlreadyAdded.Count > 0)
                {
                    var downloadItemsAlreadyAddedCombined = downloadItemsAlreadyAdded[0];
                    if (downloadItemsAlreadyAdded.Count > 1)
                    {
                        downloadItemsAlreadyAddedCombined = string.Join(", ", downloadItemsAlreadyAdded.Select(item => item.ToString()));
                    }

                    playniteAPI.Dialogs.ShowMessage(
                        LocalizationManager.Instance.GetString(LOC.CommonDownloadAlreadyExists,
                            new Dictionary<string, IFluentType>
                            {
                                ["appName"] = (FluentString)downloadItemsAlreadyAddedCombined,
                                ["count"] = (FluentNumber)downloadItemsAlreadyAdded.Count,
                                ["pluginShortName"] = (FluentString)"Unified Download Manager"
                            }), "", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        public async Task StartDownload(UnifiedDownload downloadTask)
        {
            var gameID = downloadTask.gameID;
            var unifiedDownloadManagerApi = new UnifiedDownloadManagerApi();
            var wantedUnifiedTask = unifiedDownloadManagerApi.GetTask(gameID, LegendaryLibrary.Instance.Id.ToString());
            try
            {
                if (gameID == "legendary-launcher")
                {
                    await DownloadLauncher(wantedUnifiedTask);
                }
                else
                {
                    await DownloadOtherThings(downloadTask);
                }
            }
            catch (Exception ex)
            {
                if (ex is OperationCanceledException && (downloadTask.status == UnifiedDownloadStatus.Canceled ||
                                                         downloadTask.status == UnifiedDownloadStatus.Paused))
                {
                    if (downloadTask.status == UnifiedDownloadStatus.Canceled)
                    {
                        await OnCancelDownload(downloadTask);
                    }
                }
                else
                {
                    logger.Debug($"An error occured during downloading {downloadTask.name}: {ex.Message}");
                    downloadTask.status = UnifiedDownloadStatus.Error;
                }
            }
            finally
            {
                LegendaryLibrary.Instance.SaveDownloadData();
            }
        }

        private async Task DownloadLauncher(UnifiedDownload downloadTask, int bufferSize = 1 * 1024 * 1024)
        {
            var totalStopwatch = Stopwatch.StartNew();
            downloadTask.status = UnifiedDownloadStatus.Running;
            client.DefaultRequestHeaders.Clear();
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", LegendaryLauncher.userAgent);

            var tempDir = Path.Combine(downloadTask.fullInstallPath, ".Downloader_temp");
            if (!CommonHelpers.IsDirectoryWritable(tempDir))
            {
                var tempFolderName = $"{downloadTask.gameID}_PlayniteLegendaryPlugin";
                tempDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "temp", tempFolderName);
            }

            Directory.CreateDirectory(tempDir);

            long totalSize = 0;
            long downloadedBytes = 0;

            var url = "";
            var versionInfoContent = await LegendaryLauncher.GetVersionInfoContent();
            if (versionInfoContent.Tag_name != null)
            {
                var latestTag = $"{versionInfoContent.Tag_name}/legendary";
                string[] validLegendarySuffixes = { "x86_64.exe", "x64.exe", ".exe" };
                var newAsset = validLegendarySuffixes.Select(suffix =>
                                                          versionInfoContent.Assets.FirstOrDefault(a =>
                                                              a.Browser_download_url.Contains(latestTag)
                                                              && a.Browser_download_url.EndsWith(suffix)))
                                                     .FirstOrDefault(a => a != null);
                if (newAsset.Browser_download_url != null)
                {
                    url = newAsset.Browser_download_url;
                }
            }

            using var headRequest = new HttpRequestMessage(HttpMethod.Head, url);
            using var headResponse =
                await client.SendAsync(headRequest, HttpCompletionOption.ResponseHeadersRead, downloadTask.gracefulCts.Token);
            headResponse.EnsureSuccessStatusCode();
            totalSize = headResponse.Content.Headers.ContentLength ?? 0;
            downloadTask.downloadSizeBytes = totalSize;
            downloadTask.installSizeBytes = totalSize;
            var contentDisposition = headResponse.Content.Headers.ContentDisposition;
            var serverFileName =
                contentDisposition?.FileNameStar ??
                contentDisposition?.FileName;
            if (serverFileName.IsNullOrEmpty())
            {
                var finalUrl = headResponse.RequestMessage.RequestUri;
                serverFileName = Path.GetFileName(finalUrl.LocalPath);
            }

            var tempPath = Path.Combine(tempDir, serverFileName.Trim('"'));
            downloadedBytes = File.Exists(tempPath) ? new FileInfo(tempPath).Length : 0;
            var lastBytes = downloadedBytes;

            var finalPath = Path.Combine(downloadTask.fullInstallPath, serverFileName.Trim('"'));

            void DoFinalStep(string tempPath, string finalPath)
            {
                var oldBinaryPath = LegendaryLauncher.ClientExecPath;
                var newBinary = Path.GetFileName(tempPath);
                if (!CommonHelpers.IsDirectoryWritable(Path.GetDirectoryName(finalPath)))
                {
                    var copyCmdArgs = new List<string>
                    {
                        "/c",
                        "robocopy",
                        Path.GetDirectoryName(tempPath),
                        Path.GetDirectoryName(finalPath),
                        newBinary,
                        "/R:3",
                        "/COPYALL"
                    };
                    if (File.Exists(oldBinaryPath))
                    {
                        copyCmdArgs.AddRange(new List<string>
                        {
                            "&",
                            "if",
                            "%errorlevel%",
                            "LSS",
                            "2",
                            "del",
                            oldBinaryPath
                        });
                    }

                    var copyCmd = Cli.Wrap("cmd.exe")
                                     .WithArguments(copyCmdArgs);
                    var proc = ProcessStarter.StartProcess("cmd.exe", copyCmd.Arguments, true);
                    proc.WaitForExit();
                }
                else
                {
                    if (File.Exists(oldBinaryPath))
                    {
                        File.Delete(oldBinaryPath);
                    }

                    File.Move(tempPath, finalPath);
                }
            }

            if (totalSize > 0 && downloadedBytes >= totalSize)
            {
                DoFinalStep(tempPath, finalPath);
                downloadTask.downloadedBytes = downloadedBytes;
                downloadTask.status = UnifiedDownloadStatus.Completed;
                return;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, url);

            if (downloadedBytes > 0)
            {
                request.Headers.Range = new RangeHeaderValue(downloadedBytes, null);
            }

            var speedStopwatch = Stopwatch.StartNew();
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, downloadTask.gracefulCts.Token);
            response.EnsureSuccessStatusCode();

            using var networkStream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);

            var bytesRead = 0;
            var totalNetWorkBytes = downloadedBytes;
            var totalDiskBytes = downloadedBytes;
            var lastNetWorkBytes = downloadedBytes;
            var lastDiskBytes = downloadedBytes;

            var buffer = new byte[bufferSize];
            var fileMode = downloadedBytes > 0 ? FileMode.Append : FileMode.Create;

            using (var tempFs = new FileStream(tempPath, fileMode, FileAccess.Write, FileShare.Read, bufferSize, FileOptions.Asynchronous))
            {
                while ((bytesRead = await networkStream.ReadAsync(buffer, 0, buffer.Length, downloadTask.gracefulCts.Token)
                                                       .ConfigureAwait(false)) > 0)
                {
                    totalNetWorkBytes += bytesRead;

                    await tempFs.WriteAsync(buffer, 0, bytesRead, downloadTask.gracefulCts.Token).ConfigureAwait(false);

                    totalDiskBytes += bytesRead;

                    if (speedStopwatch.ElapsedMilliseconds >= 900)
                    {
                        var elapsed = speedStopwatch.Elapsed;
                        var seconds = elapsed.TotalSeconds;

                        if (seconds > 0)
                        {
                            var deltaNet = totalNetWorkBytes - lastNetWorkBytes;
                            downloadTask.downloadSpeedBytes = deltaNet / seconds;

                            var deltaDisk = totalDiskBytes - lastDiskBytes;
                            downloadTask.diskWriteSpeedBytes = deltaDisk / seconds;

                            downloadTask.downloadedBytes = totalDiskBytes;

                            long currentPercentProgress = 0;
                            if (totalSize > 0)
                            {
                                currentPercentProgress = totalDiskBytes / totalSize * 100;
                            }

                            downloadTask.progress = currentPercentProgress;

                            downloadTask.elapsed = totalStopwatch.Elapsed;

                            if (totalSize > 0)
                            {
                                if (downloadTask.downloadSpeedBytes > 0)
                                {
                                    var remaining = (totalSize - totalDiskBytes) / downloadTask.downloadSpeedBytes;
                                    downloadTask.eta = remaining < TimeSpan.MaxValue.TotalSeconds ?
                                        TimeSpan.FromSeconds(remaining) :
                                        TimeSpan.MaxValue;
                                }
                                else
                                {
                                    downloadTask.eta = TimeSpan.MaxValue;
                                }
                            }
                        }

                        lastNetWorkBytes = totalNetWorkBytes;
                        lastDiskBytes = totalDiskBytes;
                        speedStopwatch.Restart();
                    }
                }
            }

            downloadTask.diskWriteSpeedBytes = 0;
            downloadTask.downloadSpeedBytes = 0;

            downloadTask.gracefulCts.Token.ThrowIfCancellationRequested();

            DoFinalStep(tempPath, finalPath);

            try
            {
                if (Directory.Exists(tempDir))
                {
                    Directory.Delete(tempDir, true);
                }
            }
            catch
            {
            }

            downloadTask.downloadedBytes = totalDiskBytes;
            long newCurrentPercentProgress = 0;
            if (downloadTask.downloadSizeBytes > 0)
            {
                newCurrentPercentProgress = totalDiskBytes / totalSize * 100;
            }

            downloadTask.progress = newCurrentPercentProgress;
            downloadTask.elapsed = totalStopwatch.Elapsed;
            downloadTask.status = UnifiedDownloadStatus.Completed;
            DateTimeOffset now = DateTime.UtcNow;
            downloadTask.completedTime = now.ToUnixTimeSeconds();
        }

        public async Task DownloadOtherThings(UnifiedDownload downloadTask)
        {
            var gameID = downloadTask.gameID;
            var wantedUnifiedTask = downloadTask;
            var forcefulInstallerCTS = wantedUnifiedTask.forcefulCts;
            var gracefulInstallerCTS = wantedUnifiedTask.gracefulCts;
            await WaitUntilLegendaryCloses();
            var installCommand = new List<string>();
            var settings = LegendaryLibrary.GetSettings();
            var matchingPluginTask = LegendaryLibrary.Instance.pluginDownloadData.downloads.FirstOrDefault(t => t.gameID == gameID);

            var downloadProperties = matchingPluginTask.downloadProperties;
            var gameTitle = wantedUnifiedTask.name;

            var cachedDownloadSizeNumber = wantedUnifiedTask.downloadSizeBytes;
            double newDownloadSizeNumber = 0;
            double downloadCache = 0;
            if (gameID == "eos-overlay")
            {
                var fullInstallPath = Path.Combine(downloadProperties.installPath, ".eos-overlay");
                if (downloadProperties.downloadAction != DownloadAction.Install)
                {
                    fullInstallPath = downloadProperties.installPath;
                }

                wantedUnifiedTask.fullInstallPath = fullInstallPath;
                installCommand = new List<string> { "-y", "eos-overlay" };
                if (downloadProperties.downloadAction == DownloadAction.Update)
                {
                    installCommand.Add("update");
                }
                else
                {
                    installCommand.AddRange(new[] { "install", "--path", fullInstallPath });
                }
            }
            else
            {
                installCommand = new List<string> { "-y", "install", gameID };
                if (downloadProperties.installPath != "")
                {
                    installCommand.AddRange(new[] { "--base-path", downloadProperties.installPath });
                }

                if (settings.PreferredCDN != "")
                {
                    installCommand.AddRange(new[] { "--preferred-cdn", settings.PreferredCDN });
                }

                if (settings.NoHttps)
                {
                    installCommand.Add("--no-https");
                }

                if (downloadProperties.maxWorkers != 0)
                {
                    installCommand.AddRange(new[] { "--max-workers", downloadProperties.maxWorkers.ToString() });
                }

                if (downloadProperties.maxSharedMemory != 0)
                {
                    installCommand.AddRange(new[] { "--max-shared-memory", downloadProperties.maxSharedMemory.ToString() });
                }

                if (downloadProperties.enableReordering)
                {
                    installCommand.Add("--enable-reordering");
                }

                if (downloadProperties.ignoreFreeSpace)
                {
                    installCommand.Add("--ignore-free-space");
                }

                if (settings.ConnectionTimeout != 0)
                {
                    installCommand.AddRange(new[] { "--dl-timeout", settings.ConnectionTimeout.ToString() });
                }

                if (downloadProperties.downloadAction == DownloadAction.Repair)
                {
                    installCommand.Add("--repair");
                }

                if (downloadProperties.downloadAction == DownloadAction.Update)
                {
                    installCommand.Add("--update-only");
                }

                if (downloadProperties.extraContent != null)
                {
                    if (downloadProperties.extraContent.Count > 0)
                    {
                        foreach (var singleSelectedContent in downloadProperties.extraContent)
                        {
                            installCommand.Add("--install-tag=" + singleSelectedContent);
                        }

                        if (downloadProperties.downloadAction != DownloadAction.Install)
                        {
                            installCommand.Add("--reset-sdl");
                        }
                    }
                }
                else
                {
                    installCommand.Add("--skip-sdl");
                }

                installCommand.Add("--skip-dlcs");
            }

            try
            {
                var errorDisplayed = false;
                var successDisplayed = false;
                var loginErrorDisplayed = false;
                var memoryErrorMessage = "";
                var permissionErrorDisplayed = false;
                var diskSpaceErrorDisplayed = false;
                var cmd = Cli.Wrap(LegendaryLauncher.ClientExecPath)
                             .WithEnvironmentVariables(LegendaryLauncher.GetDefaultEnvironmentVariables())
                             .WithArguments(installCommand)
                             .AddCommandToLog()
                             .WithValidation(CommandResultValidation.None);
                await foreach (var cmdEvent in cmd.ListenAsync(Encoding.Default, Encoding.Default, forcefulInstallerCTS.Token,
                                   gracefulInstallerCTS.Token))
                {
                    switch (cmdEvent)
                    {
                        case StartedCommandEvent started:
                            wantedUnifiedTask.status = UnifiedDownloadStatus.Running;
                            break;
                        case StandardOutputCommandEvent stdOut:
                            if (downloadProperties.downloadAction == DownloadAction.Repair)
                            {
                                var verificationProgressMatch = Regex.Match(stdOut.Text, @"Verification progress:.*\((\d.*%)");
                                if (verificationProgressMatch.Length >= 2)
                                {
                                    var progress = CommonHelpers.ToDouble(verificationProgressMatch.Groups[1].Value.Replace("%", ""));
                                    wantedUnifiedTask.progress = progress;
                                }

                                var verificationFileProgressMatch = Regex.Match(stdOut.Text,
                                    @"Verifying large file \""(.*)""\: (\d.*%) \((\d+\.\d+)\/(\d+\.\d+) (\wiB)");
                                if (verificationFileProgressMatch.Length >= 2)
                                {
                                    var fileName = verificationFileProgressMatch.Groups[1].Value;
                                    var largeProgressPercent = verificationFileProgressMatch.Groups[2].Value;
                                    var readSize = CommonHelpers.FormatSize(
                                        CommonHelpers.ToDouble(verificationFileProgressMatch.Groups[3].Value),
                                        verificationFileProgressMatch.Groups[5].Value);
                                    var fullSize = CommonHelpers.FormatSize(
                                        CommonHelpers.ToDouble(verificationFileProgressMatch.Groups[4].Value),
                                        verificationFileProgressMatch.Groups[5].Value);
                                    wantedUnifiedTask.activity = LocalizationManager.Instance.GetString(LOC.CommonVerifyingLargeFile,
                                        new Dictionary<string, IFluentType>
                                        {
                                            ["fileName"] = (FluentString)fileName,
                                            ["progress"] = (FluentString)$"{largeProgressPercent} ({readSize}/{fullSize})"
                                        });
                                }
                                else if (stdOut.Text.Contains("Verification"))
                                {
                                    wantedUnifiedTask.activity = LocalizationManager.Instance.GetString(LOC.CommonVerifying);
                                }
                            }

                            break;
                        case StandardErrorCommandEvent stdErr:
                            var downloadSizeMatch = Regex.Match(stdErr.Text, @"Download size: (\S+) (\wiB)");
                            if (downloadSizeMatch.Length >= 2)
                            {
                                newDownloadSizeNumber = CommonHelpers.ToBytes(CommonHelpers.ToDouble(downloadSizeMatch.Groups[1].Value),
                                    downloadSizeMatch.Groups[2].Value);
                                if (newDownloadSizeNumber > cachedDownloadSizeNumber)
                                {
                                    wantedUnifiedTask.downloadSizeBytes = newDownloadSizeNumber;
                                    cachedDownloadSizeNumber = newDownloadSizeNumber;
                                }

                                downloadCache = cachedDownloadSizeNumber - newDownloadSizeNumber;
                            }

                            var installSizeMatch = Regex.Match(stdErr.Text, @"Install size: (\S+) (\wiB)");
                            if (installSizeMatch.Length >= 2)
                            {
                                var installSizeNumber = CommonHelpers.ToBytes(CommonHelpers.ToDouble(installSizeMatch.Groups[1].Value),
                                    installSizeMatch.Groups[2].Value);
                                wantedUnifiedTask.installSizeBytes = installSizeNumber;
                            }

                            var fullInstallPathMatch = Regex.Match(stdErr.Text, @"Install path: (\S+)");
                            if (fullInstallPathMatch.Length >= 2)
                            {
                                wantedUnifiedTask.fullInstallPath = fullInstallPathMatch.Groups[1].Value;
                            }

                            var progressMatch = Regex.Match(stdErr.Text, @"Progress: (\d.*%)");
                            if (progressMatch.Length >= 2)
                            {
                                if (downloadProperties.downloadAction != DownloadAction.Update)
                                {
                                    wantedUnifiedTask.activity =
                                        LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteDownloadingLabel);
                                }
                                else
                                {
                                    wantedUnifiedTask.activity = LocalizationManager.Instance.GetString(LOC.CommonDownloadingUpdate);
                                }
                            }

                            var elapsedMatch = Regex.Match(stdErr.Text, @"Running for (\d\d:\d\d:\d\d)");
                            if (elapsedMatch.Length >= 2)
                            {
                                wantedUnifiedTask.elapsed = TimeSpan.Parse(elapsedMatch.Groups[1].Value);
                            }

                            var ETAMatch = Regex.Match(stdErr.Text, @"ETA: (\d\d:\d\d:\d\d)");
                            if (ETAMatch.Length >= 2)
                            {
                                wantedUnifiedTask.eta = TimeSpan.Parse(ETAMatch.Groups[1].Value);
                            }

                            var downloadedMatch = Regex.Match(stdErr.Text, @"Downloaded: (\S+) (\wiB)");
                            if (downloadedMatch.Length >= 2)
                            {
                                var downloadedNumber = CommonHelpers.ToBytes(CommonHelpers.ToDouble(downloadedMatch.Groups[1].Value),
                                    downloadedMatch.Groups[2].Value);
                                var totalDownloadedNumber = downloadedNumber + downloadCache;
                                wantedUnifiedTask.downloadedBytes = totalDownloadedNumber;
                                var newProgress = totalDownloadedNumber / wantedUnifiedTask.downloadSizeBytes * 100;
                                wantedUnifiedTask.progress = newProgress;

                                if (totalDownloadedNumber == wantedUnifiedTask.downloadSizeBytes)
                                {
                                    switch (downloadProperties.downloadAction)
                                    {
                                        case DownloadAction.Install:
                                            wantedUnifiedTask.activity =
                                                LocalizationManager.Instance.GetString(LOC.CommonFinishingInstallation);
                                            break;
                                        case DownloadAction.Update:
                                            wantedUnifiedTask.activity = LocalizationManager.Instance.GetString(LOC.CommonFinishingUpdate);
                                            break;
                                        case DownloadAction.Repair:
                                            wantedUnifiedTask.activity = LocalizationManager.Instance.GetString(LOC.CommonFinishingRepair);
                                            break;
                                    }
                                }
                            }

                            var downloadSpeedMatch = Regex.Match(stdErr.Text, @"Download\t- (\S+) (\wiB)");
                            if (downloadSpeedMatch.Length >= 2)
                            {
                                wantedUnifiedTask.downloadSpeedBytes = CommonHelpers.ToBytes(
                                    CommonHelpers.ToDouble(downloadSpeedMatch.Groups[1].Value), downloadSpeedMatch.Groups[2].Value);
                            }

                            var diskSpeedMatch = Regex.Match(stdErr.Text, @"Disk\t- (\S+) (\wiB)");
                            if (diskSpeedMatch.Length >= 2)
                            {
                                wantedUnifiedTask.diskWriteSpeedBytes =
                                    CommonHelpers.ToBytes(CommonHelpers.ToDouble(diskSpeedMatch.Groups[1].Value),
                                        diskSpeedMatch.Groups[2].Value);
                            }

                            var errorMessage = stdErr.Text;
                            if (errorMessage.Contains("finished") || errorMessage.Contains("Finished") ||
                                errorMessage.Contains("already up to date"))
                            {
                                successDisplayed = true;
                            }
                            else if (errorMessage.Contains("WARNING") && !errorMessage.Contains("exit requested") &&
                                     !errorMessage.Contains("PermissionError"))
                            {
                                logger.Warn($"[Legendary] {errorMessage}");
                            }
                            else if (errorMessage.Contains("ERROR") || errorMessage.Contains("CRITICAL") ||
                                     errorMessage.Contains("Error") || errorMessage.Contains("Failure"))
                            {
                                logger.Error($"[Legendary] {errorMessage}");
                                if (errorMessage.Contains("Failed to establish a new connection")
                                    || errorMessage.Contains("Log in failed")
                                    || errorMessage.Contains("Login failed")
                                    || errorMessage.Contains("No saved credentials"))
                                {
                                    loginErrorDisplayed = true;
                                }
                                else if (errorMessage.Contains("MemoryError"))
                                {
                                    memoryErrorMessage = errorMessage;
                                }
                                else if (errorMessage.Contains("PermissionError"))
                                {
                                    permissionErrorDisplayed = true;
                                }
                                else if (errorMessage.Contains("Not enough available disk space"))
                                {
                                    diskSpaceErrorDisplayed = true;
                                }

                                if (!errorMessage.Contains("old manifest") && !errorMessage.Contains("EGL ProgramData"))
                                {
                                    errorDisplayed = true;
                                }
                            }

                            break;
                        case ExitedCommandEvent exited:
                            if ((!successDisplayed && errorDisplayed) || exited.ExitCode != 0)
                            {
                                if (loginErrorDisplayed)
                                {
                                    playniteAPI.Dialogs.ShowErrorMessage(LocalizationManager.Instance.GetString(
                                        LOC.ThirdPartyPlayniteGameInstallError,
                                        new Dictionary<string, IFluentType>
                                        {
                                            ["var0"] = (FluentString)LocalizationManager.Instance.GetString(
                                                LOC.ThirdPartyPlayniteLoginRequired)
                                        }));
                                }
                                else if (memoryErrorMessage != "")
                                {
                                    var memoryErrorMatch = Regex.Match(memoryErrorMessage,
                                        @"MemoryError: Current shared memory cache is smaller than required: (\S+) MiB < (\S+) MiB");
                                    var gameErrorFluentArgs = new Dictionary<string, IFluentType>
                                    {
                                        ["var0"] = (FluentString)LocalizationManager.Instance.GetString(LOC.LegendaryMemoryError,
                                            new Dictionary<string, IFluentType>
                                            {
                                                ["currentMemory"] = (FluentString)$"{memoryErrorMatch.Groups[1]} MB",
                                                ["requiredMemory"] = (FluentString)$"{memoryErrorMatch.Groups[2]} MB"
                                            })
                                    };
                                    playniteAPI.Dialogs.ShowErrorMessage(
                                        LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteGameInstallError,
                                            gameErrorFluentArgs));
                                }
                                else if (permissionErrorDisplayed)
                                {
                                    playniteAPI.Dialogs.ShowErrorMessage(LocalizationManager.Instance.GetString(
                                        LOC.ThirdPartyPlayniteGameInstallError,
                                        new Dictionary<string, IFluentType>
                                        {
                                            ["var0"] = (FluentString)LocalizationManager.Instance.GetString(LOC.CommonPermissionError)
                                        }));
                                }
                                else if (diskSpaceErrorDisplayed)
                                {
                                    playniteAPI.Dialogs.ShowErrorMessage(LocalizationManager.Instance.GetString(
                                        LOC.ThirdPartyPlayniteGameInstallError,
                                        new Dictionary<string, IFluentType>
                                            { ["var0"] = (FluentString)LocalizationManager.Instance.GetString(LOC.CommonNotEnoughSpace) }));
                                }
                                else
                                {
                                    playniteAPI.Dialogs.ShowErrorMessage(LocalizationManager.Instance.GetString(
                                        LOC.ThirdPartyPlayniteGameInstallError,
                                        new Dictionary<string, IFluentType>
                                            { ["var0"] = (FluentString)LocalizationManager.Instance.GetString(LOC.CommonCheckLog) }));
                                }

                                wantedUnifiedTask.status = UnifiedDownloadStatus.Error;
                            }
                            else
                            {
                                var installedAppList = LegendaryLauncher.GetInstalledAppList();
                                if (installedAppList != null)
                                {
                                    if (installedAppList.ContainsKey(gameID))
                                    {
                                        var installedGameInfo = installedAppList[gameID];
                                        var game = new Game();
                                        if (!installedGameInfo.Is_dlc || !installedGameInfo.Executable.IsNullOrEmpty())
                                        {
                                            game = playniteAPI.Database.Games.FirstOrDefault(item =>
                                                item.PluginId == LegendaryLibrary.Instance.Id && item.GameId == gameID);
                                            game.InstallDirectory = installedGameInfo.Install_path;
                                            game.Version = installedGameInfo.Version;
                                            game.InstallSize = (ulong?)installedGameInfo.Install_size;
                                            game.IsInstalled = true;
                                            var playtimeSyncEnabled = false;
                                            if (downloadProperties.downloadAction == DownloadAction.Repair)
                                            {
                                                if (playniteAPI.ApplicationSettings.PlaytimeImportMode != PlaytimeImportMode.Never)
                                                {
                                                    playtimeSyncEnabled = LegendaryLibrary.GetSettings().SyncPlaytime;
                                                    var gameSettings = LegendaryGameSettingsView.LoadGameSettings(game.GameId);
                                                    if (gameSettings?.AutoSyncPlaytime != null)
                                                    {
                                                        playtimeSyncEnabled = (bool)gameSettings.AutoSyncPlaytime;
                                                    }
                                                }

                                                if (playtimeSyncEnabled)
                                                {
                                                    var accountApi = new EpicAccountClient(playniteAPI);
                                                    var playtimeItems = await accountApi.GetPlaytimeItems();
                                                    var playtimeItem = playtimeItems?.FirstOrDefault(x => x.artifactId == gameID);
                                                    if (playtimeItem != null)
                                                    {
                                                        game.Playtime = playtimeItem.totalTime;
                                                    }
                                                }
                                            }

                                            // Some games need specific key in registry, otherwise they can't launch
                                            try
                                            {
                                                using (var regKey =
                                                       Registry.ClassesRoot.OpenSubKey("com.epicgames.launcher", false))
                                                {
                                                    if (regKey == null)
                                                    {
                                                        Registry.CurrentUser.CreateSubKey(
                                                            @"Software\Classes\com.epicgames.launcher");
                                                    }
                                                }
                                            }
                                            catch (Exception ex)
                                            {
                                                logger.Error($"Failed to create registry key for {gameTitle}. Error: {ex.Message}");
                                            }

                                            if (downloadProperties.installPrerequisites)
                                            {
                                                if (installedGameInfo.Prereq_info != null)
                                                {
                                                    var gameSettings = new GameSettings
                                                    {
                                                        InstallPrerequisites = true
                                                    };
                                                    var commonHelpers = LegendaryLibrary.Instance.commonHelpers;
                                                    commonHelpers.SaveJsonSettingsToFile(gameSettings, "GamesSettings", gameID, true);
                                                }
                                            }

                                            playniteAPI.Database.Games.Update(game);
                                        }
                                    }
                                }

                                wantedUnifiedTask.status = UnifiedDownloadStatus.Completed;
                                wantedUnifiedTask.progress = 100;
                                DateTimeOffset now = DateTime.UtcNow;
                                wantedUnifiedTask.completedTime = now.ToUnixTimeSeconds();
                            }

                            gracefulInstallerCTS?.Dispose();
                            forcefulInstallerCTS?.Dispose();
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                if (ex is OperationCanceledException && (downloadTask.status == UnifiedDownloadStatus.Canceled ||
                                                         downloadTask.status == UnifiedDownloadStatus.Paused))
                {
                    if (downloadTask.status == UnifiedDownloadStatus.Canceled)
                    {
                        await OnCancelDownload(downloadTask);
                    }
                }
                else
                {
                    logger.Debug($"An error occured during downloading {downloadTask.name}: {ex.Message}");
                    downloadTask.status = UnifiedDownloadStatus.Error;
                }
            }
        }


        public async Task OnCancelDownload(UnifiedDownload downloadTask)
        {
            var gameID = downloadTask.gameID;
            await WaitUntilLegendaryCloses();
            var matchingPluginTask = LegendaryLibrary.Instance.pluginDownloadData.downloads.FirstOrDefault(t => t.gameID == gameID);
            const int maxRetries = 5;
            var delayMs = 100;
            var resumeFile = Path.Combine(LegendaryLauncher.ConfigPath, "tmp", gameID + ".resume");
            var repairFile = Path.Combine(LegendaryLauncher.ConfigPath, "tmp", gameID + ".repair");
            var tempDir = "";
            if (downloadTask.fullInstallPath != null)
            {
                tempDir = Path.Combine(downloadTask.fullInstallPath, ".Downloader_temp");
            }
            if (!Directory.Exists(tempDir))
            {
                var tempFolderName = $"{downloadTask.gameID}_PlayniteLegendaryPlugin";
                tempDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "temp", tempFolderName);
            }

            for (var i = 0; i < maxRetries; i++)
            {
                try
                {
                    if (Directory.Exists(tempDir))
                    {
                        Directory.Delete(tempDir, true);
                    }

                    if (File.Exists(resumeFile))
                    {
                        File.Delete(resumeFile);
                    }

                    if (File.Exists(repairFile))
                    {
                        File.Delete(repairFile);
                    }

                    if (downloadTask.fullInstallPath != null &&
                        matchingPluginTask.downloadProperties.downloadAction == DownloadAction.Install)
                    {
                        if (Directory.Exists(downloadTask.fullInstallPath))
                        {
                            Directory.Delete(downloadTask.fullInstallPath, true);
                        }
                    }
                }
                catch (Exception rex)
                {
                    if (i < maxRetries - 1)
                    {
                        await Task.Delay(delayMs);
                        delayMs *= 2;
                    }
                    else
                    {
                        logger.Warn(rex, "Can't cleanup after cancellation. Please try removing files manually.");
                        break;
                    }
                }
            }
        }

        public Task OnRemoveDownloadEntry(UnifiedDownload downloadTask)
        {
            var matchingPluginTask =
                LegendaryLibrary.Instance.pluginDownloadData.downloads.FirstOrDefault(t => t.gameID == downloadTask.gameID);
            if (matchingPluginTask != null)
            {
                LegendaryLibrary.Instance.pluginDownloadData.downloads.Remove(matchingPluginTask);
                LegendaryLibrary.Instance.SaveDownloadData();
            }

            return Task.CompletedTask;
        }

        public void OpenDownloadPropertiesWindow(UnifiedDownload selectedEntry)
        {
            var window = playniteAPI.Dialogs.CreateWindow(new WindowCreationOptions
            {
                ShowMaximizeButton = false
            });
            var matchingPluginTask =
                LegendaryLibrary.Instance.pluginDownloadData.downloads.FirstOrDefault(t => t.gameID == selectedEntry.gameID);
            if (matchingPluginTask != null)
            {
                window.Title = selectedEntry.name + " — " + LocalizationManager.Instance.GetString(LOC.CommonDownloadProperties);
                window.DataContext = matchingPluginTask;
                window.Content = new LegendaryDownloadProperties();
                window.Owner = playniteAPI.Dialogs.GetCurrentAppWindow();
                window.SizeToContent = SizeToContent.WidthAndHeight;
                window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                window.ShowDialog();
            }
        }
    }
}