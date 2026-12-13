using CliWrap;
using CliWrap.Buffered;
using CommonPlugin;
using LegendaryLibraryNS.Models;
using Linguini.Shared.Types.Bundle;
using Microsoft.Win32;
using Playnite.Commands;
using Playnite.Common;
using Playnite.SDK;
using Playnite.SDK.Data;
using SIL.Secrets;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;

namespace LegendaryLibraryNS
{
    public class LegendaryLauncher
    {
        private static readonly RetryHandler retryHandler = new RetryHandler(new HttpClientHandler());
        public static readonly HttpClient httpClient = new HttpClient(retryHandler);

        public static string userAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/108.0.0.0 Safari/537.36 Vivaldi/5.5.2805.50";

        static LegendaryLauncher()
        {
            httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", userAgent);
        }

        public static Dictionary<int, string> UpdateSources
        {
            get
            {
                var LauncherUpdateSources = new Dictionary<int, string>();
                var result = "";
                try
                {
                    var thisAssembly = Assembly.GetExecutingAssembly();
                    using var launcherUpdateSourceFile =
                        thisAssembly.GetManifestResourceStream($"{typeof(LegendaryLibrary).Namespace}.LauncherUpdateSource.json");
                    using var reader = new StreamReader(launcherUpdateSourceFile);
                    result = reader.ReadToEnd();
                }
                catch (Exception ex)
                {
                    var logger = LogManager.GetLogger();
                    logger.Error(ex, "An error occured during loading launcher update sources");
                }

                if (!result.IsNullOrWhiteSpace() && Serialization.TryFromJson(result, out List<string> savedRepoList))
                {
                    LauncherUpdateSources = savedRepoList.Select((value, index) => new { index, value })
                                                         .ToDictionary(x => x.index, x => x.value);
                }

                return LauncherUpdateSources;
            }
        }

