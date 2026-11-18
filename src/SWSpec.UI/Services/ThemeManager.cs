using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace SWSpec.UI.Services;

/// <summary>
/// Перечисление поддерживаемых тем интерфейса.
/// </summary>
public enum AppTheme
{
    /// <summary>
    /// Дневная (светлая) тема оформления.
    /// </summary>
    Light,

    /// <summary>
    /// Ночная (темная) тема оформления.
    /// </summary>
    Dark,

    /// <summary>
    /// Автоматическое определение по теме Windows.
    /// </summary>
    System
}

/// <summary>
/// Сервис динамического управления темами интерфейса приложения в режиме реального времени.
/// </summary>
public sealed class ThemeManager
{
    private static readonly Lazy<ThemeManager> _instance = new(() => new ThemeManager());

    private const string LightThemeUri = "pack://application:,,,/SWSpec.UI;component/Themes/LightTheme.xaml";
    private const string DarkThemeUri = "pack://application:,,,/SWSpec.UI;component/Themes/DarkTheme.xaml";

    private AppTheme _currentTheme = AppTheme.Dark;

    private ThemeManager()
    {
    }

    /// <summary>
    /// Единственный экземпляр ThemeManager (Singleton).
    /// </summary>
    public static ThemeManager Instance => _instance.Value;

    /// <summary>
    /// Текущая активная тема оформления.
    /// </summary>
    public AppTheme CurrentTheme => _currentTheme;

    /// <summary>
    /// Событие, возникающее при смене темы оформления.
    /// </summary>
    public event EventHandler<AppTheme>? ThemeChanged;

    /// <summary>
    /// Устанавливает тему оформления.
    /// </summary>
    /// <param name="theme">Желаемая тема оформления.</param>
    public void SetTheme(AppTheme theme)
    {
        var effectiveTheme = theme == AppTheme.System ? DetectSystemTheme() : theme;

        var targetUriString = effectiveTheme == AppTheme.Light ? LightThemeUri : DarkThemeUri;
        var targetUri = new Uri(targetUriString, UriKind.Absolute);

        var app = Application.Current;
        if (app != null)
        {
            var dictionaries = app.Resources.MergedDictionaries;
            var existingThemeDict = dictionaries.FirstOrDefault(d =>
                d.Source != null &&
                (d.Source.OriginalString.Contains("LightTheme.xaml") || d.Source.OriginalString.Contains("DarkTheme.xaml")));

            var newDict = new ResourceDictionary { Source = targetUri };

            if (existingThemeDict != null)
            {
                var index = dictionaries.IndexOf(existingThemeDict);
                dictionaries[index] = newDict;
            }
            else
            {
                dictionaries.Add(newDict);
            }

            // Sync native Windows Dark/Light title bar on all open windows
            var isDark = effectiveTheme == AppTheme.Dark;
            foreach (Window win in app.Windows)
            {
                ApplyTitleBarTheme(win, isDark);
            }
        }

        _currentTheme = theme;
        ThemeChanged?.Invoke(this, _currentTheme);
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

            // Windows 11 exact caption & text color (COLORREF 0x00BBGGRR)
            int captionColor = isDark ? 0x002B2421 : 0x00FFFFFF; // #21242B / #FFFFFF
            int textColor    = isDark ? 0x00F9F5F1 : 0x002A170F; // #F1F5F9 / #0F172A
            DwmSetWindowAttribute(hwnd, 35, ref captionColor, sizeof(int));
            DwmSetWindowAttribute(hwnd, 36, ref textColor, sizeof(int));
        }
        catch
        {
            // Ignored on unsupported Windows versions
        }
    }

    /// <summary>
    /// Быстро переключает тему между светлой и темной.
    /// </summary>
    public void ToggleTheme()
    {
        var nextTheme = _currentTheme == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark;
        SetTheme(nextTheme);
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
        catch
        {
            // Fallback по умолчанию к темной теме
        }

        return AppTheme.Dark;
    }
}
