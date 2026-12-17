using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace AssetsManager.Views.Models
{
    public class LocaleOption : INotifyPropertyChanged
    {
        private static readonly Regex LocaleTagRegex = new(@"^[a-z]{2}_[a-z]{2}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static readonly IReadOnlyList<string> DefaultPreferredCodes = new[]
        {
            "es_ES", "es_MX", "en_US", "tr_TR"
        };

        public static readonly IReadOnlyList<(string Code, string DisplayName)> BuiltInCatalog = new[]
        {
            ("en_US", "English (US)"),
            ("en_GB", "English (UK)"),
            ("en_AU", "English (Australia)"),
            ("en_PH", "English (Philippines)"),
            ("en_SG", "English (Singapore)"),
            ("es_ES", "Spanish (Spain)"),
            ("es_MX", "Spanish (Latin America)"),
            ("es_AR", "Spanish (Argentina)"),
            ("pt_BR", "Portuguese (Brazil)"),
            ("fr_FR", "French"),
            ("de_DE", "German"),
            ("it_IT", "Italian"),
            ("pl_PL", "Polish"),
            ("ro_RO", "Romanian"),
            ("hu_HU", "Hungarian"),
            ("cs_CZ", "Czech"),
            ("el_GR", "Greek"),
            ("ru_RU", "Russian"),
            ("tr_TR", "Turkish"),
            ("ar_AE", "Arabic"),
            ("ko_KR", "Korean"),
            ("ja_JP", "Japanese"),
            ("zh_CN", "Chinese (Simplified)"),
            ("zh_TW", "Chinese (Traditional)"),
            ("zh_MY", "Chinese (Malaysia)"),
            ("th_TH", "Thai"),
            ("vi_VN", "Vietnamese"),
            ("id_ID", "Indonesian"),
            ("ms_MY", "Malay")
        };

        private static readonly Dictionary<string, string> DisplayNameLookup = CreateDisplayNameLookup();

        private string _code;
        private string _displayName;
        private bool _isSelected;
        private bool _isPinned;
        private bool _isPreferred;

        public string Code
        {
            get => _code;
            set
            {
                if (_code != value)
                {
                    _code = value;
                    OnPropertyChanged();
                    if (string.IsNullOrWhiteSpace(_displayName))
                    {
                        OnPropertyChanged(nameof(DisplayName));
                    }
                }
            }
        }

        public string DisplayName
        {
            get => !string.IsNullOrWhiteSpace(_displayName) ? _displayName : GetDisplayName(_code);
            set
            {
                if (_displayName != value)
                {
                    _displayName = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsSelected
        {
            get => _isSelected;
            set
            {
                if (_isSelected != value)
                {
                    _isSelected = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsPinned
        {
            get => _isPinned;
            set
            {
                if (_isPinned != value)
                {
                    _isPinned = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsPreferred
        {
            get => _isPreferred;
            set
            {
                if (_isPreferred != value)
                {
                    _isPreferred = value;
                    OnPropertyChanged();
                }
            }
        }

        public static bool IsLocaleTag(string value)
        {
            return !string.IsNullOrWhiteSpace(value) && LocaleTagRegex.IsMatch(value.Trim());
        }

        public static string NormalizeCode(string value)
        {
            if (!IsLocaleTag(value)) return null;
            string trimmed = value.Trim();
            return $"{trimmed.Substring(0, 2).ToLowerInvariant()}_{trimmed.Substring(3, 2).ToUpperInvariant()}";
        }

        public static string GetDisplayName(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return string.Empty;
            string normalized = NormalizeCode(code) ?? code.Trim();
            if (DisplayNameLookup.TryGetValue(normalized, out string known))
            {
                return known;
            }

            try
            {
                var culture = CultureInfo.GetCultureInfo(normalized.Replace('_', '-'));
                if (!string.IsNullOrWhiteSpace(culture.EnglishName))
                {
                    return culture.EnglishName;
                }
            }
            catch
            {
            }

            return normalized;
        }

        private static Dictionary<string, string> CreateDisplayNameLookup()
        {
            var lookup = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (code, name) in BuiltInCatalog)
            {
                lookup[code] = name;
            }
            return lookup;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
