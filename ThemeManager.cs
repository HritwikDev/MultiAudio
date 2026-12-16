using System;
using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace MultiOutputAudio
{
    public enum AppTheme
    {
        Light,
        Dark
    }

    /// <summary>
    /// Loads, persists and applies the light / dark palette. The active palette is a merged
    /// ResourceDictionary; every brush in the UI is a DynamicResource, so swapping the
    /// dictionary restyles the whole window live without recreating any controls.
    /// </summary>
    public static class ThemeManager
    {
        private const string LightSource = "Themes/LightTheme.xaml";
        private const string DarkSource = "Themes/DarkTheme.xaml";

        private static string SettingsPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MultiOutputAudio",
            "theme.txt");

        /// <summary>Saved choice if there is one, otherwise whatever Windows is using.</summary>
        public static AppTheme LoadPreference()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var text = File.ReadAllText(SettingsPath).Trim();
                    if (Enum.TryParse<AppTheme>(text, ignoreCase: true, out var saved))
                        return saved;
                }
            }
            catch
            {
                // A missing or unreadable preference file should never stop the app from starting.
            }

            return GetSystemTheme();
        }

        public static AppTheme GetSystemTheme()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                if (key?.GetValue("AppsUseLightTheme") is int light)
                    return light == 0 ? AppTheme.Dark : AppTheme.Light;
            }
            catch
            {
                // Registry access can be blocked by policy; light is a safe default.
            }

            return AppTheme.Light;
        }

        public static void SavePreference(AppTheme theme)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
                File.WriteAllText(SettingsPath, theme.ToString());
            }
            catch
            {
                // Persisting the preference is best-effort.
            }
        }

        public static void Apply(AppTheme theme)
        {
            var app = Application.Current;
            if (app == null) return;

            var replacement = new ResourceDictionary
            {
                Source = new Uri(theme == AppTheme.Dark ? DarkSource : LightSource, UriKind.Relative)
            };

            var merged = app.Resources.MergedDictionaries;
            for (var i = 0; i < merged.Count; i++)
            {
                var source = merged[i].Source?.OriginalString ?? string.Empty;
                if (source.EndsWith("LightTheme.xaml", StringComparison.OrdinalIgnoreCase) ||
                    source.EndsWith("DarkTheme.xaml", StringComparison.OrdinalIgnoreCase))
                {
                    merged[i] = replacement;
                    return;
                }
            }

            // Fallback for the very first apply if App.xaml did not merge a palette.
            merged.Insert(0, replacement);
        }
    }
}
