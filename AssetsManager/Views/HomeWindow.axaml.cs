using System;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using AssetsManager.Services.Core;
using AssetsManager.Utils;
using AssetsManager.Views.Dialogs;
using AssetsManager.Views.Models.Home;

namespace AssetsManager.Views
{
    public partial class HomeWindow : UserControl
    {
        public MainWindow ParentWindow { get; set; }

        private readonly IServiceProvider _serviceProvider;
        private readonly CustomMessageBoxService _messageBoxService;
        private readonly HomeModel _model;

        private static readonly IBrush GreenBg = new SolidColorBrush(Color.Parse("#0D2620"));
        private static readonly IBrush GreenBorder = new SolidColorBrush(Color.Parse("#145344"));
        private static readonly IBrush GreenFg = new SolidColorBrush(Color.Parse("#34D399"));

        private static readonly IBrush AmberBg = new SolidColorBrush(Color.Parse("#241B10"));
        private static readonly IBrush AmberBorder = new SolidColorBrush(Color.Parse("#78350F"));
        private static readonly IBrush AmberFg = new SolidColorBrush(Color.Parse("#F59E0B"));

        public HomeWindow() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public HomeWindow(
            IServiceProvider serviceProvider,
            AppSettings appSettings,
            DirectoriesCreator directoriesCreator,
            CustomMessageBoxService messageBoxService)
        {
            InitializeComponent();

            _serviceProvider = serviceProvider;
            _messageBoxService = messageBoxService;
            _model = new HomeModel(appSettings, directoriesCreator);
            DataContext = _model;

            _model.PropertyChanged += OnModelPropertyChanged;
            DetachedFromVisualTree += HomeWindow_Detached;

            UpdateBadges();
        }

        private void OnModelPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (Dispatcher.UIThread.CheckAccess())
                UpdateBadges();
            else
                Dispatcher.UIThread.Post(UpdateBadges);
        }

        private void UpdateBadges()
        {
            ApplyBadge(PbeBadge, PbeBadgeText, PbeDot, _model.IsPbeConfigured, "READY", "SETUP");
            ApplyBadge(LiveBadge, LiveBadgeText, LiveDot, _model.IsLiveConfigured, "READY", "SETUP");
            ApplyBadge(LocalBadge, LocalBadgeText, LocalDot, _model.IsLocalConfigured, "READY", "MISSING");
        }

        private static void ApplyBadge(Border badge, TextBlock text, Avalonia.Controls.Shapes.Ellipse dot, bool isReady, string readyLabel, string missingLabel)
        {
            badge.Background = isReady ? GreenBg : AmberBg;
            badge.BorderBrush = isReady ? GreenBorder : AmberBorder;
            text.Foreground = isReady ? GreenFg : AmberFg;
            text.Text = isReady ? readyLabel : missingLabel;
            dot.Fill = isReady ? GreenFg : AmberFg;
        }

        private void HomeWindow_Detached(object sender, Avalonia.VisualTreeAttachmentEventArgs e)
        {
            DetachedFromVisualTree -= HomeWindow_Detached;
            _model.PropertyChanged -= OnModelPropertyChanged;
            _model.Dispose();
        }

        private void ModuleCard_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string destination && ParentWindow != null)
            {
                ParentWindow.NavigateTo(destination);
            }
        }

        private void OpenSettings_Click(object sender, RoutedEventArgs e)
        {
            ParentWindow?.NavigateTo("Settings");
        }

        private void Notepad_Click(object sender, RoutedEventArgs e)
        {
            var notepad = _serviceProvider.GetRequiredService<NotepadWindow>();
            if (ParentWindow != null) notepad.Show(ParentWindow);
            else notepad.Show();
        }

        private void AudioPlayer_Click(object sender, RoutedEventArgs e)
        {
            var audioPlayer = _serviceProvider.GetRequiredService<AudioPlayerWindow>();
            if (ParentWindow != null) audioPlayer.Show(ParentWindow);
            else audioPlayer.Show();
        }

        private void Converter_Click(object sender, RoutedEventArgs e)
        {
            var converter = _serviceProvider.GetRequiredService<ConverterWindow>();
            if (ParentWindow != null) converter.Show(ParentWindow);
            else converter.Show();
        }
    }
}
