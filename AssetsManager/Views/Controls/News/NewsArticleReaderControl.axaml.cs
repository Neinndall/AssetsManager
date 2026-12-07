using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using AssetsManager.Utils;
using AssetsManager.Views.Models.News;

namespace AssetsManager.Views.Controls.News
{
    public partial class NewsArticleReaderControl : UserControl
    {
        public event EventHandler BackRequested;

        private NewsFeedModel _model;
        private string _lastRenderedHtml;

        private static readonly Regex BlockRegex = new(
            @"<(?<tag>h[1-4]|p|li|blockquote|img)\b[^>]*?(?:src=[""'](?<src>[^""']+)[""'][^>]*?)?(?:>(?<content>[\s\S]*?)</\k<tag>>|/?>)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex StripTagsRegex = new(@"<[^>]+>", RegexOptions.Compiled);

        public NewsArticleReaderControl()
        {
            InitializeComponent();
            DataContextChanged += OnDataContextChanged;
        }

        private void OnDataContextChanged(object sender, EventArgs e)
        {
            if (_model != null) _model.PropertyChanged -= Model_PropertyChanged;
            _model = DataContext as NewsFeedModel;
            if (_model != null)
            {
                _model.PropertyChanged += Model_PropertyChanged;
                RefreshLayout();
            }
        }

        private void Model_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(NewsFeedModel.IsDetailVisible):
                case nameof(NewsFeedModel.IsLoadingFullArticle):
                case nameof(NewsFeedModel.FullArticleHtml):
                case nameof(NewsFeedModel.FullArticleText):
                case nameof(NewsFeedModel.FullArticleBanner):
                case nameof(NewsFeedModel.FullArticleAuthors):
                case nameof(NewsFeedModel.SelectedArticle):
                    RefreshLayout();
                    break;
            }
        }

        private async void RefreshLayout()
        {
            if (_model == null || !_model.IsDetailVisible || _model.SelectedArticle == null)
            {
                LoadingOverlay.IsVisible = false;
                return;
            }

            var article = _model.SelectedArticle;
            bool isVideo = article.IsVideo || article.IsVideoLink;

            TitleText.Text = article.Title ?? "";
            CategoryText.Text = string.IsNullOrWhiteSpace(article.CategoryTitle) ? "NEWS" : article.CategoryTitle.ToUpperInvariant();
            CategoryText.Foreground = article.CategoryBrush;
            DateText.Text = article.PublishedAt != DateTime.MinValue ? article.PublishedAt.ToString("dd MMM yyyy") : "";
            AuthorsText.Text = _model.FullArticleAuthors?.Count > 0 ? $"By {string.Join(", ", _model.FullArticleAuthors)}" : "";
            OpenBrowserButton.IsVisible = !string.IsNullOrWhiteSpace(article.ActionUrl);

            string bannerUrl = !string.IsNullOrWhiteSpace(_model.FullArticleBanner) ? _model.FullArticleBanner : article.ImageUrl;
            if (!string.IsNullOrWhiteSpace(bannerUrl))
            {
                BannerBorder.IsVisible = true;
                var bmp = await RemoteImageLoader.LoadBitmapAsync(bannerUrl);
                if (bmp != null) BannerImage.Source = bmp;
            }
            else
            {
                BannerBorder.IsVisible = false;
                BannerImage.Source = null;
            }

            if (_model.IsLoadingFullArticle)
            {
                LoadingOverlay.IsVisible = true;
                VideoPanel.IsVisible = false;
                ArticleBlocksPanel.IsVisible = false;
                PlainTextPanel.IsVisible = false;
                return;
            }

            LoadingOverlay.IsVisible = false;

            if (isVideo)
            {
                VideoPanel.IsVisible = true;
                VideoDescriptionText.Text = article.DescriptionDisplay;
                ArticleBlocksPanel.IsVisible = false;
                PlainTextPanel.IsVisible = false;
                ArticleScrollViewer.ScrollToHome();
                return;
            }

            VideoPanel.IsVisible = false;

            string html = _model.FullArticleHtml;
            if (!string.IsNullOrWhiteSpace(html))
            {
                PlainTextPanel.IsVisible = false;
                ArticleBlocksPanel.IsVisible = true;
                if (!string.Equals(_lastRenderedHtml, html, StringComparison.Ordinal))
                {
                    _lastRenderedHtml = html;
                    RenderHtmlBlocks(html);
                    ArticleScrollViewer.ScrollToHome();
                }
            }
            else
            {
                ArticleBlocksPanel.IsVisible = false;
                PlainTextPanel.IsVisible = true;
                PlainTextBlock.Text = !string.IsNullOrWhiteSpace(_model.FullArticleText)
                    ? _model.FullArticleText
                    : article.DescriptionDisplay;
                ArticleScrollViewer.ScrollToHome();
            }
        }

