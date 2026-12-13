using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AssetsManager.Views.Models;
using AssetsManager.Views.Models.Versions;
using AssetsManager.Services.Core;
using AssetsManager.Utils;
using AssetsManager.Views.Models.Monitor;

namespace AssetsManager.Services.Monitor
{
    public class VersionService
    {
        public event Action<string> VersionDownloadStarted;
        public event Action<string, int, int, string> VersionDownloadProgressChanged;
        public event Func<string, bool, string, Task> VersionDownloadCompleted;
        public event Action<IReadOnlyCollection<string>> ManifestLocalesDiscovered;

        private readonly LogService _logService;
        private readonly HttpClient _httpClient;
        private readonly DirectoriesCreator _directoriesCreator;

        private readonly RmanService _rmanService;
        private readonly ManifestDownloader _manifestDownloader;
        private readonly RmanApiService _riotApiService;

        public VersionService(
            LogService logService,
            HttpClient httpClient,
            DirectoriesCreator directoriesCreator,
            RmanService rmanService,
            ManifestDownloader manifestDownloader,
            RmanApiService riotApiService)
        {
            _logService = logService;
            _httpClient = httpClient;
            _directoriesCreator = directoriesCreator;

            _rmanService = rmanService;
            _manifestDownloader = manifestDownloader;
            _riotApiService = riotApiService;

            if (_manifestDownloader != null)
            {
                _manifestDownloader.ProgressChanged += OnManifestProgressChanged;
            }
        }

        private void OnManifestProgressChanged(string taskName, int current, int total, string fileName)
        {
            VersionDownloadProgressChanged?.Invoke(taskName, current, total, fileName);
        }

        public Task FetchAllVersionsAsync(CancellationToken cancellationToken = default)
        {
            return FetchAllVersionsAsync(null, cancellationToken);
        }

        public async Task FetchAllVersionsAsync(
            DateTime? manifestDate,
            CancellationToken cancellationToken = default)
        {
            _logService.Log("Starting get versions from league client and game client...");

            _directoriesCreator.CreateDirectory(_directoriesCreator.VersionsPath);

            var riotVersions = await _riotApiService.FetchVersionsAsync(manifestDate, cancellationToken);

            if (!riotVersions.Any())
            {
                _logService.LogWarning("No versions found from Riot servers.");
                return;
            }

            foreach (var v in riotVersions.Where(x => x.Product == "Game Client" || x.Product == "TFT PBE"))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = Path.Combine(_directoriesCreator.VersionsPath, "PBE1", "windows", v.Category);
                _directoriesCreator.CreateDirectory(path);
                var filePath = Path.Combine(path, $"{v.Version}.txt");
                if (!File.Exists(filePath)) await File.WriteAllTextAsync(filePath, v.ManifestUrl, cancellationToken);
            }

            var pluginConfigs = riotVersions.Where(x => x.Product == "League Client").Select(x => x.ManifestUrl).ToList();
            var versionInfo = await DownloadAndExtractVersionAsync(pluginConfigs, cancellationToken);

            await SaveClientVersionsAsync(versionInfo, cancellationToken);

            _logService.LogSuccess("Version fetch process completed successfully.");

            await NotifyVersionDownloadCompletedAsync("Fetching Versions", true, "Success");
        }

        private async Task<List<(string region, string os, string version, string url)>> DownloadAndExtractVersionAsync(
            List<string> manifestUrls,
            CancellationToken cancellationToken)
        {
            var versions = new List<(string region, string os, string version, string url)>();
            string tempDir = Path.Combine(_directoriesCreator.AppDirectory, "TempVersions");

            foreach (var url in manifestUrls)
            {
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
                    _directoriesCreator.CreateDirectory(tempDir);

                    var manifestBytes = await _httpClient.GetByteArrayAsync(url, cancellationToken);
                    var manifest = await Task.Run(
                        () => _rmanService.Parse(manifestBytes, cancellationToken),
                        cancellationToken);
                    NotifyManifestLocales(manifest);

                    await _manifestDownloader.DownloadManifestAsync(
                        manifest,
                        tempDir,
                        "LeagueClient.exe",
                        cancellationToken: cancellationToken);

                    string exePath = Path.Combine(tempDir, "LeagueClient.exe");
                    if (File.Exists(exePath))
                    {
                        var version = FileVersionInfo.GetVersionInfo(exePath).FileVersion;
                        if (version != null) versions.Add(("PBE1", "windows", version, url));
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _logService.LogError(ex, $"Error extracting version from {url}");
                }
                finally
                {
                    try
                    {
                        if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
                    }
                    catch { }
                }
            }

            return versions;
        }

