using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using AssetsManager.Services.Core;
using AssetsManager.Views.Models.Help;
using Material.Icons;

namespace AssetsManager.Views.Help
{
    public partial class ChangelogsView : UserControl
    {
        private readonly LogService _logService;
        private List<ChangelogVersion> _allVersions = new();

        public ChangelogsView() { InitializeComponent(); }

        [ActivatorUtilitiesConstructor]
        public ChangelogsView(LogService logService)
        {
            _logService = logService;
            InitializeComponent();
            LoadChangelogs();
        }

        private void LoadChangelogs()
        {
            try
            {
                var changelogText = LoadEmbeddedChangelog();
                _allVersions = ParseChangelog(changelogText);

                if (_allVersions.Count > 0)
                {
                    _allVersions[0].IsLatest = true;
                    _allVersions[0].IsExpanded = true;
                }

                ChangelogItemsControl.ItemsSource = _allVersions;
            }
            catch (Exception ex)
            {
                _logService.LogError(ex, "Failed to load or parse CHANGELOG.md.");
            }
        }

        private void ToggleVersion_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is ChangelogVersion version)
            {
                version.IsExpanded = !version.IsExpanded;
            }
        }

        private void ExpandAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var v in _allVersions) v.IsExpanded = true;
        }

        private void CollapseAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var v in _allVersions) v.IsExpanded = false;
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string query = SearchBox?.Text?.Trim();
            if (string.IsNullOrEmpty(query))
            {
                ChangelogItemsControl.ItemsSource = _allVersions;
                return;
            }

            var filtered = _allVersions.Where(v =>
                (v.Version?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (v.UpdateType?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (v.UpdateDescription?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                v.Groups.Any(g =>
                    (g.Title?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                    g.Changes.Any(c => c.Text?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)))
                .ToList();

            foreach (var v in filtered) v.IsExpanded = true;
            ChangelogItemsControl.ItemsSource = filtered;
        }

        private static string LoadEmbeddedChangelog()
        {
            var assembly = Assembly.GetExecutingAssembly();
            const string resourceName = "AssetsManager.CHANGELOG.md";
            using Stream stream = assembly.GetManifestResourceStream(resourceName);
            if (stream == null) return string.Empty;
            using StreamReader reader = new(stream);
            return reader.ReadToEnd();
        }

        private static List<ChangelogVersion> ParseChangelog(string changelogText)
        {
            var versions = new List<ChangelogVersion>();
            if (string.IsNullOrWhiteSpace(changelogText)) return versions;

            var lines = changelogText.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
            ChangelogVersion currentVersion = null;
            ChangeGroup currentGroup = null;
            bool isCollectingDescription = false;
            string accumulatedDescription = "";

            foreach (var line in lines)
            {
                var trimmedLine = line.Trim();

                if (line.StartsWith("AssetsManager - League of Legends |"))
                {
                    if (currentVersion != null && !string.IsNullOrWhiteSpace(accumulatedDescription))
                        currentVersion.UpdateDescription = accumulatedDescription.Trim();

                    string verStr = trimmedLine.Split('|').Last().Trim();
                    var typeInfo = DetermineUpdateType(verStr);
                    currentVersion = new ChangelogVersion
                    {
                        Version = verStr,
                        UpdateType = typeInfo.Type,
                        UpdateTypeColor = typeInfo.Color,
                        UpdateTypeBackground = typeInfo.Background
                    };

                    versions.Add(currentVersion);
                    currentGroup = null;
                    isCollectingDescription = true;
                    accumulatedDescription = "";
                    continue;
                }

                if (currentVersion == null) continue;
                if (trimmedLine.StartsWith(">>>>>")) { isCollectingDescription = false; continue; }

                if (string.IsNullOrWhiteSpace(trimmedLine))
                {
                    if (isCollectingDescription && !string.IsNullOrEmpty(accumulatedDescription))
                        accumulatedDescription += "\n\n";
                    continue;
                }

                if (!trimmedLine.StartsWith("*") && !trimmedLine.StartsWith("-"))
                {
                    string titleLower = trimmedLine.ToLowerInvariant();

                    if (trimmedLine.Length < 40 && titleLower.Contains("update") && (titleLower.Contains("major") || titleLower.Contains("medium") || titleLower.Contains("hotfix")))
                    {
                        if (titleLower.Contains("major"))
                        {
                            currentVersion.UpdateType = "MAJOR UPDATE";
                            currentVersion.UpdateTypeColor = new SolidColorBrush(Color.Parse("#F87171"));
                            currentVersion.UpdateTypeBackground = new SolidColorBrush(Color.Parse("#28121B"));
                        }
                        else if (titleLower.Contains("medium"))
                        {
                            currentVersion.UpdateType = "MEDIUM UPDATE";
                            currentVersion.UpdateTypeColor = new SolidColorBrush(Color.Parse("#38BDF8"));
                            currentVersion.UpdateTypeBackground = new SolidColorBrush(Color.Parse("#0E2438"));
                        }
                        else if (titleLower.Contains("hotfix"))
                        {
                            currentVersion.UpdateType = "HOTFIX UPDATE";
                            currentVersion.UpdateTypeColor = new SolidColorBrush(Color.Parse("#F59E0B"));
                            currentVersion.UpdateTypeBackground = new SolidColorBrush(Color.Parse("#241D0E"));
                        }
                        continue;
                    }

                    bool isGroupTitle = titleLower is "new features" or "improvements" or "bug fixes" or "changes";
                    if (isGroupTitle)
                    {
                        if (isCollectingDescription)
                        {
                            currentVersion.UpdateDescription = accumulatedDescription.Trim();
                            isCollectingDescription = false;
                        }

                        currentGroup = new ChangeGroup { Title = trimmedLine };
                        if (titleLower.Contains("new features")) { currentGroup.Icon = MaterialIconKind.PlusCircleOutline; currentGroup.IconColor = new SolidColorBrush(Color.Parse("#34D399")); }
                        else if (titleLower.Contains("improvements")) { currentGroup.Icon = MaterialIconKind.TrendingUp; currentGroup.IconColor = new SolidColorBrush(Color.Parse("#38BDF8")); }
                        else if (titleLower.Contains("bug fixes")) { currentGroup.Icon = MaterialIconKind.BugOutline; currentGroup.IconColor = new SolidColorBrush(Color.Parse("#F87171")); }
                        else if (titleLower.Contains("changes")) { currentGroup.Icon = MaterialIconKind.Update; currentGroup.IconColor = new SolidColorBrush(Color.Parse("#A3E635")); }
                        else { currentGroup.Icon = MaterialIconKind.InformationOutline; currentGroup.IconColor = new SolidColorBrush(Color.Parse("#94A3B8")); }

                        currentVersion.Groups.Add(currentGroup);
                        continue;
                    }

                    if (isCollectingDescription)
                    {
                        if (!string.IsNullOrEmpty(accumulatedDescription) && !accumulatedDescription.EndsWith("\n\n"))
                            accumulatedDescription += " ";
                        accumulatedDescription += trimmedLine;
                        continue;
                    }
                }

                if (currentGroup != null)
                {
                    int spaces = line.TakeWhile(c => c == ' ').Count();
                    int indentation = spaces / 2;

                    var item = new ChangeItem { IndentationLevel = indentation };
                    if (trimmedLine.StartsWith("-"))
                    {
                        item.IsSubheading = indentation <= 1;
                        item.Text = trimmedLine.Substring(1).Trim();
                    }
                    else if (trimmedLine.StartsWith("*"))
                    {
                        item.IsDescription = false;
                        item.Text = trimmedLine.Substring(1).Trim();
                    }
                    else
                    {
                        item.IsDescription = true;
                        item.Text = trimmedLine;
                        item.IndentationLevel += 1;
                    }
                    currentGroup.Changes.Add(item);
                }
            }

            if (currentVersion != null && isCollectingDescription && !string.IsNullOrWhiteSpace(accumulatedDescription))
                currentVersion.UpdateDescription = accumulatedDescription.Trim();

            return versions;
        }

        private static (string Type, IBrush Color, IBrush Background) DetermineUpdateType(string version)
        {
            version = version.ToLowerInvariant().Replace("v", "");
            var parts = version.Split('.');
            if (parts.Length < 2)
                return ("UPDATE", new SolidColorBrush(Avalonia.Media.Color.Parse("#94A3B8")), new SolidColorBrush(Avalonia.Media.Color.Parse("#141B29")));

            _ = int.TryParse(parts[0], out _);
            _ = int.TryParse(parts[1], out _);
            int build = parts.Length > 2 && int.TryParse(parts[2], out var b) ? b : 0;
            int revision = parts.Length > 3 && int.TryParse(parts[3], out var r) ? r : 0;

            if (revision > 0)
                return ("HOTFIX UPDATE", new SolidColorBrush(Avalonia.Media.Color.Parse("#F59E0B")), new SolidColorBrush(Avalonia.Media.Color.Parse("#241D0E")));
            if (build > 0)
                return ("MEDIUM UPDATE", new SolidColorBrush(Avalonia.Media.Color.Parse("#38BDF8")), new SolidColorBrush(Avalonia.Media.Color.Parse("#0E2438")));
            return ("MAJOR UPDATE", new SolidColorBrush(Avalonia.Media.Color.Parse("#F87171")), new SolidColorBrush(Avalonia.Media.Color.Parse("#28121B")));
        }
    }
}