        private void RenderHtmlBlocks(string html)
        {
            ArticleBlocksPanel.Children.Clear();
            var matches = BlockRegex.Matches(html);
            var seen = new HashSet<string>(StringComparer.Ordinal);

            foreach (Match m in matches)
            {
                string tag = m.Groups["tag"].Value.ToLowerInvariant();
                if (tag == "img")
                {
                    string src = m.Groups["src"].Value;
                    if (!string.IsNullOrWhiteSpace(src))
                    {
                        if (src.StartsWith("//", StringComparison.Ordinal)) src = "https:" + src;
                        var img = new Image { Stretch = Stretch.Uniform, MaxHeight = 420 };
                        RemoteImageLoader.SetSourceUrl(img, src);
                        var imgHost = new Grid { Margin = new Thickness(0, 6) };
                        imgHost.Children.Add(new Border
                        {
                            Background = new SolidColorBrush(Color.Parse("#0B0F15")),
                            CornerRadius = new CornerRadius(8),
                            ClipToBounds = true,
                            Child = img
                        });
                        imgHost.Children.Add(new Border
                        {
                            IsHitTestVisible = false,
                            CornerRadius = new CornerRadius(8),
                            BorderBrush = new SolidColorBrush(Color.Parse("#1C2433")),
                            BorderThickness = new Thickness(1)
                        });
                        ArticleBlocksPanel.Children.Add(imgHost);
                    }
                    continue;
                }

                string rawText = WebUtility.HtmlDecode(StripTagsRegex.Replace(m.Groups["content"].Value, "")).Trim();
                if (string.IsNullOrWhiteSpace(rawText)) continue;
                if (!seen.Add($"{tag}:{rawText}")) continue;

                switch (tag)
                {
                    case "h1":
                    case "h2":
                        ArticleBlocksPanel.Children.Add(new TextBlock
                        {
                            Text = rawText,
                            FontSize = tag == "h1" ? 20 : 17,
                            FontWeight = FontWeight.Bold,
                            Foreground = new SolidColorBrush(Color.Parse("#F1F5F9")),
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 10, 0, 2)
                        });
                        break;
                    case "h3":
                    case "h4":
                        ArticleBlocksPanel.Children.Add(new TextBlock
                        {
                            Text = rawText,
                            FontSize = 14.5,
                            FontWeight = FontWeight.SemiBold,
                            Foreground = new SolidColorBrush(Color.Parse("#38BDF8")),
                            TextWrapping = TextWrapping.Wrap,
                            Margin = new Thickness(0, 8, 0, 2)
                        });
                        break;
                    case "li":
                        ArticleBlocksPanel.Children.Add(new StackPanel
                        {
                            Orientation = Avalonia.Layout.Orientation.Horizontal,
                            Spacing = 8,
                            Margin = new Thickness(12, 1, 0, 1),
                            Children =
                            {
                                new TextBlock { Text = "•", Foreground = new SolidColorBrush(Color.Parse("#38BDF8")), FontWeight = FontWeight.Bold },
                                new TextBlock { Text = rawText, FontSize = 13.5, Foreground = new SolidColorBrush(Color.Parse("#CBD5E1")), TextWrapping = TextWrapping.Wrap, LineHeight = 21 }
                            }
                        });
                        break;
                    case "blockquote":
                        ArticleBlocksPanel.Children.Add(new Border
                        {
                            Background = new SolidColorBrush(Color.Parse("#0E1420")),
                            BorderBrush = new SolidColorBrush(Color.Parse("#38BDF8")),
                            BorderThickness = new Thickness(3, 0, 0, 0),
                            CornerRadius = new CornerRadius(4),
                            Padding = new Thickness(14, 10),
                            Margin = new Thickness(0, 4),
                            Child = new TextBlock
                            {
                                Text = rawText,
                                FontSize = 13,
                                FontStyle = FontStyle.Italic,
                                Foreground = new SolidColorBrush(Color.Parse("#94A3B8")),
                                TextWrapping = TextWrapping.Wrap,
                                LineHeight = 20
                            }
                        });
                        break;
                    default:
                        ArticleBlocksPanel.Children.Add(new TextBlock
                        {
                            Text = rawText,
                            FontSize = 13.5,
                            Foreground = new SolidColorBrush(Color.Parse("#CBD5E1")),
                            TextWrapping = TextWrapping.Wrap,
                            LineHeight = 22
                        });
                        break;
                }
            }

            if (ArticleBlocksPanel.Children.Count == 0)
            {
                string plain = WebUtility.HtmlDecode(StripTagsRegex.Replace(html, " ")).Trim();
                ArticleBlocksPanel.Children.Add(new TextBlock
                {
                    Text = plain,
                    FontSize = 13.5,
                    Foreground = new SolidColorBrush(Color.Parse("#CBD5E1")),
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 22
                });
            }
        }

        private void Back_Click(object sender, RoutedEventArgs e)
        {
            _lastRenderedHtml = null;
            BackRequested?.Invoke(this, EventArgs.Empty);
        }

        private void OpenInBrowser_Click(object sender, RoutedEventArgs e)
        {
            string url = _model?.SelectedArticle?.ActionUrl;
            if (!string.IsNullOrWhiteSpace(url))
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
        }
    }
}
