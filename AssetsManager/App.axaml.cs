using System;
using System.Net.Http;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using Serilog;
using Serilog.Events;
using AssetsManager.Services.Audio;
using AssetsManager.Services.Comparator;
using AssetsManager.Services.Core;
using AssetsManager.Services.Downloads;
using AssetsManager.Services.Explorer;
using AssetsManager.Services.Explorer.Tree;
using AssetsManager.Services.Formatting;
using AssetsManager.Services.Hashes;
using AssetsManager.Services.Monitor;
using AssetsManager.Services.News;
using AssetsManager.Services.Parsers;
using AssetsManager.Services.Updater;
using AssetsManager.Services.Viewer.Loading;
using AssetsManager.Services.Viewer.Parsing;
using AssetsManager.Services.Viewer.Resolvers;
using AssetsManager.Services.Viewer.Runtime;
using AssetsManager.Services.Viewer.Vfx.Loading;
using AssetsManager.Utils;
using AssetsManager.Views;
using AssetsManager.Views.Dialogs;
using AssetsManager.Views.Help;
using AssetsManager.Views.Settings;

namespace AssetsManager
{
    public partial class App : Application
    {
        public static IServiceProvider ServiceProvider { get; private set; }
        public static Window MainWindowInstance =>
            (Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;

        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                if (!SingleInstance.EnsureSingleInstance())
                {
                    desktop.Shutdown();
                    return;
                }

                SingleInstance.SetCurrentProcessExplicitAppUserModelID(SingleInstance.AppId);
                Win32DarkWindowHelper.RegisterGlobalHook();

                var serviceCollection = new ServiceCollection();
                ConfigureServices(serviceCollection);
                ServiceProvider = serviceCollection.BuildServiceProvider();

                var logService = ServiceProvider.GetRequiredService<LogService>();
                var customMessageBoxService = ServiceProvider.GetRequiredService<CustomMessageBoxService>();
                SetupGlobalExceptionHandling(logService, customMessageBoxService);

                var mainWindow = ServiceProvider.GetRequiredService<MainWindow>();
                desktop.MainWindow = mainWindow;
                desktop.ShutdownMode = ShutdownMode.OnMainWindowClose;
            }

            base.OnFrameworkInitializationCompleted();
        }