        private async Task SaveClientVersionsAsync(
            List<(string region, string os, string version, string url)> versions,
            CancellationToken cancellationToken)
        {
            _directoriesCreator.CreateDirectory(_directoriesCreator.VersionsPath);
            foreach (var (region, os, version, url) in versions)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = Path.Combine(_directoriesCreator.VersionsPath, region, os, "league-client");
                _directoriesCreator.CreateDirectory(path);
                var filePath = Path.Combine(path, $"{version}.txt");
                if (!File.Exists(filePath)) await File.WriteAllTextAsync(filePath, url, cancellationToken);
            }
        }

        public async Task DownloadPluginsAsync(string manifestUrl, string lolPbeDirectory, List<string> locales, CancellationToken cancellationToken)
        {
            await ExecuteNativeDownloadTaskAsync("League Client", manifestUrl, lolPbeDirectory, locales, cancellationToken);
        }

        public async Task DownloadGameClientAsync(string manifestUrl, string lolPbeDirectory, List<string> locales, CancellationToken cancellationToken)
        {
            string gameDirectory = Path.Combine(lolPbeDirectory, "Game");
            await ExecuteNativeDownloadTaskAsync("Game Client", manifestUrl, gameDirectory, locales, cancellationToken);
        }

        public async Task DownloadTftClientAsync(string manifestUrl, string tftPbeDirectory, CancellationToken cancellationToken)
        {
            await ExecuteNativeDownloadTaskAsync("TFT PBE", manifestUrl, tftPbeDirectory, null, cancellationToken);
        }

        private async Task ExecuteNativeDownloadTaskAsync(string taskName, string manifestUrl, string targetDirectory, List<string> locales, CancellationToken cancellationToken)
        {
            try
            {
                // Instant notification to UI: This triggers "Verifying Files..." in ProgressUIManager
                VersionDownloadStarted?.Invoke(taskName);

                _logService.Log($"Verifying/Updating {taskName}...");

                var manifestBytes = await _httpClient.GetByteArrayAsync(manifestUrl, cancellationToken);
                var manifest = await Task.Run(
                    () => _rmanService.Parse(manifestBytes, cancellationToken),
                    cancellationToken);
                if (locales != null)
                {
                    NotifyManifestLocales(manifest);
                }

                string bundleBaseUrl = ManifestDownloader.ResolveBundleBaseUrl(manifestUrl);
                int updatedCount = await _manifestDownloader.DownloadManifestAsync(
                    manifest,
                    targetDirectory,
                    null,
                    locales,
                    cancellationToken,
                    bundleBaseUrl);

                if (updatedCount > 0)
                {
                    _logService.LogSuccess($"{taskName} update finished.");
                }
                else
                {
                    _logService.Log("No updates required for this manifest.");
                }
                await NotifyVersionDownloadCompletedAsync(taskName, true, "Finished");
            }
            catch (OperationCanceledException)
            {
                // Note: Granular logging is handled inside ManifestDownloader for both Verification and Updating phases.
                await NotifyVersionDownloadCompletedAsync(taskName, false, "Cancelled");
            }
            catch (Exception ex)
            {
                _logService.LogError(ex, $"Error during native {taskName} update");
                await NotifyVersionDownloadCompletedAsync(taskName, false, ex.Message);
            }
        }

        private async Task NotifyVersionDownloadCompletedAsync(string taskName, bool success, string message)
        {
            if (VersionDownloadCompleted is not null)
                await VersionDownloadCompleted(taskName, success, message);
        }

        private void NotifyManifestLocales(RmanManifest manifest)
        {
            if (manifest?.Languages == null || manifest.Languages.Count == 0) return;

            var discovered = manifest.Languages
                .Select(l => LocaleOption.NormalizeCode(l?.Name))
                .Where(code => !string.IsNullOrEmpty(code))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (discovered.Count > 0)
            {
                ManifestLocalesDiscovered?.Invoke(discovered);
            }
        }

        public async Task<List<VersionFileInfo>> GetVersionFilesAsync()
        {
            string versionsRootPath = _directoriesCreator.VersionsPath;
            if (!Directory.Exists(versionsRootPath)) return new List<VersionFileInfo>();

            return await Task.Run(() =>
            {
                var versionFiles = new List<VersionFileInfo>();
                try
                {
                    foreach (string directory in Directory.EnumerateDirectories(versionsRootPath, "*", SearchOption.AllDirectories))
                    {
                        string category = new DirectoryInfo(directory).Name;
                        foreach (string filePath in Directory.EnumerateFiles(directory, "*.txt"))
                        {
                            versionFiles.Add(new VersionFileInfo
                            {
                                FileName = Path.GetFileName(filePath),
                                FilePath = filePath,
                                Content = File.ReadAllText(filePath),
                                Category = category,
                                Date = File.GetCreationTime(filePath).ToString("dd/MM/yyyy HH:mm:ss")
                            });
                        }
                    }
                }
                catch (Exception ex) { _logService.LogError(ex, "Error loading version files"); }
                return versionFiles;
            });
        }

        public bool DeleteVersionFiles(IEnumerable<VersionFileInfo> versionFiles)
        {
            if (versionFiles == null || !versionFiles.Any()) return false;
            var successCount = 0;
            foreach (var file in versionFiles)
            {
                try
                {
                    string targetPath = null;
                    if (!string.IsNullOrEmpty(file.FilePath) && File.Exists(file.FilePath))
                    {
                        targetPath = file.FilePath;
                    }
                    else if (!string.IsNullOrEmpty(file.FileName) && Directory.Exists(_directoriesCreator.VersionsPath))
                    {
                        var matches = Directory.GetFiles(_directoriesCreator.VersionsPath, file.FileName, SearchOption.AllDirectories);
                        targetPath = !string.IsNullOrEmpty(file.Category)
                            ? matches.FirstOrDefault(p => string.Equals(new DirectoryInfo(Path.GetDirectoryName(p)).Name, file.Category, StringComparison.OrdinalIgnoreCase))
                            : matches.FirstOrDefault();
                    }

                    if (!string.IsNullOrEmpty(targetPath) && File.Exists(targetPath))
                    {
                        File.Delete(targetPath);
                        successCount++;
                    }
                }
                catch (Exception ex)
                {
                    _logService.LogError(ex, $"Failed to delete version file '{file.FileName}'");
                }
            }
            return successCount > 0;
        }

        public async Task<string> GetGameVersionAsync(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;

            string rootDirectory = path;
            if (File.Exists(path))
            {
                rootDirectory = Path.GetDirectoryName(path);
            }

            if (string.IsNullOrEmpty(rootDirectory) || !Directory.Exists(rootDirectory)) return null;

            try
            {
                // Focus on code-metadata.json as requested
                string metadataName = "code-metadata.json";

                // 1. Check standard location (provided root is the client root containing Game subdirectory)
                string metadataPath = Path.Combine(rootDirectory, "Game", metadataName);
                if (File.Exists(metadataPath)) return await ExtractVersionFromFile(metadataPath);

                // 2. Check direct location (provided root is already the Game folder itself)
                string directMetadataPath = Path.Combine(rootDirectory, metadataName);
                if (File.Exists(directMetadataPath)) return await ExtractVersionFromFile(directMetadataPath);
            }
            catch (Exception ex)
            {
                _logService.LogError(ex, $"Error reading version from {path}");
            }
            return null;
        }

        private async Task<string> ExtractVersionFromFile(string filePath)
        {
            try
            {
                string json = await File.ReadAllTextAsync(filePath);
                using var document = JsonDocument.Parse(json);
                if (document.RootElement.TryGetProperty("version", out var versionElement))
                {
                    string fullVersion = versionElement.GetString();
                    if (string.IsNullOrEmpty(fullVersion)) return null;

                    _logService.LogDebug($"[VersionService] Version {fullVersion} detected in: {Path.GetFileName(filePath)}");

                    int plusIndex = fullVersion.IndexOf('+');
                    if (plusIndex > 0) return fullVersion.Substring(0, plusIndex);

                    int spaceIndex = fullVersion.IndexOf(' ');
                    if (spaceIndex > 0) return fullVersion.Substring(0, spaceIndex);

                    return fullVersion;
                }
            }
            catch (Exception ex)
            {
                _logService.LogError(ex, $"Error parsing metadata file: {filePath}");
            }
            return null;
        }
    }
}
