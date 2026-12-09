using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using SWSpec.Core.Configuration;

namespace SWSpec.UI.Services;

/// <summary>
/// Перечисление базовых режимов тем интерфейса.
/// </summary>
public enum AppTheme
{
    Light,
    Dark,
    System
}

/// <summary>
/// Сервис динамического управления цветовыми темами интерфейса:
/// поддерживает встроенные темы (Dark / Light / System), популярные пресеты из config/themes/*.json
/// и пользовательские темы из %LOCALAPPDATA%\SWSpec\themes\*.json.
/// </summary>
public sealed class ThemeManager
{
    private static readonly Lazy<ThemeManager> _instance = new(() => new ThemeManager());

    private const string LightThemeUri = "pack://application:,,,/SWSpec.UI;component/Themes/LightTheme.xaml";
    private const string DarkThemeUri = "pack://application:,,,/SWSpec.UI;component/Themes/DarkTheme.xaml";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true
    };

    private AppTheme _currentTheme = AppTheme.Dark;
    private string _currentThemeName = "Dark";
    private ResourceDictionary? _activeThemeDict;

    private ThemeManager()
    {
    }

    public static ThemeManager Instance => _instance.Value;

    public AppTheme CurrentTheme => _currentTheme;

    public string CurrentThemeName => _currentThemeName;

    public event EventHandler<AppTheme>? ThemeChanged;

    /// <summary>
    /// Возвращает каталог пользовательских тем (%LOCALAPPDATA%\SWSpec\themes).
    /// </summary>
    public static string GetUserThemesDirectory()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SWSpec",
            "themes");
        if (!Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }
        return dir;
    }

    /// <summary>
    /// Создаёт пример файла пользовательской темы, если пользовательских тем ещё нет.
    /// </summary>
    public static void EnsureUserThemeTemplate()
    {
        var dir = GetUserThemesDirectory();
        var templatePath = Path.Combine(dir, "custom_example.json");
        if (File.Exists(templatePath)) return;

        var sample = new ColorThemeDefinition
        {
            Id = "custom-example",
            Name = "Custom Example",
            IsDark = true,
            Colors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Brush.Window.Background"] = "#181A1F",
                ["Brush.Surface.Background"] = "#21242B",
                ["Brush.Toolbar.Background"] = "#21242B",
                ["Brush.Surface.Border"] = "#323642",
                ["Brush.Text.Primary"] = "#F1F5F9",
                ["Brush.Text.Secondary"] = "#94A3B8",
                ["Brush.Text.Muted"] = "#64748B",
                ["Brush.Accent"] = "#38BDF8",
                ["Brush.Accent.Hover"] = "#7DD3FC",
                ["Brush.Accent.Foreground"] = "#0F172A"
            }
        };

        try
        {
            var json = JsonSerializer.Serialize(sample, JsonOptions);
            File.WriteAllText(templatePath, json, new UTF8Encoding(false));
        }
        catch { }
    }

    /// <summary>
    /// Возвращает список всех доступных тем: базовые + из config/themes + пользовательские.
    /// </summary>
    public IReadOnlyList<ColorThemeDefinition> GetAvailableThemes()
    {
        var result = new List<ColorThemeDefinition>
        {
            new() { Id = "dark", Name = "Dark", IsDark = true },
            new() { Id = "light", Name = "Light", IsDark = false }
        };

        var byId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["dark"] = 0,
            ["light"] = 1
        };

        void LoadFromDirectory(string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return;

            foreach (var file in Directory.EnumerateFiles(dir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var json = File.ReadAllText(file, Encoding.UTF8);
                    var def = JsonSerializer.Deserialize<ColorThemeDefinition>(json, JsonOptions);
                    if (def == null || string.IsNullOrWhiteSpace(def.Name) || def.Colors.Count == 0)
                    {
                        continue;
                    }

                    if (string.IsNullOrWhiteSpace(def.Id))
                    {
                        def.Id = Path.GetFileNameWithoutExtension(file);
                    }

                    if (byId.TryGetValue(def.Id, out var existingIdx))
                    {
                        result[existingIdx] = def;
                    }
                    else
                    {
                        byId[def.Id] = result.Count;
                        result.Add(def);
                    }
                }
                catch
                {
                    // Некорректный JSON пользовательской темы не должен ломать приложение
                }
            }
        }

        LoadFromDirectory(FindBundledThemesDirectory());
        LoadFromDirectory(GetUserThemesDirectory());

        return result;
    }

    public void SetTheme(AppTheme theme)
    {
        var effectiveTheme = theme == AppTheme.System ? DetectSystemTheme() : theme;
        var targetUriString = effectiveTheme == AppTheme.Light ? LightThemeUri : DarkThemeUri;
        var newDict = new ResourceDictionary { Source = new Uri(targetUriString, UriKind.Absolute) };

        ApplyThemeDictionary(newDict, isDark: effectiveTheme == AppTheme.Dark);

        _currentTheme = theme;
        _currentThemeName = effectiveTheme == AppTheme.Light ? "Light" : "Dark";
        ThemeChanged?.Invoke(this, _currentTheme);
    }

    /// <summary>
    /// Применяет тему по её имени или идентификатору (поддерживаются Dark/Light/System и JSON-темы).
    /// </summary>
    public bool SetThemeByName(string? themeName)
    {
        if (string.IsNullOrWhiteSpace(themeName))
        {
            SetTheme(AppTheme.Dark);
            return false;
        }

        var trimmed = themeName.Trim();
        if (string.Equals(trimmed, "Dark", StringComparison.OrdinalIgnoreCase))
        {
            SetTheme(AppTheme.Dark);
            return true;
        }
        if (string.Equals(trimmed, "Light", StringComparison.OrdinalIgnoreCase))
        {
            SetTheme(AppTheme.Light);
            return true;
        }
        if (string.Equals(trimmed, "System", StringComparison.OrdinalIgnoreCase))
        {
            SetTheme(AppTheme.System);
            return true;
        }

        var match = GetAvailableThemes().FirstOrDefault(t =>
            string.Equals(t.Name, trimmed, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t.Id, trimmed, StringComparison.OrdinalIgnoreCase));

        if (match == null)
        {
            SetTheme(AppTheme.Dark);
            return false;
        }

        var baseUri = match.IsDark ? DarkThemeUri : LightThemeUri;
        var dict = new ResourceDictionary { Source = new Uri(baseUri, UriKind.Absolute) };

        foreach (var kv in match.Colors)
        {
            if (string.IsNullOrWhiteSpace(kv.Key) || string.IsNullOrWhiteSpace(kv.Value))
            {
                continue;
            }

            try
            {
                var color = (Color)ColorConverter.ConvertFromString(kv.Value.Trim());
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                dict[kv.Key] = brush;
            }
            catch
            {
                // Некорректный hex-код цвета пропускаем, остаётся базовый из Dark/Light
            }
        }

        ApplyThemeDictionary(dict, isDark: match.IsDark);

        _currentTheme = match.IsDark ? AppTheme.Dark : AppTheme.Light;
        _currentThemeName = match.Name;
        ThemeChanged?.Invoke(this, _currentTheme);
        return true;
    }

    private void ApplyThemeDictionary(ResourceDictionary newDict, bool isDark)
    {
        var app = Application.Current;
        if (app == null) return;

        var dictionaries = app.Resources.MergedDictionaries;
        var existingThemeDict = _activeThemeDict ?? dictionaries.FirstOrDefault(d =>
            d.Source != null &&
            (d.Source.OriginalString.Contains("LightTheme.xaml") || d.Source.OriginalString.Contains("DarkTheme.xaml")));

        if (existingThemeDict != null)
        {
            var index = dictionaries.IndexOf(existingThemeDict);
            if (index >= 0)
            {
                dictionaries[index] = newDict;
            }
            else
            {
                dictionaries.Add(newDict);
            }
        }
        else
        {
            dictionaries.Add(newDict);
        }

        _activeThemeDict = newDict;

        foreach (Window win in app.Windows)
        {
            ApplyTitleBarTheme(win, isDark);
        }
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    /// <summary>
    /// Применяет нативную тёмную или светлую строку заголовка Windows (Win10 20H1+ / Win11 DWM).
    /// </summary>
    public static void ApplyTitleBarTheme(Window window, bool isDark)
    {
        if (window == null) return;
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;

            int darkVal = isDark ? 1 : 0;
            if (DwmSetWindowAttribute(hwnd, 20, ref darkVal, sizeof(int)) != 0)
            {
                DwmSetWindowAttribute(hwnd, 19, ref darkVal, sizeof(int));
            }

            int captionColor = isDark ? 0x002B2421 : 0x00FFFFFF;
            int textColor = isDark ? 0x00F9F5F1 : 0x002A170F;

            if (Application.Current?.TryFindResource("Brush.Toolbar.Background") is SolidColorBrush bgBrush)
            {
                var c = bgBrush.Color;
                captionColor = (c.B << 16) | (c.G << 8) | c.R;
            }
            if (Application.Current?.TryFindResource("Brush.Text.Primary") is SolidColorBrush fgBrush)
            {
                var c = fgBrush.Color;
                textColor = (c.B << 16) | (c.G << 8) | c.R;
            }

            DwmSetWindowAttribute(hwnd, 35, ref captionColor, sizeof(int));
            DwmSetWindowAttribute(hwnd, 36, ref textColor, sizeof(int));
        }
        catch
        {
            // Ignored on unsupported Windows versions
        }
    }

    public void ToggleTheme()
    {
        var nextTheme = _currentTheme == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark;
        SetTheme(nextTheme);
    }

    private static string? FindBundledThemesDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "config", "themes");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
            dir = dir.Parent;
        }
        return null;
    }

    private static AppTheme DetectSystemTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int useLight)
            {
                return useLight > 0 ? AppTheme.Light : AppTheme.Dark;
            }
        }
        catch { }

        return AppTheme.Dark;
    }
}