        public static string ConfigPath
        {
            get
            {
                var pluginDataPath = LegendaryLibrary.Instance.GetPluginUserDataPath();
                var savedSettings = LegendaryLibrary.GetSettings();
                var logger = LogManager.GetLogger();
                if (savedSettings != null)
                {
                    var savedConfigPath = savedSettings.LauncherConfigPath;
                    if (!savedConfigPath.IsNullOrWhiteSpace())
                    {
                        var playniteDirectoryVariable = ExpandableVariables.PlayniteDirectory;
                        if (savedConfigPath.Contains(playniteDirectoryVariable))
                        {
                            var playniteAPI = API.Instance;
                            savedConfigPath = savedConfigPath.Replace(playniteDirectoryVariable, playniteAPI.Paths.ApplicationPath);
                        }
                        var pluginDataDirVariable = "{PluginDataDir}";
                        if (savedConfigPath.Contains(pluginDataDirVariable))
                        {
                            savedConfigPath = savedConfigPath.Replace(pluginDataDirVariable, pluginDataPath);
                        }
                        try
                        {
                            Directory.CreateDirectory(savedConfigPath);
                            return savedConfigPath;
                        }
                        catch (Exception ex)
                        {
                            logger.Warn(ex, $"Invalid config path at settings: {savedConfigPath}");
                        }
                    }
                }
                var defaultConfigPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "legendary");
                var configPath = "";
                var envLegendaryConfigPath = Environment.GetEnvironmentVariable("LEGENDARY_CONFIG_PATH");
                if (!envLegendaryConfigPath.IsNullOrWhiteSpace())
                {
                    try
                    {
                        Directory.CreateDirectory(envLegendaryConfigPath);
                        configPath = envLegendaryConfigPath;
                    }
                    catch (Exception ex)
                    {
                        logger.Warn(ex, $"Invalid path in LEGENDARY_CONFIG_PATH variable: {envLegendaryConfigPath}");
                    }
                }
                if (configPath.IsNullOrWhiteSpace())
                {
                    var configPaths = new List<string>
                    {
                        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "heroic",
                        "legendaryConfig", "legendary"),
                        defaultConfigPath
                    };
                    if (!string.IsNullOrWhiteSpace(LauncherPath))
                    {
                        configPaths.Add(Path.Combine(Path.GetDirectoryName(LauncherPath), "legendaryConfig"));
                    }
                    var loginConfigPath = "";
                    DateTime installedlastWrite = DateTime.MinValue;
                    DateTime loginLastWrite = DateTime.MinValue;

                    foreach (var singleConfigPath in configPaths)
                    {
                        var installedFile = Path.Combine(singleConfigPath, "installed.json");
                        var loginFile = Path.Combine(singleConfigPath, "current_user.json");
                        var secondLoginFile = Path.Combine(singleConfigPath, "user.json");

                        var installedFileInfo = new FileInfo(installedFile);
                        if (installedFileInfo.Exists && installedFileInfo.LastWriteTime > installedlastWrite && installedFileInfo.Length > 2)
                        {
                            installedlastWrite = installedFileInfo.LastWriteTime;
                            configPath = singleConfigPath;
                        }
                        else
                        {
                            var loginFileInfo = new FileInfo(loginFile);
                            var secondLoginFileInfo = new FileInfo(secondLoginFile);
                            if (loginFileInfo.Exists && loginFileInfo.LastWriteTime > loginLastWrite && loginFileInfo.Length > 2)
                            {
                                loginLastWrite = loginFileInfo.LastWriteTime;
                                loginConfigPath = singleConfigPath;
                            }
                            if (secondLoginFileInfo.Exists && secondLoginFileInfo.LastWriteTime > loginLastWrite && secondLoginFileInfo.Length > 2)
                            {
                                loginLastWrite = secondLoginFileInfo.LastWriteTime;
                                loginConfigPath = singleConfigPath;
                            }
                        }
                    }
                    if (configPath.IsNullOrWhiteSpace())
                    {
                        configPath = loginConfigPath;
                    }
                    if (configPath.IsNullOrWhiteSpace())
                    {
                        var playniteAPI = API.Instance;
                        if (playniteAPI.ApplicationInfo.IsPortable)
                        {
                            configPaths.Add(Path.Combine(Path.GetDirectoryName(LauncherPath), "legendaryConfig"));
                        }
                    }
                }
                return configPath;
            }
        }

        public static string ClientExecPath
        {
            get
            {
                var path = LauncherPath;
                return string.IsNullOrEmpty(path) ? string.Empty : path;
            }
        }

        public static string HeroicLegendaryPath
        {
            get
            {
                var heroicPath = Path.GetDirectoryName(Programs.GetUnistallProgramsList()
                                                               .FirstOrDefault(p => p.DisplayName?.StartsWith("Heroic") == true
                                                                                    && p.Publisher == "Heroic Games Launcher")
                                                              ?.DisplayIcon.Split(',')[0]);
                if (heroicPath.IsNullOrEmpty())
                {
                    heroicPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        @"Programs\heroic");
                }

                var heroicResourcesBasePath = Path.Combine(@$"{heroicPath}\resources\app.asar.unpacked\build\bin");
                var path = Path.Combine(heroicResourcesBasePath, @"win32\");
                if (!Directory.Exists(path))
                {
                    path = Path.Combine(heroicResourcesBasePath, @"x64\win32\");
                }

                return path;
            }
        }

        public static string LauncherPath
        {
            get
            {
                string[] validLegendaryBinaries = { "legendary_windows_x86_64.exe", "legendary_windows_x64.exe", "legendary.exe" };
                var launcherPath = "";
                var envPath = Environment.GetEnvironmentVariable("PATH")?
                                         .Split(new[] { Path.PathSeparator }, StringSplitOptions.RemoveEmptyEntries)
                                         .Where(p => p.IndexOfAny(Path.GetInvalidPathChars()) < 0)
                                         .SelectMany(pathEntry =>
                                              validLegendaryBinaries.Select(legendaryBinary =>
                                                  Path.Combine(pathEntry.Trim(), legendaryBinary)))
                                         .FirstOrDefault(File.Exists);
                if (!string.IsNullOrWhiteSpace(envPath))
                {
                    launcherPath = envPath;
                }
                else
                {
                    var launcherMatches = validLegendaryBinaries
                                         .Select(legendaryBinary => Path.Combine(HeroicLegendaryPath, legendaryBinary))
                                         .Where(File.Exists);
                    if (launcherMatches.Count() == 0)
                    {
                        var pf64 = Environment.GetEnvironmentVariable("ProgramW6432");
                        if (string.IsNullOrEmpty(pf64))
                        {
                            pf64 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                        }

                        var launcherBasePath = Path.Combine(pf64, "Legendary");
                        launcherMatches = validLegendaryBinaries.Select(legendaryBinary => Path.Combine(launcherBasePath, legendaryBinary))
                                                                .Where(File.Exists);
                        if (launcherMatches.Count() == 0)
                        {
                            var playniteAPI = API.Instance;
                            launcherBasePath = Path.Combine(playniteAPI.Paths.ApplicationPath, "Legendary");
                            launcherMatches = validLegendaryBinaries
                                             .Select(legendaryBinary => Path.Combine(launcherBasePath, legendaryBinary))
                                             .Where(File.Exists);
                        }
                    }

                    if (launcherMatches.Count() > 0)
                    {
                        launcherPath = launcherMatches.First();
                    }
                }

                var savedSettings = LegendaryLibrary.GetSettings();
                if (savedSettings != null)
                {
                    var savedLauncherPath = savedSettings.SelectedFullLauncherPath;
                    var playniteDirectoryVariable = ExpandableVariables.PlayniteDirectory;
                    if (savedLauncherPath != "")
                    {
                        if (savedLauncherPath.Contains(playniteDirectoryVariable))
                        {
                            var playniteAPI = API.Instance;
                            savedLauncherPath = savedLauncherPath.Replace(playniteDirectoryVariable, playniteAPI.Paths.ApplicationPath);
                        }

                        if (File.Exists(savedLauncherPath))
                        {
                            launcherPath = savedLauncherPath;
                        }
                    }
                }

                if (!File.Exists(launcherPath))
                {
                    launcherPath = "";
                }

                return launcherPath;
            }
        }

        public static bool IsInstalled
        {
            get
            {
                var path = LauncherPath;
                return !string.IsNullOrEmpty(path) && File.Exists(path);
            }
        }

        public static string GamesInstallationPath
        {
            get
            {
                var installPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Games");
                var playniteAPI = API.Instance;
                if (playniteAPI.ApplicationInfo.IsPortable)
                {
                    var playniteDirectoryVariable = ExpandableVariables.PlayniteDirectory;
                    installPath = Path.Combine(playniteDirectoryVariable, "Games");
                }

                var savedSettings = LegendaryLibrary.GetSettings();
                if (savedSettings != null)
                {
                    var savedGamesInstallationPath = savedSettings.GamesInstallationPath;
                    if (savedGamesInstallationPath != "")
                    {
                        installPath = savedGamesInstallationPath;
                    }
                }

                return installPath;
            }
        }

        public static bool IsEOSOverlayInstalled
        {
            get
            {
                var installed = false;
                var overlayInfoFile = Path.Combine(ConfigPath, "overlay_install.json");
                if (File.Exists(overlayInfoFile))
                {
                    installed = true;
                }

                return installed;
            }
        }

        public static bool IsEOSOverlayEnabled
        {
            get
            {
                var enabled = false;
                var key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Epic Games\EOS");
                if (key?.GetValueNames().Contains("OverlayPath") == true)
                {
                    enabled = true;
                }

                return enabled;
            }
        }

        public static string Icon =>
            Path.Combine(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location), @"Resources\legendary_icon.ico");

        public static void StartClient()
        {
            if (!ClientExecPath.IsNullOrEmpty())
            {
                var cmd = new ProcessStartInfo
                {
                    FileName = "cmd",
                    Arguments = $"/K \"{ClientExecPath}\" -h"
                };
                ProcessStarterExtensions.StartProcess(cmd, GetDefaultEnvironmentVariables());
            }
        }

        public static Dictionary<string, Installed> GetInstalledAppList()
        {
            var installListPath = Path.Combine(ConfigPath, "installed.json");
            var list = new Dictionary<string, Installed>();
            if (File.Exists(installListPath))
            {
                var content = FileSystem.ReadFileAsStringSafe(installListPath);
                if (!content.IsNullOrWhiteSpace() && Serialization.TryFromJson(content, out Dictionary<string, Installed> nonEmptyList))
                {
                    list = nonEmptyList;
                }
            }

            return list;
        }

        public static string TokensPath => Path.Combine(ConfigPath, "user.json");

        public static string OldPluginEncryptedTokensPath =>
            Path.Combine(LegendaryLibrary.Instance.GetPluginUserDataPath(), "tokens_encrypted.json");

        public static Dictionary<string, string> GetDefaultEnvironmentVariables()
        {
            Dictionary<string, string> envDict = new()
            {
                { "LEGENDARY_CONFIG_PATH", ConfigPath }
            };
            return envDict;
        }

        public static async Task<UpdateInfo> GetUpdateSizes(string gameID)
        {
            var updateInfo = new UpdateInfo();
            var cacheUpdateInfoPath = LegendaryLibrary.Instance.GetCachePath("updateinfocache");
            var cacheUpdateInfoFile = Path.Combine(cacheUpdateInfoPath, gameID + ".json");
            if (File.Exists(cacheUpdateInfoFile))
            {
                if (File.GetLastWriteTime(cacheUpdateInfoFile) < DateTime.Now.AddDays(-7))
                {
                    File.Delete(cacheUpdateInfoFile);
                }
            }

            var correctJson = false;
            if (File.Exists(cacheUpdateInfoFile))
            {
                var content = FileSystem.ReadFileAsStringSafe(cacheUpdateInfoFile);
                if (!content.IsNullOrWhiteSpace() && Serialization.TryFromJson(content, out updateInfo))
                {
                    if (updateInfo != null && updateInfo.Download_size != 0)
                    {
                        correctJson = true;
                    }
                }
            }

            if (!correctJson)
            {
                BufferedCommandResult cmd;
                if (gameID == "eos-overlay")
                {
                    cmd = await Cli.Wrap(ClientExecPath)
                                   .WithArguments(new[] { "eos-overlay", "update" })
                                   .WithEnvironmentVariables(GetDefaultEnvironmentVariables())
                                   .WithStandardInputPipe(PipeSource.FromString("n"))
                                   .AddCommandToLog()
                                   .WithValidation(CommandResultValidation.None)
                                   .ExecuteBufferedAsync();
                }
                else
                {
                    cmd = await Cli.Wrap(ClientExecPath)
                                   .WithArguments(new[] { "update", gameID })
                                   .WithStandardInputPipe(PipeSource.FromString("n"))
                                   .WithEnvironmentVariables(GetDefaultEnvironmentVariables())
                                   .AddCommandToLog()
                                   .WithValidation(CommandResultValidation.None)
                                   .ExecuteBufferedAsync();
                }

                var errorMessage = cmd.StandardError;
                if (errorMessage != "" && !errorMessage.Contains("up to date"))
                {
                    double downloadSizeNumber = 0;
                    double installSizeNumber = 0;
                    var downloadSizeUnit = "B";
                    var installSizeUnit = "B";
                    var lines = errorMessage.Split(new[] { Environment.NewLine }, StringSplitOptions.None);
                    foreach (var line in lines)
                    {
                        var downloadSizeText = "Download size:";
                        if (line.Contains(downloadSizeText))
                        {
                            var downloadSizeSplittedString = line.Substring(line.IndexOf(downloadSizeText) + downloadSizeText.Length)
                                                                 .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                            downloadSizeNumber = CommonHelpers.ToDouble(downloadSizeSplittedString[0]);
                            downloadSizeUnit = downloadSizeSplittedString[1];
                            updateInfo.Download_size = CommonHelpers.ToBytes(downloadSizeNumber, downloadSizeUnit);
                        }

                        var installSizeText = "Install size:";
                        if (line.Contains(installSizeText))
                        {
                            var installSizeSplittedString = line.Substring(line.IndexOf(installSizeText) + installSizeText.Length)
                                                                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                            installSizeNumber = CommonHelpers.ToDouble(installSizeSplittedString[0]);
                            installSizeUnit = installSizeSplittedString[1];
                            updateInfo.Disk_size = CommonHelpers.ToBytes(installSizeNumber, installSizeUnit);
                        }
                    }

                    if (updateInfo.Download_size != 0 && updateInfo.Disk_size != 0)
                    {
                        if (!Directory.Exists(cacheUpdateInfoPath))
                        {
                            Directory.CreateDirectory(cacheUpdateInfoPath);
                        }

                        File.WriteAllText(cacheUpdateInfoFile, Serialization.ToJson(updateInfo));
                    }
                    else
                    {
                        var logger = LogManager.GetLogger();
                        logger.Error("[Legendary]" + errorMessage);
                    }
                }
            }

            return updateInfo;
        }

        public static async Task<LegendaryGameInfo.Manifest> CalculateGameSize(LegendaryGameInfo.Game gameData, List<string> extraContent)
        {
            var gameManifest = await GetGameInfo(gameData);
            var size = new LegendaryGameInfo.Manifest
            {
                Disk_size = 0,
                Download_size = 0
            };
            size.Disk_size = gameManifest.Manifest.Disk_size;
            size.Download_size = gameManifest.Manifest.Download_size;
            if (extraContent.Count > 0)
            {
                size.Disk_size = 0;
                size.Download_size = 0;
                foreach (var tag in extraContent)
                {
                    var tagDo = gameManifest.Manifest.Tag_download_size.FirstOrDefault(t => t.Tag == tag);
                    if (tagDo != null)
                    {
                        size.Download_size += tagDo.Size;
                    }

                    var tagDi = gameManifest.Manifest.Tag_disk_size.FirstOrDefault(t => t.Tag == tag);
                    if (tagDi != null)
                    {
                        size.Disk_size += tagDi.Size;
                    }
                }
            }

            return size;
        }

        public static async Task<LegendaryGameInfo.Manifest> CalculateGameSize(DownloadManagerData.Download installData)
        {
            var gameData = new LegendaryGameInfo.Game
            {
                App_name = installData.gameID,
                Title = installData.name
            };
            var extraContent = installData.downloadProperties.extraContent;
            return await CalculateGameSize(gameData, extraContent);
        }

        public static async Task<LegendaryGameInfo.Rootobject> GetGameInfo(
            LegendaryGameInfo.Game installData, bool skipRefreshing = false, bool silently = false, bool forceRefreshCache = false)
        {
            var gameID = installData.App_name;
            var manifest = new LegendaryGameInfo.Rootobject();
            var playniteAPI = API.Instance;
            var logger = LogManager.GetLogger();
            var cacheInfoPath = LegendaryLibrary.Instance.GetCachePath("infocache");
            var cacheInfoFile = Path.Combine(cacheInfoPath, gameID + ".json");
            if (!Directory.Exists(cacheInfoPath))
            {
                Directory.CreateDirectory(cacheInfoPath);
            }

            var correctJson = false;
            if (File.Exists(cacheInfoFile))
            {
                if (!skipRefreshing)
                {
                    if (File.GetLastWriteTime(cacheInfoFile) < DateTime.Now.AddDays(-7) || forceRefreshCache)
                    {
                        var metadataFile = Path.Combine(ConfigPath, "metadata", gameID + ".json");
                        if (File.Exists(metadataFile))
                        {
                            File.Delete(metadataFile);
                        }

                        File.Delete(cacheInfoFile);
                    }
                }
            }

            if (File.Exists(cacheInfoFile))
            {
                var content = FileSystem.ReadFileAsStringSafe(cacheInfoFile);
                if (!content.IsNullOrWhiteSpace() && Serialization.TryFromJson(content, out manifest))
                {
                    if (manifest is { Manifest: { }, Game: { } })
                    {
                        correctJson = true;
                        manifest.Game.Title = manifest.Game.Title.RemoveTrademarks();
                    }
                }
            }

            if (!correctJson)
            {
                BufferedCommandResult result;
                if (gameID == "eos-overlay")
                {
                    result = await Cli.Wrap(ClientExecPath)
                                      .WithArguments(new[] { "eos-overlay", "install" })
                                      .WithEnvironmentVariables(GetDefaultEnvironmentVariables())
                                      .WithStandardInputPipe(PipeSource.FromString("n"))
                                      .AddCommandToLog()
                                      .WithValidation(CommandResultValidation.None)
                                      .ExecuteBufferedAsync();
                }
                else
                {
                    result = await Cli.Wrap(ClientExecPath)
                                      .WithArguments(new[] { "info", gameID, "--json" })
                                      .WithEnvironmentVariables(GetDefaultEnvironmentVariables())
                                      .AddCommandToLog()
                                      .WithValidation(CommandResultValidation.None)
                                      .ExecuteBufferedAsync();
                }

                var errorMessage = result.StandardError;
                if (result.ExitCode != 0)
                {
                    logger.Error("[Legendary]" + result.StandardError);
                    if (!silently)
                    {
                        if (errorMessage.Contains("Log in failed")
                            || errorMessage.Contains("Login failed")
                            || errorMessage.Contains("No saved credentials")
                            || errorMessage.Contains("Unauthorized"))
                        {
                            playniteAPI.Dialogs.ShowErrorMessage(
                                LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteMetadataDownloadError,
                                    new Dictionary<string, IFluentType>
                                    {
                                        ["var0"] = (FluentString)LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteLoginRequired)
                                    }), installData.Title);
                        }
                        else
                        {
                            playniteAPI.Dialogs.ShowErrorMessage(
                                LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteMetadataDownloadError,
                                    new Dictionary<string, IFluentType>
                                        { ["var0"] = (FluentString)LocalizationManager.Instance.GetString(LOC.CommonCheckLog) }),
                                installData.Title);
                        }
                    }

                    manifest.errorDisplayed = true;
                }
                else if (gameID == "eos-overlay")
                {
                    manifest.Game = new LegendaryGameInfo.Game
                    {
                        App_name = gameID,
                        Title = LocalizationManager.Instance.GetString(LOC.CommonOverlay,
                            new Dictionary<string, IFluentType> { ["overlayName"] = (FluentString)"EOS" })
                    };
                    manifest.Manifest = new LegendaryGameInfo.Manifest();
                    var lines = result.StandardError.Split(new[] { Environment.NewLine }, StringSplitOptions.None);
                    foreach (var line in lines)
                    {
                        var downloadSizeText = "Download size:";
                        if (line.Contains(downloadSizeText))
                        {
                            var downloadSizeSplittedString = line.Substring(line.IndexOf(downloadSizeText) + downloadSizeText.Length)
                                                                 .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                            manifest.Manifest.Download_size = CommonHelpers.ToBytes(CommonHelpers.ToDouble(downloadSizeSplittedString[0]),
                                downloadSizeSplittedString[1]);
                        }

                        var installSizeText = "Install size:";
                        if (line.Contains(installSizeText))
                        {
                            var installSizeSplittedString = line.Substring(line.IndexOf(installSizeText) + installSizeText.Length)
                                                                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                            manifest.Manifest.Disk_size = CommonHelpers.ToBytes(CommonHelpers.ToDouble(installSizeSplittedString[0]),
                                installSizeSplittedString[1]);
                        }
                    }

                    File.WriteAllText(cacheInfoFile, Serialization.ToJson(manifest));
                }
                else
                {
                    File.WriteAllText(cacheInfoFile, result.StandardOutput);
                    manifest = Serialization.FromJson<LegendaryGameInfo.Rootobject>(result.StandardOutput);
                }
            }

            return manifest;
        }

        public static async Task<Dictionary<string, LegendarySDLInfo>> GetExtraContentInfo(
            DownloadManagerData.Download installData, bool includeRequiredSdl = false)
        {
            var logger = LogManager.GetLogger();
            var gameData = new LegendaryGameInfo.Game
            {
                Title = installData.name,
                App_name = installData.gameID
            };
            var manifest = await GetGameInfo(gameData);
            var extraContentInfo = new Dictionary<string, LegendarySDLInfo>();
            if (manifest.errorDisplayed)
            {
                return extraContentInfo;
            }

            if (manifest.Manifest != null && manifest.Manifest.Install_tags.Count > 1)
            {
                var cacheSDLPath = LegendaryLibrary.Instance.GetCachePath("sdlcache");
                if (!Directory.Exists(cacheSDLPath))
                {
                    Directory.CreateDirectory(cacheSDLPath);
                }

                var cacheSDLFile = Path.Combine(cacheSDLPath, installData.gameID + ".json");
                string content = null;
                if (File.Exists(cacheSDLFile))
                {
                    if (File.GetLastWriteTime(cacheSDLFile) < DateTime.Now.AddDays(-7))
                    {
                        File.Delete(cacheSDLFile);
                    }
                }

                if (!File.Exists(cacheSDLFile))
                {
                    try
                    {
                        using var response = await httpClient.GetAsync($"https://api.legendary.gl/v1/sdl/{installData.gameID}.json");
                        response.EnsureSuccessStatusCode();
                        content = await response.Content.ReadAsStringAsync();
                        if (!Directory.Exists(cacheSDLPath))
                        {
                            Directory.CreateDirectory(cacheSDLPath);
                        }

                        File.WriteAllText(cacheSDLFile, content);
                    }
                    catch (Exception ex)
                    {
                        logger.Error(ex, $"An error occured during downloading sdl data for {installData.gameID}");
                    }
                }
                else
                {
                    content = FileSystem.ReadFileAsStringSafe(cacheSDLFile);
                }

                var correctSdlJson = false;
                if (!content.IsNullOrWhiteSpace() && Serialization.TryFromJson(content, out extraContentInfo))
                {
                    correctSdlJson = true;
                    foreach (var sdl in extraContentInfo)
                    {
                        sdl.Value.BaseGameID = installData.gameID;
                    }
                }
                else
                {
                    logger.Error($"An error occurred while reading SDL data for {installData.name}.");
                }

                if (!correctSdlJson)
                {
                    extraContentInfo = new Dictionary<string, LegendarySDLInfo>();
                }
                else
                {
                    if (extraContentInfo.ContainsKey("__required"))
                    {
                        extraContentInfo["__required"].Tags.Add("");
                    }
                    else if (extraContentInfo.Count > 0)
                    {
                        var requiredSdl = new LegendarySDLInfo
                        {
                            Tags = new List<string>
                            {
                                ""
                            }
                        };
                        extraContentInfo.Add("__required", requiredSdl);
                    }

                    if (!includeRequiredSdl)
                    {
                        extraContentInfo.Remove("__required");
                    }
                }
            }

            if (manifest.Game != null && manifest.Game.Owned_dlc.Count > 0)
            {
                foreach (var dlc in manifest.Game.Owned_dlc.OrderBy(obj => obj.Title))
                {
                    if (!dlc.App_name.IsNullOrEmpty())
                    {
                        var dlcInfo = new LegendarySDLInfo
                        {
                            Name = dlc.Title.RemoveTrademarks(),
                            Is_dlc = true,
                            BaseGameID = installData.gameID
                        };
                        extraContentInfo.Add(dlc.App_name, dlcInfo);
                        var dlcData = new LegendaryGameInfo.Game
                        {
                            Title = dlcInfo.Name,
                            App_name = dlc.App_name
                        };
                        var dlcManifest = await GetGameInfo(dlcData);
                    }
                }
            }

            return extraContentInfo;
        }

        public static async Task<List<string>> GetRequiredSdlsTags(DownloadManagerData.Download installData)
        {
            var extraContentInfo = await GetExtraContentInfo(installData, true);
            var sdls = extraContentInfo.Where(i => !i.Value.Is_dlc).ToList();
            var requiredSdls = new List<string>();
            if (extraContentInfo.TryGetValue("__required", out var extraValue))
            {
                foreach (var tag in extraValue.Tags)
                {
                    requiredSdls.AddMissing(tag);
                }
            }

            return requiredSdls;
        }


        public static async Task<string> GetLauncherVersion()
        {
            var version = "0";
            if (IsInstalled)
            {
                var versionCmd = await Cli.Wrap(ClientExecPath)
                                          .WithArguments(new[] { "-V" })
                                          .WithEnvironmentVariables(GetDefaultEnvironmentVariables())
                                          .AddCommandToLog()
                                          .WithValidation(CommandResultValidation.None)
                                          .ExecuteBufferedAsync();
                if (versionCmd.StandardOutput.Contains("version"))
                {
                    version = Regex.Match(versionCmd.StandardOutput, @"\d+(\.\d+)+").Value;
                }
            }

            return version;
        }

        public static async Task<LauncherVersion> GetVersionInfoContent()
        {
            var newVersionInfoContent = new LauncherVersion();
            var logger = LogManager.GetLogger();
            if (!IsInstalled)
            {
                ShowNotInstalledError();
                return newVersionInfoContent;
            }

            var cacheVersionPath = LegendaryLibrary.Instance.GetCachePath("infocache");
            if (!Directory.Exists(cacheVersionPath))
            {
                Directory.CreateDirectory(cacheVersionPath);
            }

            var cacheVersionFile = Path.Combine(cacheVersionPath, "legendaryVersion.json");
            string content = null;
            if (File.Exists(cacheVersionFile))
            {
                if (File.GetLastWriteTime(cacheVersionFile) < DateTime.Now.AddDays(-7))
                {
                    File.Delete(cacheVersionFile);
                }
            }

            var correctJson = false;
            if (File.Exists(cacheVersionFile))
            {
                content = FileSystem.ReadFileAsStringSafe(cacheVersionFile);
                if (!content.IsNullOrWhiteSpace() && Serialization.TryFromJson(content, out LauncherVersion versionInfoContent))
                {
                    if (versionInfoContent is { Html_url: { }, Tag_name: { } })
                    {
                        correctJson = true;
                        newVersionInfoContent = versionInfoContent;
                    }
                }
            }

            var repoOwner = GetUpdateSource();
            if (correctJson && !newVersionInfoContent.Html_url.Contains(repoOwner))
            {
                correctJson = false;
            }

            if (!File.Exists(cacheVersionFile) || !correctJson)
            {
                try
                {
                    using var response = await httpClient.GetAsync($"https://api.github.com/repos/{repoOwner}/legendary/releases/latest");
                    response.EnsureSuccessStatusCode();
                    content = await response.Content.ReadAsStringAsync();
                    if (!Directory.Exists(cacheVersionPath))
                    {
                        Directory.CreateDirectory(cacheVersionPath);
                    }

                    File.WriteAllText(cacheVersionFile, content);
                    newVersionInfoContent = Serialization.FromJson<LauncherVersion>(content);
                }
                catch (Exception ex)
                {
                    logger.Error(ex, "An error occurred while downloading Legendary's version info.");
                }
            }

            return newVersionInfoContent;
        }

        public static bool IsEaAppInstalled
        {
            get
            {
                var logger = LogManager.GetLogger();
                var launcherPath = "";
                try
                {
                    using var regKey = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Electronic Arts\EA Desktop", false);
                    var launcherPathObj = regKey?.GetValue("ClientPath");
                    if (launcherPathObj != null)
                    {
                        launcherPath = launcherPathObj.ToString();
                    }
                }
                catch (Exception ex)
                {
                    logger.Error($"Failed to get launcher path. Error: {ex.Message}");
                }

                return !string.IsNullOrEmpty(launcherPath) && File.Exists(launcherPath);
            }
        }

        public static void ClearCache()
        {
            var logger = LogManager.GetLogger();
            var cacheDirs = new List<string>
            {
                LegendaryLibrary.Instance.GetCachePath("catalogcache"),
                LegendaryLibrary.Instance.GetCachePath("infocache"),
                LegendaryLibrary.Instance.GetCachePath("sdlcache"),
                LegendaryLibrary.Instance.GetCachePath("updateinfocache"),
            };
            foreach (var cacheDir in cacheDirs)
            {
                try
                {
                    if (Directory.Exists(cacheDir))
                    {
                        Directory.Delete(cacheDir, true);
                    }
                }
                catch (Exception ex)
                {
                    logger.Error(ex, $"An error occured during removing {cacheDir} directory");
                }
            }
        }

        public static void ClearSpecificGamesCache(List<string> gameIds)
        {
            var logger = LogManager.GetLogger();
            var cacheDirs = new List<string>
            {
                LegendaryLibrary.Instance.GetCachePath("infocache"),
                LegendaryLibrary.Instance.GetCachePath("sdlcache"),
                LegendaryLibrary.Instance.GetCachePath("updateinfocache"),
            };

            foreach (var cacheDir in cacheDirs)
            {
                if (Directory.Exists(cacheDir))
                {
                    foreach (var file in Directory.EnumerateFiles(cacheDir, "*", SearchOption.AllDirectories))
                    {
                        try
                        {
                            if (gameIds.Any(gameId => file.Contains(gameId)))
                            {
                                File.Delete(file);
                            }
                        }
                        catch (Exception ex)
                        {
                            logger.Error(ex, $"An error occured during removing {file} file");
                        }
                    }
                }
            }
        }

        public static void ShowNotInstalledError()
        {
            var playniteAPI = API.Instance;
            var options = new List<MessageBoxOption>
            {
                new MessageBoxOption(LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteInstallGame)),
                new MessageBoxOption(LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteOkLabel))
            };
            var result = playniteAPI.Dialogs.ShowMessage(LocalizationManager.Instance.GetString(LOC.CommonLauncherNotInstalled),
                "Legendary (Epic Games) library integration", MessageBoxImage.Error, options);
            if (result == options[0])
            {
                GlobalCommands.NavigateUrl(
                    "https://github.com/hawkeye116477/playnite-legendary-plugin/wiki/Troubleshooting#legendary-launcher-is-not-installed");
            }
        }

        public static bool DefaultPlaytimeSyncEnabled
        {
            get
            {
                var playniteAPI = API.Instance;
                var playtimeSyncEnabled = false || playniteAPI.ApplicationSettings.PlaytimeImportMode != PlaytimeImportMode.Never;

                return playtimeSyncEnabled;
            }
        }

        public static Installed GetInstalledInfo(string gameId)
        {
            var installedAppList = GetInstalledAppList();
            var installedInfo = new Installed();
            if (installedAppList.TryGetValue(gameId, out var installedInfoValue))
            {
                installedInfo = installedInfoValue;
            }

            return installedInfo;
        }
        
        public static string GetUpdateSource()
        {
            return UpdateSources[LegendaryLibrary.GetSettings().LauncherUpdateRepo];
        }

        public static void CompleteGameInstallation(string gameId)
        {
            var logger = LogManager.GetLogger();
            var gameSettings = LegendaryGameSettingsView.LoadGameSettings(gameId);
            var appList = GetInstalledAppList();
            if (appList.TryGetValue(gameId, out var installedGameInfo))
            {
                if (installedGameInfo.Prereq_info != null)
                {
                    var prereq = installedGameInfo.Prereq_info;
                    var prereqName = "";
                    if (!prereq.name.IsNullOrEmpty())
                    {
                        prereqName = prereq.name;
                    }

                    var prereqPath = "";
                    if (!prereq.path.IsNullOrEmpty())
                    {
                        prereqPath = prereq.path;
                    }

                    var prereqArgs = "";
                    if (!prereq.args.IsNullOrEmpty())
                    {
                        prereqArgs = prereq.args;
                    }

                    if (prereqPath != "")
                    {
                        try
                        {
                            ProcessStarter.StartProcessWait(Path.GetFullPath(Path.Combine(installedGameInfo.Install_path, prereqPath)),
                                prereqArgs,
                                "");
                        }
                        catch (Exception ex)
                        {
                            logger.Error($"Failed to launch prerequisites executable. Error: {ex.Message}");
                        }
                    }
                }

                gameSettings.InstallPrerequisites = false;
                var commonHelpers = LegendaryLibrary.Instance.commonHelpers;
                commonHelpers.SaveJsonSettingsToFile(gameSettings, "GamesSettings", gameId, true);
            }
        }

        public static async Task CheckForUpdates(bool displayMessages = true)
        {
            var playniteAPI = API.Instance;
            var versionInfoContent = await GetVersionInfoContent();
            var newFixedTag = Regex.Replace(versionInfoContent.Tag_name, @"[^\d\.]", "");
            if (versionInfoContent.Tag_name != null && Version.TryParse(newFixedTag, out var newValidVersion))
            {
                var newVersion = newFixedTag;
                var oldStringVersion = await GetLauncherVersion();
                var oldVersion = oldStringVersion;
                if (oldVersion != newVersion)
                {
                    var options = new List<MessageBoxOption>
                    {
                        new MessageBoxOption(LocalizationManager.Instance.GetString(LOC.CommonViewChangelog)),
                        new MessageBoxOption(LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteInstallGame)),
                        new MessageBoxOption(LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteOkLabel))
                    };
                    var result = playniteAPI.Dialogs.ShowMessage(
                        LocalizationManager.Instance.GetString(LOC.CommonNewVersionAvailable,
                            new Dictionary<string, IFluentType>
                                { ["appName"] = (FluentString)"Legendary Launcher", ["appVersion"] = (FluentString)newVersion }),
                        LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteUpdaterWindowTitle), MessageBoxImage.Information,
                        options);
                    if (result == options[0])
                    {
                        var changelogURL = versionInfoContent.Html_url;
                        GlobalCommands.NavigateUrl(changelogURL);
                    }
                    else if (result == options[1])
                    {
                        var latestTag = $"{versionInfoContent.Tag_name}/legendary";
                        string[] validLegendarySuffixes = { "x86_64.exe", "x64.exe", ".exe" };
                        var newAsset = validLegendarySuffixes.Select(suffix =>
                                                                  versionInfoContent.Assets.FirstOrDefault(a =>
                                                                      a.Browser_download_url.Contains(latestTag)
                                                                      && a.Browser_download_url.EndsWith(suffix)))
                                                             .FirstOrDefault(a => a != null);
                        if (newAsset != null)
                        {
                            var appsToUpdate = new Dictionary<string, UpdateInfo>();
                            var appTitle = "Legendary Launcher";
                            var updateInfo = new UpdateInfo
                            {
                                Install_path = Path.GetDirectoryName(LauncherPath),
                                Version = newVersion,
                                Download_size = newAsset.Size,
                                Disk_size = newAsset.Size,
                                Title = appTitle,
                                Old_version = oldStringVersion
                            };
                            appsToUpdate.Add("legendary-launcher", updateInfo);
                            if (appsToUpdate.Count > 0)
                            {
                                var window = playniteAPI.Dialogs.CreateWindow(new WindowCreationOptions
                                {
                                    ShowMaximizeButton = false
                                });
                                window.DataContext = appsToUpdate;
                                window.Title = $"{LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteExtensionsUpdates)}";
                                window.Content = new LegendaryUpdater();
                                window.Owner = playniteAPI.Dialogs.GetCurrentAppWindow();
                                window.SizeToContent = SizeToContent.WidthAndHeight;
                                window.MinWidth = 600;
                                window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                                window.ShowDialog();
                            }
                        }
                    }
                }
                else
                {
                    if (displayMessages)
                    {
                        playniteAPI.Dialogs.ShowMessage(LocalizationManager.Instance.GetString(LOC.CommonNoUpdatesAvailable));
                    }
                }
            }
            else
            {
                if (displayMessages)
                {
                    playniteAPI.Dialogs.ShowErrorMessage(
                        LocalizationManager.Instance.GetString(LOC.ThirdPartyPlayniteUpdateCheckFailMessage), "Legendary Launcher");
                }
                else
                {
                    var logger = LogManager.GetLogger();
                    logger.Error("An error occured during checking for Legendary launcher update");
                }
            }
        }

        public static string UserInfoPath
        {
            get
            {
                var path = Path.Combine(ConfigPath, "current_user.json");
                return string.IsNullOrEmpty(path) ? string.Empty : path;
            }
        }

        public static LegendaryUserInfo GetUserInfo()
        {
            var userInfoJson = new LegendaryUserInfo();
            if (File.Exists(UserInfoPath))
            {
                var userInfoContent = FileSystem.ReadFileAsStringSafe(UserInfoPath);
                if (!userInfoContent.IsNullOrEmpty() && Serialization.TryFromJson(userInfoContent, out LegendaryUserInfo newUserInfoJson))
                {
                    userInfoJson = newUserInfoJson;
                }
            }

            return userInfoJson;
        }

        public static async Task RemoveAllTokens()
        {
            var userInfoContent = GetUserInfo();
            if (!userInfoContent.account_id.IsNullOrEmpty())
            {
                PasswordStore.DeletePassword($"legendary/{userInfoContent.account_id}", userInfoContent.account_id);
                FileSystem.DeleteFileSafe(Path.Combine(ConfigPath, $"{userInfoContent.account_id.MD5()}.enc"));
            }

            FileSystem.DeleteFileSafe(UserInfoPath);
            FileSystem.DeleteFileSafe(OldPluginEncryptedTokensPath);
            FileSystem.DeleteFileSafe(TokensPath);
            if (IsInstalled)
            {
                var result = await Cli.Wrap(ClientExecPath)
                                      .WithArguments(new[] { "auth", "--delete" })
                                      .WithEnvironmentVariables(GetDefaultEnvironmentVariables())
                                      .AddCommandToLog()
                                      .WithValidation(CommandResultValidation.None)
                                      .ExecuteBufferedAsync();
                if (!result.StandardError.Contains("User data deleted"))
                {
                    var logger = LogManager.GetLogger();
                    logger.Error($"[Legendary] Failed to sign out. Error: {result.StandardError}");
                }
            }
        }
    }
}