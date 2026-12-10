using Microsoft.Extensions.DependencyInjection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using AssetsManager.Views.Help;

namespace AssetsManager.Views
{
    public partial class HelpWindow : Window
    {
        private readonly AboutView _aboutView;
        private readonly UpdatesView _updatesView;
        private readonly ChangelogsView _changelogsView;
        private readonly DocumentationView _documentationView;
        private readonly BugReportsView _bugReportsView;
        private readonly Button[] _navButtons;

        public HelpWindow() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public HelpWindow(
            AboutView aboutView,
            UpdatesView updatesView,
            ChangelogsView changelogsView,
            DocumentationView documentationView,
            BugReportsView bugReportsView)
        {
            InitializeComponent();

            _aboutView = aboutView;
            _updatesView = updatesView;
            _changelogsView = changelogsView;
            _documentationView = documentationView;
            _bugReportsView = bugReportsView;

            _navButtons = new[]
            {
                NavAboutButton,
                NavUpdatesButton,
                NavChangelogsButton,
                NavDocsButton,
                NavBugsButton
            };

            SelectTab(NavAboutButton, _aboutView);
        }

        private void SelectTab(Button activeButton, UserControl view)
        {
            foreach (var btn in _navButtons)
            {
                if (btn == activeButton)
                {
                    if (!btn.Classes.Contains("active")) btn.Classes.Add("active");
                }
                else
                {
                    btn.Classes.Remove("active");
                }
            }

            HelpContentArea.Content = view;
            HelpScrollViewer?.ScrollToHome();
        }

        private void NavAbout_Click(object sender, RoutedEventArgs e) => SelectTab(NavAboutButton, _aboutView);
        private void NavUpdates_Click(object sender, RoutedEventArgs e) => SelectTab(NavUpdatesButton, _updatesView);
        private void NavChangelogs_Click(object sender, RoutedEventArgs e) => SelectTab(NavChangelogsButton, _changelogsView);
        private void NavDocs_Click(object sender, RoutedEventArgs e) => SelectTab(NavDocsButton, _documentationView);
        private void NavBugs_Click(object sender, RoutedEventArgs e) => SelectTab(NavBugsButton, _bugReportsView);
        private void BtnClose_Click(object sender, RoutedEventArgs e) => Close();
    }
}
