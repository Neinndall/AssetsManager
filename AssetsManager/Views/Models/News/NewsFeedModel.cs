using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Avalonia.Media;
using AssetsManager.Utils.Framework;

namespace AssetsManager.Views.Models.News
{
    public class NewsFeedModel : INotifyPropertyChanged
    {
        public ObservableRangeCollection<NewsItemModel> Items { get; } = new();

        public List<NewsCategoryOption> Categories { get; } = new()
        {
            new NewsCategoryOption { Category = NewsCategory.AllNews, Name = "All News", Accent = BrushFromHex("#38BDF8") },
            new NewsCategoryOption { Category = NewsCategory.GameUpdates, Name = "Game Updates", Accent = BrushFromHex("#34D399") },
            new NewsCategoryOption { Category = NewsCategory.Esports, Name = "Esports", Accent = BrushFromHex("#F59E0B") },
            new NewsCategoryOption { Category = NewsCategory.Dev, Name = "Dev News", Accent = BrushFromHex("#60A5FA") },
            new NewsCategoryOption { Category = NewsCategory.Media, Name = "Media", Accent = BrushFromHex("#F43F5E") },
            new NewsCategoryOption { Category = NewsCategory.Community, Name = "Community", Accent = BrushFromHex("#818CF8") },
            new NewsCategoryOption { Category = NewsCategory.Merch, Name = "Merch", Accent = BrushFromHex("#2DD4BF") }
        };

        private NewsCategoryOption _selectedCategory;
        public NewsCategoryOption SelectedCategory
        {
            get => _selectedCategory;
            set => SetProperty(ref _selectedCategory, value);
        }

        private bool _isBusy;
        public bool IsBusy
        {
            get => _isBusy;
            set { if (SetProperty(ref _isBusy, value)) OnPropertyChanged(nameof(ShowEmptyState)); }
        }

        private bool _hasError;
        public bool HasError
        {
            get => _hasError;
            set { if (SetProperty(ref _hasError, value)) OnPropertyChanged(nameof(ShowEmptyState)); }
        }

        private string _errorMessage;
        public string ErrorMessage
        {
            get => _errorMessage;
            set => SetProperty(ref _errorMessage, value);
        }

        private NewsItemModel _selectedArticle;
        public NewsItemModel SelectedArticle
        {
            get => _selectedArticle;
            set => SetProperty(ref _selectedArticle, value);
        }

        private bool _isDetailVisible;
        public bool IsDetailVisible
        {
            get => _isDetailVisible;
            set
            {
                if (SetProperty(ref _isDetailVisible, value))
                    OnPropertyChanged(nameof(IsFeedVisible));
            }
        }

        public bool IsFeedVisible => !IsDetailVisible;

        private string _fullArticleText;
        public string FullArticleText
        {
            get => _fullArticleText;
            set => SetProperty(ref _fullArticleText, value);
        }

        private string _fullArticleHtml;
        public string FullArticleHtml
        {
            get => _fullArticleHtml;
            set => SetProperty(ref _fullArticleHtml, value);
        }

        private bool _isLoadingFullArticle;
        public bool IsLoadingFullArticle
        {
            get => _isLoadingFullArticle;
            set => SetProperty(ref _isLoadingFullArticle, value);
        }

        private string _fullArticleBanner;
        public string FullArticleBanner
        {
            get => _fullArticleBanner;
            set => SetProperty(ref _fullArticleBanner, value);
        }

        private List<string> _fullArticleAuthors = new();
        public List<string> FullArticleAuthors
        {
            get => _fullArticleAuthors;
            set => SetProperty(ref _fullArticleAuthors, value ?? new List<string>());
        }

        public int TotalCount => Items.Count;
        public bool ShowEmptyState => !IsBusy && !HasError && Items.Count == 0;

        private string _emptyStateTitle = "NO NEWS AVAILABLE";
        public string EmptyStateTitle
        {
            get => _emptyStateTitle;
            set => SetProperty(ref _emptyStateTitle, value);
        }

        private string _emptyStateHint = "Select a category or press refresh to load the latest articles.";
        public string EmptyStateHint
        {
            get => _emptyStateHint;
            set => SetProperty(ref _emptyStateHint, value);
        }

        public void SetItems(IEnumerable<NewsItemModel> items)
        {
            Items.ReplaceRange(items);
            OnPropertyChanged(nameof(TotalCount));
            OnPropertyChanged(nameof(ShowEmptyState));
        }

        private static IBrush BrushFromHex(string hex) => new SolidColorBrush(Color.Parse(hex));

        public event PropertyChangedEventHandler PropertyChanged;
        protected void OnPropertyChanged([CallerMemberName] string propertyName = null)
            => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string propertyName = null)
        {
            if (EqualityComparer<T>.Default.Equals(field, value)) return false;
            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }
    }
}
