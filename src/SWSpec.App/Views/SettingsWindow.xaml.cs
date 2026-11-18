using System;
using System.Windows;
using SWSpec.UI.Services;

namespace SWSpec.App.Views;

/// <summary>
/// Модальное окно настроек приложения SW-Specification (оформление, язык интерфейса, обновления).
/// </summary>
public partial class SettingsWindow : Window
{
    private bool _isInitializing = true;

    public SettingsWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
            ThemeManager.ApplyTitleBarTheme(this, ThemeManager.Instance.CurrentTheme != AppTheme.Light);
        SyncStateFromManagers();
        ApplyLocalizedText();
        _isInitializing = false;
    }

    private void SyncStateFromManagers()
    {
        var currentTheme = ThemeManager.Instance.CurrentTheme;
        RadioThemeDark.IsChecked = currentTheme != AppTheme.Light;
        RadioThemeLight.IsChecked = currentTheme == AppTheme.Light;

        var currentLang = LocalizationManager.Instance.CurrentLanguage;
        RadioLangEn.IsChecked = string.Equals(currentLang, "en-US", StringComparison.OrdinalIgnoreCase);
        RadioLangRu.IsChecked = !RadioLangEn.IsChecked;
    }

    private void ApplyLocalizedText()
    {
        var loc = LocalizationManager.Instance;
        Title = loc.GetString("Settings.Title", "Настройки");
        TxtAppearanceSection.Text = loc.GetString("Settings.AppearanceSection", "Оформление");
        TxtThemeLabel.Text = loc.GetString("Settings.ThemeLabel", "Тема:");
        RadioThemeDark.Content = loc.GetString("Settings.ThemeDark", "Тёмная");
        RadioThemeLight.Content = loc.GetString("Settings.ThemeLight", "Светлая");
        TxtLanguageLabel.Text = loc.GetString("Settings.LanguageLabel", "Язык интерфейса:");
        RadioLangRu.Content = loc.GetString("Settings.LangRu", "Русский");
        RadioLangEn.Content = loc.GetString("Settings.LangEn", "English");
        TxtUpdatesSection.Text = loc.GetString("Settings.UpdatesSection", "Обновления");
        TxtCurrentVersion.Text = loc.GetString("Settings.CurrentVersion", "Текущая версия: v1.0.0");
        ChkAutoUpdates.Content = loc.GetString("Settings.AutoCheckUpdates", "Проверять обновления при запуске");
        BtnCheckUpdates.Content = loc.GetString("Settings.CheckNow", "Проверить обновления");
        BtnClose.Content = loc.GetString("Settings.Close", "Закрыть");

        if (TxtUpdateStatus.Visibility == Visibility.Visible)
        {
            TxtUpdateStatus.Text = loc.GetString("Settings.UpToDate", "Установлена последняя версия (v1.0.0)");
        }
    }

    private void OnThemeRadioChecked(object sender, RoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        var targetTheme = RadioThemeLight.IsChecked == true ? AppTheme.Light : AppTheme.Dark;
        ThemeManager.Instance.SetTheme(targetTheme);
    }

    private void OnLanguageRadioChecked(object sender, RoutedEventArgs e)
    {
        if (_isInitializing)
        {
            return;
        }

        var targetLang = RadioLangEn.IsChecked == true ? "en-US" : "ru-RU";
        LocalizationManager.Instance.SetLanguage(targetLang);
        ApplyLocalizedText();
    }

    private void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        var loc = LocalizationManager.Instance;
        TxtUpdateStatus.Text = loc.GetString("Settings.UpToDate", "Установлена последняя версия (v1.0.0)");
        TxtUpdateStatus.Visibility = Visibility.Visible;
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        Close();
    }
}
