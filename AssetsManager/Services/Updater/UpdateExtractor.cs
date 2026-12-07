using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using AssetsManager.Services.Core;
using AssetsManager.Utils;

namespace AssetsManager.Services.Updater
{
    public class UpdateExtractor
    {
        private readonly LogService _logService;
        private readonly DirectoriesCreator _directoriesCreator;
        private readonly CustomMessageBoxService _customMessageBoxService;

        public UpdateExtractor(LogService logService, DirectoriesCreator directoriesCreator, CustomMessageBoxService customMessageBoxService)
        {
            _logService = logService;
            _directoriesCreator = directoriesCreator;
            _customMessageBoxService = customMessageBoxService;
        }

        public async Task ExtractAndRestart(string zipPath, bool preserveConfig, Window owner = null)
        {
            try
            {
                var updaterInfo = _directoriesCreator.GetUpdaterInfo();
                string executablePath = Process.GetCurrentProcess().MainModule.FileName;
                string appDirectory = Path.GetDirectoryName(executablePath)!;
                string updaterCachePath = updaterInfo.DirectoryPath;
                string updaterExePath = updaterInfo.ExePath;

                var assembly = Assembly.GetExecutingAssembly();
                var resourcePrefix = "AssetsManager.Resources.Updater.";

                foreach (var resource in assembly.GetManifestResourceNames())
                {
                    if (resource.StartsWith(resourcePrefix))
                    {
                        var relativePath = resource.Substring(resourcePrefix.Length);
                        var destinationPath = Path.Combine(updaterCachePath, relativePath);
                        var dir = Path.GetDirectoryName(destinationPath);
                        if (!string.IsNullOrEmpty(dir)) _directoriesCreator.CreateDirectory(dir);

                        using (var stream = assembly.GetManifestResourceStream(resource))
                        {
                            if (stream == null)
                            {
                                _logService.LogError(null, $"Resource stream for {resource} is null!");
                                _customMessageBoxService.ShowError("Update Error", $"Could not find the updater resource: {resource}!", owner);
                                return;
                            }

                            using (var fileStream = new FileStream(destinationPath, FileMode.Create))
                            {
                                stream.CopyTo(fileStream);
                            }
                        }
                    }
                }

                var processId = Process.GetCurrentProcess().Id;
                var arguments = new string[]
                {
                    processId.ToString(),
                    zipPath,
                    appDirectory,
                    executablePath,
                    updaterInfo.LogFilePath,
                    updaterCachePath,
                    preserveConfig.ToString()
                };

                var startInfo = new ProcessStartInfo(updaterExePath)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                foreach (var arg in arguments)
                {
                    startInfo.ArgumentList.Add(arg);
                }

                Process.Start(startInfo);
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
                    {
                        desktop.Shutdown();
                    }
                });
            }
            catch (Exception ex)
            {
                _logService.LogError(ex, "An error occurred during the update extraction process.");
                _customMessageBoxService.ShowError("Update Error", $"Error during update: {ex.Message}", owner);
            }
        }
    }
}