        private void ConfigureServices(IServiceCollection services)
        {
            var logger = new LoggerConfiguration()
                .MinimumLevel.Debug()
                .WriteTo.Debug()
                .WriteTo.Logger(lc => lc
                    .Filter.ByIncludingOnly(e => e.Level >= LogEventLevel.Information && e.Level < LogEventLevel.Fatal)
                    .WriteTo.File("logs/application.log",
                        rollingInterval: RollingInterval.Day,
                        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}"))
                .WriteTo.Logger(lc => lc
                    .Filter.ByIncludingOnly(e => e.Level >= LogEventLevel.Error && e.Exception != null)
                    .WriteTo.File("logs/application_errors.log",
                        rollingInterval: RollingInterval.Day,
                        outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff zzz} [{Level:u3}] {Message:lj}{NewLine}{Exception}"))
                .CreateLogger();

            Log.Logger = logger;
            services.AddSingleton<ILogger>(logger);

            // Core Services
            services.AddSingleton<LogService>();
            services.AddSingleton<NotificationService>();
            services.AddSingleton<GitHubApiService>();
            services.AddSingleton<TaskCancellationManager>();
            services.AddSingleton<CustomMessageBoxService>();
            services.AddSingleton<ProgressUIManager>();

            services.AddSingleton<HttpClient>(_ =>
            {
                var handler = new HttpClientHandler
                {
                    ServerCertificateCustomValidationCallback = (message, _, _, errors) =>
                    {
                        if (message?.RequestUri != null)
                        {
                            var host = message.RequestUri.Host;
                            if (host == "127.0.0.1" || host == "localhost" || message.RequestUri.IsLoopback)
                                return true;
                        }
                        return errors == System.Net.Security.SslPolicyErrors.None;
                    }
                };

                var client = new HttpClient(handler) { Timeout = TimeSpan.FromMinutes(5) };
                client.DefaultRequestHeaders.UserAgent.ParseAdd("AssetsManager");
                return client;
            });

            // Utils Services
            services.AddSingleton(_ => AppSettings.LoadSettings());
            services.AddSingleton<DirectoriesCreator>();

            // News Services
            services.AddSingleton<NewsService>();

            // Manifests & Versions Services (needed by Hash Lab & Monitor)
            services.AddSingleton<HashService>();
            services.AddSingleton<RmanService>();
            services.AddSingleton<RmanApiService>();
            services.AddSingleton<ManifestDownloader>();
            services.AddSingleton<VersionService>();

            // Hashes Services
            services.AddSingleton<HashResolverService>();
            services.AddSingleton<HashGuessingStore>();
            services.AddSingleton<HashGuessPersistenceService>();
            services.AddSingleton<HashGuessingService>();
            services.AddSingleton<BinRstHashGuessingStore>();
            services.AddSingleton<MetaSchemaHashSource>();
            services.AddSingleton<BinRstHashGuessingService>();

            // Updater Services
            services.AddSingleton<UpdateExtractor>();
            services.AddSingleton<UpdateManager>();

            // Downloads & Shared WAD Services (Phase 4/5)
            services.AddSingleton<Requests>();
            services.AddSingleton<Status>();
            services.AddSingleton<AssetDownloader>();
            services.AddSingleton<SvgParser>();
            services.AddSingleton<JsBeautifierService>();
            services.AddSingleton<CSSParserService>();
            services.AddSingleton<JsonFormatterService>();
            services.AddSingleton<BinRitobinSerializer>();
            services.AddSingleton<BinAudioEventExtractor>();
            services.AddSingleton<AudioConversionService>();
            services.AddSingleton<TroybinParser>();
            services.AddSingleton<PreloadParser>();
            services.AddSingleton<StringTableParser>();
            services.AddSingleton<LuaParser>();
            services.AddSingleton<AudioBankService>();
            services.AddSingleton<WadNodeLoaderService>();
            services.AddSingleton<WadContentProvider>();
            services.AddSingleton<WadPackagingService>();
            services.AddSingleton<ContentFormatterService>();
            services.AddSingleton<ReportGenerationService>();
            services.AddSingleton<WadComparatorService>();
            services.AddSingleton<DiffViewService>();

            // Monitor Suite & Background Orchestration Services (Phase 4)
            services.AddSingleton<PbeStatusService>();
            services.AddSingleton<BackupManager>();
            services.AddSingleton<AssetWatcherService>();
            services.AddSingleton<MonitoredFilesService>();
            services.AddSingleton<ComparisonHistoryService>();
            services.AddSingleton<RiotApiService>();
            services.AddSingleton<IAssetCatalogSource, AssetCatalogSourceService>();
            services.AddSingleton<AssetTrackerScannerService>();
            services.AddSingleton<AssetCatalogService>();
            services.AddSingleton<UpdateCheckService>();

            // Explorer, Previews, Audio Player & Export Services (Phase 6)
            services.AddSingleton<FavoritesManager>();
            services.AddSingleton<NarrativeMetadataService>();
            services.AddSingleton<WadSearchBoxService>();
            services.AddSingleton<TreeBuilderService>();
            services.AddSingleton<TreeUIManager>();
            services.AddSingleton<AudioBankLinkerService>();
            services.AddSingleton<AudioPlayerService>();
            services.AddSingleton<AssetExportService>();
            services.AddSingleton<ExtractionService>();
            services.AddSingleton<ImageMergerService>();
            services.AddSingleton<MediaTempFileStore>();
            services.AddTransient<MediaWebViewPreviewService>();
            services.AddTransient<ExplorerPreviewService>();

            // 3D Studio, VFX, Map & SKN Services (Phase 7)
            services.AddSingleton<SknLoadingService>();
            services.AddSingleton<MapAssetResolver>();
            services.AddSingleton<MapGeometryDecoder>();
            services.AddSingleton<MapMaterialParser>();
            services.AddSingleton<MapPlaceableParser>();
            services.AddSingleton<MapCharacterParser>();
            services.AddSingleton<MapParticleParser>();
            services.AddSingleton<MapParticleSystemParser>();
            services.AddSingleton<MapCharacterSkinParser>();
            services.AddSingleton<MapCharacterMeshDecoder>();
            services.AddSingleton<MapVariantParser>();
            services.AddSingleton<MapTextureLoadingService>();
            services.AddSingleton<MapCharacterLoadingService>();
            services.AddSingleton<MapSceneLoadingService>();
            services.AddSingleton<MapSceneRuntimeFactory>();
            services.AddSingleton<MapViewerSceneService>(provider => new MapViewerSceneService(
                provider.GetRequiredService<MapSceneLoadingService>(),
                provider.GetRequiredService<MapSceneRuntimeFactory>(),
                provider.GetRequiredService<MapTextureLoadingService>()));
            services.AddSingleton<ChromaLoadingService>();
            services.AddTransient<VfxLoadingService>();

            // Views (Phases 1-7)
            services.AddTransient<MainWindow>();
            services.AddTransient<HomeWindow>();
            services.AddTransient<NewsWindow>();
            services.AddTransient<HashGuessingWindow>();
            services.AddTransient<MonitorWindow>();
            services.AddTransient<ComparatorWindow>();
            services.AddTransient<ExplorerWindow>();
            services.AddTransient<ViewerWindow>();
            services.AddTransient<SettingsWindow>();
            services.AddTransient<GeneralSettingsView>();
            services.AddTransient<DefaultPathsSettingsView>();
            services.AddTransient<AdvancedSettingsView>();
            services.AddTransient<HelpWindow>();
            services.AddTransient<AboutView>();
            services.AddTransient<UpdatesView>();
            services.AddTransient<ChangelogsView>();
            services.AddTransient<DocumentationView>();
            services.AddTransient<BugReportsView>();

            // Dialogs
            services.AddTransient<ConfirmationDialog>();
            services.AddTransient<InputDialog>();
            services.AddTransient<NotificationHubWindow>();
            services.AddTransient<NotepadWindow>();
            services.AddTransient<CommitHistoryWindow>();
            services.AddTransient<UpdateModeDialog>();
            services.AddTransient<UpdateProgressWindow>();
            services.AddTransient<BackupActionDialog>();
            services.AddTransient<WadComparisonResultWindow>();
            services.AddTransient<JsonDiffWindow>();
            services.AddTransient<ImageDiffWindow>();
            services.AddTransient<SknDiffWindow>();
            services.AddTransient<ConverterWindow>();
            services.AddTransient<AudioPlayerWindow>();
            services.AddTransient<ImageMergerWindow>();
        }

        private static void SetupGlobalExceptionHandling(LogService logService, CustomMessageBoxService customMessageBoxService)
        {
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            {
                var ex = args.ExceptionObject as Exception;
                logService.LogError(ex, "An unhandled exception occurred. See application_errors.log for details.");
                customMessageBoxService.ShowError("Error", "A critical error occurred. Please check the logs for details.", MainWindowInstance);
            };
        }
    }
}
