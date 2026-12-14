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
using SWSpec.Core.Services;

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
                ["Brush.Accent.Foreground"] = "#0F172A",
                ["Brush.Accent.Success"] = "#22C55E",
                ["Brush.Accent.Danger"] = "#EF4444"
            }
        };

        try
        {
            var json = JsonSerializer.Serialize(sample, JsonOptions);
            File.WriteAllText(templatePath, json, new UTF8Encoding(false));
        }
        catch (Exception ex)
        {
            DiagnosticLog.Warn("ThemeManager", $"Не удалось записать шаблон пользовательской темы '{templatePath}'.", ex);
        }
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
                catch (Exception ex)
                {
                    // Некорректный JSON пользовательской темы не должен ломать приложение
                    DiagnosticLog.Warn("ThemeManager", $"Некорректный JSON-файл темы '{file}'.", ex);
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
        bool isDark = effectiveTheme == AppTheme.Dark;
        var targetUriString = isDark ? DarkThemeUri : LightThemeUri;
        var newDict = new ResourceDictionary { Source = new Uri(targetUriString, UriKind.Absolute) };

        PopulateDerivedBrushes(newDict, isDark, explicitKeys: null);
        ApplyThemeDictionary(newDict, isDark);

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
        var explicitKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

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
                explicitKeys.Add(kv.Key);
            }
            catch (Exception ex)
            {
                // Некорректный hex-код цвета пропускаем, остаётся базовый или производный цвет
                DiagnosticLog.Warn("ThemeManager", $"Некорректный цвет '{kv.Key}={kv.Value}' в теме '{match.Name}'.", ex);
            }
        }

        PopulateDerivedBrushes(dict, match.IsDark, explicitKeys);
        ApplyThemeDictionary(dict, isDark: match.IsDark);

        _currentTheme = match.IsDark ? AppTheme.Dark : AppTheme.Light;
        _currentThemeName = match.Name;
        ThemeChanged?.Invoke(this, _currentTheme);
        return true;
    }

    /// <summary>
    /// Автоматически вычисляет недостающие производные кисти (включая токены WinUI 3 Fluent 2)
    /// для пользовательских и встроенных JSON-тем, сохраняя все явно заданные цвета нетронутыми.
    /// </summary>
    public static void PopulateDerivedBrushes(ResourceDictionary dict, bool isDark, IReadOnlySet<string>? explicitKeys = null)
    {
        ArgumentNullException.ThrowIfNull(dict);

        Color GetColor(string key, Color fallback)
        {
            if (dict.Contains(key) && dict[key] is SolidColorBrush b)
            {
                return b.Color;
            }
            return fallback;
        }

        void SetIfMissing(string key, Color color)
        {
            if (explicitKeys != null && explicitKeys.Contains(key))
            {
                return;
            }
            if (explicitKeys == null && dict.Contains(key))
            {
                return;
            }
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            dict[key] = brush;
        }

        Color windowBg = GetColor("Brush.Window.Background", isDark ? Color.FromRgb(0x18, 0x1A, 0x1F) : Color.FromRgb(0xEA, 0xEE, 0xF3));
        Color surfaceBg = GetColor("Brush.Surface.Background", Blend(windowBg, isDark ? Colors.White : Colors.White, isDark ? 0.05 : 0.65));
        Color border = GetColor("Brush.Surface.Border", Blend(surfaceBg, isDark ? Colors.White : Colors.Black, isDark ? 0.14 : 0.16));
        Color textPrimary = GetColor("Brush.Text.Primary", isDark ? Color.FromRgb(0xF1, 0xF5, 0xF9) : Color.FromRgb(0x0F, 0x17, 0x2A));
        Color textSecondary = GetColor("Brush.Text.Secondary", Blend(textPrimary, surfaceBg, 0.35));
        Color textMuted = GetColor("Brush.Text.Muted", Blend(textPrimary, surfaceBg, 0.56));
        Color accent = GetColor("Brush.Accent", Color.FromRgb(0x25, 0x63, 0xEB));
        Color success = GetColor("Brush.Accent.Success", isDark ? Color.FromRgb(0x22, 0xC5, 0x5E) : Color.FromRgb(0x16, 0xA3, 0x4A));
        Color danger = GetColor("Brush.Accent.Danger", isDark ? Color.FromRgb(0xEF, 0x44, 0x44) : Color.FromRgb(0xDC, 0x26, 0x26));

        double accentLuminance = (0.2126 * accent.R + 0.7152 * accent.G + 0.0722 * accent.B) / 255.0;
        Color autoAccentFg = accentLuminance > 0.45 ? Color.FromRgb(0x11, 0x13, 0x18) : Colors.White;

        // Вторичные токены для минималистичных пользовательских JSON-тем (если не заданы явно)
        if (explicitKeys != null)
        {
            SetIfMissing("Brush.Text.Secondary", textSecondary);
            SetIfMissing("Brush.Text.Muted", textMuted);
            SetIfMissing("Brush.Accent.Hover", Blend(accent, isDark ? Colors.White : Colors.Black, 0.16));
            SetIfMissing("Brush.Accent.Foreground", autoAccentFg);
            SetIfMissing("Brush.Toolbar.Background", isDark ? surfaceBg : Blend(windowBg, Colors.White, 0.45));
            SetIfMissing("Brush.Button.Hover", Blend(surfaceBg, isDark ? Colors.White : Colors.Black, isDark ? 0.08 : 0.06));
            SetIfMissing("Brush.Tab.ActiveBackground", surfaceBg);
            SetIfMissing("Brush.Tab.ActiveForeground", textPrimary);
            SetIfMissing("Brush.Tab.InactiveBackground", isDark ? windowBg : Blend(windowBg, border, 0.35));
            SetIfMissing("Brush.Tab.InactiveForeground", textSecondary);
            SetIfMissing("Brush.Combo.Background", isDark ? Blend(surfaceBg, Colors.White, 0.05) : surfaceBg);
            SetIfMissing("Brush.Combo.Foreground", textPrimary);
            SetIfMissing("Brush.Combo.PopupBackground", surfaceBg);
            SetIfMissing("Brush.Table.Background", surfaceBg);
            SetIfMissing("Brush.Table.AltRowBackground", Blend(surfaceBg, windowBg, 0.45));
            SetIfMissing("Brush.Table.HeaderBackground", Blend(surfaceBg, border, 0.45));
            SetIfMissing("Brush.Table.HeaderForeground", textPrimary);
            SetIfMissing("Brush.Table.GridLines", border);
            SetIfMissing("Brush.Table.RowHover", Blend(surfaceBg, isDark ? Colors.White : Colors.Black, isDark ? 0.07 : 0.05));
            SetIfMissing("Brush.Table.RowSelected", Blend(surfaceBg, accent, isDark ? 0.32 : 0.22));
            SetIfMissing("Brush.Table.RowSelectedForeground", isDark ? Colors.White : textPrimary);
            SetIfMissing("Brush.Table.SectionRowBackground", Blend(surfaceBg, accent, isDark ? 0.20 : 0.14));
            SetIfMissing("Brush.Table.SectionRowForeground", isDark ? Blend(accent, Colors.White, 0.40) : Blend(accent, Colors.Black, 0.25));
            SetIfMissing("Brush.Table.RowNumBackground", Blend(surfaceBg, windowBg, 0.35));
            SetIfMissing("Brush.Table.RowNumForeground", textSecondary);
            SetIfMissing("Brush.StatusBar.Background", isDark ? Blend(windowBg, Colors.Black, 0.18) : Blend(windowBg, border, 0.25));
            SetIfMissing("Brush.StatusBar.Foreground", textPrimary);
            SetIfMissing("Brush.Danger", danger);
            SetIfMissing("Brush.Sheet.Background", isDark ? Blend(windowBg, Colors.Black, 0.32) : Color.FromRgb(0x9E, 0x9E, 0x9E));
        }

        // Производные WinUI 3 Fluent 2 токены (работают для абсолютно любой темы, включая кастомные)
        Color comboBg = GetColor("Brush.Combo.Background", surfaceBg);
        Color popupBg = GetColor("Brush.Combo.PopupBackground", surfaceBg);
        Color toolbarBg = GetColor("Brush.Toolbar.Background", surfaceBg);
        Color btnHover = GetColor("Brush.Button.Hover", Blend(comboBg, isDark ? Colors.White : Colors.Black, 0.08));

        SetIfMissing("Brush.WinUI.CardBackground", surfaceBg);
        SetIfMissing("Brush.WinUI.CardBorder", border);
        SetIfMissing("Brush.WinUI.CardHighlight", isDark ? Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF));
        SetIfMissing("Brush.WinUI.ControlFill", comboBg);
        SetIfMissing("Brush.WinUI.ControlFillHover", btnHover);
        SetIfMissing("Brush.WinUI.ControlFillPressed", Blend(comboBg, windowBg, 0.45));
        SetIfMissing("Brush.WinUI.ControlStroke", isDark ? Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x20, 0x00, 0x00, 0x00));
        SetIfMissing("Brush.WinUI.ControlStrokeBottom", isDark ? Color.FromArgb(0x45, 0x00, 0x00, 0x00) : Color.FromArgb(0x1A, 0x00, 0x00, 0x00));
        SetIfMissing("Brush.WinUI.SubtleFillHover", isDark ? Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x0E, 0x00, 0x00, 0x00));
        SetIfMissing("Brush.WinUI.SubtleFillPressed", isDark ? Color.FromArgb(0x0E, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x18, 0x00, 0x00, 0x00));
        SetIfMissing("Brush.WinUI.ComboItemHover", Blend(popupBg, isDark ? Colors.White : Colors.Black, isDark ? 0.08 : 0.06));
        SetIfMissing("Brush.WinUI.TextBoxBottomBorder", Blend(border, textSecondary, 0.35));
        SetIfMissing("Brush.WinUI.SuccessSubtle", Color.FromArgb(isDark ? (byte)0x28 : (byte)0x24, success.R, success.G, success.B));
        SetIfMissing("Brush.WinUI.DangerSubtle", Color.FromArgb(isDark ? (byte)0x28 : (byte)0x24, danger.R, danger.G, danger.B));

        // Адаптивная семантическая палитра иконок (все иконки автоматически подстраиваются под тему)
        Color iconAccent = EnsureStrokeContrast(accent, toolbarBg, isDark);
        Color iconSuccess = EnsureStrokeContrast(success, toolbarBg, isDark);
        Color iconDanger = EnsureStrokeContrast(danger, toolbarBg, isDark);
        Color iconWarning = isDark ? Color.FromRgb(0xFB, 0xBF, 0x24) : Color.FromRgb(0xD9, 0x77, 0x06);
        Color iconOrange = isDark ? Color.FromRgb(0xFB, 0x92, 0x3C) : Color.FromRgb(0xEA, 0x58, 0x0C);

        SetIfMissing("Brush.Icon.PrimaryStroke", Blend(textPrimary, surfaceBg, isDark ? 0.14 : 0.12));
        SetIfMissing("Brush.Icon.GridStroke", Blend(textMuted, surfaceBg, 0.08));
        SetIfMissing("Brush.Icon.SurfaceFill", Blend(surfaceBg, textPrimary, isDark ? 0.08 : 0.05));
        SetIfMissing("Brush.Icon.Accent", iconAccent);
        SetIfMissing("Brush.Icon.AccentFill", Blend(surfaceBg, iconAccent, isDark ? 0.24 : 0.18));
        SetIfMissing("Brush.Icon.Success", iconSuccess);
        SetIfMissing("Brush.Icon.SuccessSolid", Color.FromRgb(0x16, 0xA3, 0x4A));
        SetIfMissing("Brush.Icon.SuccessFill", Blend(surfaceBg, iconSuccess, isDark ? 0.22 : 0.16));
        SetIfMissing("Brush.Icon.Warning", iconWarning);
        SetIfMissing("Brush.Icon.WarningFill", Blend(surfaceBg, Color.FromRgb(0xF5, 0x9E, 0x0B), isDark ? 0.24 : 0.18));
        SetIfMissing("Brush.Icon.Danger", iconDanger);
        SetIfMissing("Brush.Icon.DangerFill", Blend(surfaceBg, iconDanger, isDark ? 0.22 : 0.16));
        SetIfMissing("Brush.Icon.Orange", iconOrange);
        SetIfMissing("Brush.Icon.OrangeFill", Blend(surfaceBg, iconOrange, isDark ? 0.22 : 0.18));
        SetIfMissing("Brush.Icon.MetalLight", isDark ? Color.FromRgb(0xE2, 0xE8, 0xF0) : Color.FromRgb(0x94, 0xA3, 0xB8));
        SetIfMissing("Brush.Icon.MetalMid", isDark ? Color.FromRgb(0x94, 0xA3, 0xB8) : Color.FromRgb(0xCB, 0xD5, 0xE1));
        SetIfMissing("Brush.Icon.MetalDark", isDark ? Color.FromRgb(0x33, 0x41, 0x55) : Color.FromRgb(0x47, 0x55, 0x69));
        SetIfMissing("Brush.Icon.CubeTop", Color.FromRgb(0xFB, 0xBF, 0x24));
        SetIfMissing("Brush.Icon.CubeLeft", Color.FromRgb(0xD9, 0x77, 0x06));
        SetIfMissing("Brush.Icon.CubeRight", isDark ? Color.FromRgb(0x92, 0x40, 0x0E) : Color.FromRgb(0xB4, 0x53, 0x09));
        SetIfMissing("Brush.Icon.CubeEdge", isDark ? Color.FromRgb(0xFD, 0xE6, 0x8A) : Color.FromRgb(0x78, 0x35, 0x0F));
        SetIfMissing("Brush.Icon.SwTop", Color.FromRgb(0xEF, 0x44, 0x44));
        SetIfMissing("Brush.Icon.SwLeft", isDark ? Color.FromRgb(0xB9, 0x1C, 0x1C) : Color.FromRgb(0xDC, 0x26, 0x26));
        SetIfMissing("Brush.Icon.SwRight", isDark ? Color.FromRgb(0x7F, 0x1D, 0x1D) : Color.FromRgb(0x99, 0x1B, 0x1B));
        SetIfMissing("Brush.Icon.SwEdge", isDark ? Color.FromRgb(0xFC, 0xA5, 0xA5) : Color.FromRgb(0x7F, 0x1D, 0x1D));
        SetIfMissing("Brush.Icon.OnColor", Colors.White);
    }

    private static Color EnsureStrokeContrast(Color stroke, Color bg, bool isDark)
    {
        double lumStroke = (0.2126 * stroke.R + 0.7152 * stroke.G + 0.0722 * stroke.B) / 255.0;
        double lumBg = (0.2126 * bg.R + 0.7152 * bg.G + 0.0722 * bg.B) / 255.0;
        double ratio = (Math.Max(lumStroke, lumBg) + 0.05) / (Math.Min(lumStroke, lumBg) + 0.05);
        if (ratio >= 2.8)
        {
            return stroke;
        }
        return isDark ? Blend(stroke, Colors.White, 0.32) : Blend(stroke, Colors.Black, 0.28);
    }

    private static Color Blend(Color a, Color b, double ratio)
    {
        double t = Math.Clamp(ratio, 0.0, 1.0);
        return Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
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
    /// Применяет нативную тёмную или светлую строку заголовка и скругление WinUI 3 Windows (Win10 20H1+ / Win11 DWM).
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

            // Windows 11 DWMWA_WINDOW_CORNER_PREFERENCE = 33 -> DWMWCP_ROUND = 2
            // 33 = DWMWA_WINDOW_CORNER_PREFERENCE (2 = DWMWCP_ROUND); 34/35/36 = цвет рамки, шапки и заголовка (BGR COLORREF).
            int cornerPref = 2;
            DwmSetWindowAttribute(hwnd, 33, ref cornerPref, sizeof(int));

            static int ToColorRef(Color c) => (c.B << 16) | (c.G << 8) | c.R;

            int captionColor = isDark ? 0x001F1A18 : 0x00F3EEEA;
            int textColor = isDark ? 0x00F9F5F1 : 0x002A170F;
            int borderColor = isDark ? 0x00423632 : 0x00E1D5CB;

            bool isMainWindow = ReferenceEquals(window, Application.Current?.MainWindow);
            string captionKey = isMainWindow ? "Brush.Toolbar.Background" : "Brush.Window.Background";

            if (Application.Current?.TryFindResource(captionKey) is SolidColorBrush bgBrush)
            {
                captionColor = ToColorRef(bgBrush.Color);
            }
            if (Application.Current?.TryFindResource("Brush.Text.Primary") is SolidColorBrush fgBrush)
            {
                textColor = ToColorRef(fgBrush.Color);
            }
            if (Application.Current?.TryFindResource("Brush.WinUI.CardBorder") is SolidColorBrush brBrush
                || (Application.Current?.TryFindResource("Brush.Surface.Border") is SolidColorBrush brFallback && (brBrush = brFallback) != null))
            {
                borderColor = ToColorRef(brBrush.Color);
            }

            DwmSetWindowAttribute(hwnd, 34, ref borderColor, sizeof(int));
            DwmSetWindowAttribute(hwnd, 35, ref captionColor, sizeof(int));
            DwmSetWindowAttribute(hwnd, 36, ref textColor, sizeof(int));
        }
        catch
        {
            // Игнорируется на неподдерживаемых версиях Windows (до Windows 11).
        }
    }

    /// <summary>Переключает активное оформление между базовой тёмной и светлой темой.</summary>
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
        catch (Exception ex)
        {
            DiagnosticLog.Warn("ThemeManager", "Не удалось определить системную тему Windows из реестра; выбрана тёмная тема по умолчанию.", ex);
        }

        return AppTheme.Dark;
    }
}
