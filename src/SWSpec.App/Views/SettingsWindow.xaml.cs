using System;
using System.Windows;
using SWSpec.Core.Configuration;
using SWSpec.UI.Services;
using SWSpec.UI.ViewModels;

namespace SWSpec.App.Views;

/// <summary>
/// Модальное окно настроек приложения SW-Specification (оформление, язык интерфейса, профиль штампа, обновления).
/// </summary>
public partial class SettingsWindow : Window
{
    private bool _isInitializing = true;

    public SettingsWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
            ThemeManager.ApplyTitleBarTheme(this, ThemeManager.Instance.CurrentTheme != AppTheme.Light);
        Loaded += (_, _) =>
        {
            SyncStateFromManagers();
            ApplyLocalizedText();
            _isInitializing = false;
        };
        Closed += (_, _) => SavePersistentSettings();
    }

    private MainViewModel? OwnerViewModel => Owner?.DataContext as MainViewModel;

    private void SyncStateFromManagers()
    {
        var themes = ThemeManager.Instance.GetAvailableThemes();
        CmbTheme.ItemsSource = themes;
        var currentThemeName = ThemeManager.Instance.CurrentThemeName;
        var selected = System.Linq.Enumerable.FirstOrDefault(themes, t =>
            string.Equals(t.Name, currentThemeName, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(t.Id, currentThemeName, StringComparison.OrdinalIgnoreCase));
        CmbTheme.SelectedItem = selected ?? System.Linq.Enumerable.FirstOrDefault(themes);

        var currentLang = LocalizationManager.Instance.CurrentLanguage;
        RadioLangEn.IsChecked = string.Equals(currentLang, "en-US", StringComparison.OrdinalIgnoreCase);
        RadioLangRu.IsChecked = !RadioLangEn.IsChecked;

        var cfgMgr = OwnerViewModel?.ConfigManager;
        if (cfgMgr != null)
        {
            try
            {
                var settings = cfgMgr.LoadSettings();
                ChkAutoUpdates.IsChecked = settings.Updates.AutoCheckOnStartup;
            }
            catch { }
        }

        var vm = OwnerViewModel;
        if (vm?.IsUpdateBannerVisible == true && vm.AvailableUpdateResult?.IsUpdateAvailable == true)
        {
            TxtUpdateStatus.Visibility = Visibility.Visible;
            TxtUpdateStatus.Text = $"Доступна новая версия: v{vm.AvailableUpdateResult.LatestVersion}";
            BtnInstallUpdate.Visibility = Visibility.Visible;
        }
    }

    private void SavePersistentSettings()
    {
        var vm = OwnerViewModel;
        var cfgMgr = vm?.ConfigManager;
        if (cfgMgr == null) return;

        try
        {
            var settings = cfgMgr.LoadSettings();
            settings.General.Theme = ThemeManager.Instance.CurrentThemeName;
            settings.General.Language = LocalizationManager.Instance.CurrentLanguage;
            if (!string.IsNullOrWhiteSpace(vm?.SelectedStampProfileName))
            {
                settings.General.ActiveProfileName = vm.SelectedStampProfileName;
            }
            settings.Updates.AutoCheckOnStartup = ChkAutoUpdates.IsChecked == true;
            cfgMgr.SaveSettings(settings);
        }
        catch { }
    }

    private void ApplyLocalizedText()
    {
        var loc = LocalizationManager.Instance;
        var ver = OwnerViewModel?.CurrentAppVersion ?? MainViewModel.GetCurrentAppVersion();

        Title = loc.GetString("Settings.Title", "Настройки");
        TxtSettingsHeader.Text = Title;
        TxtAppearanceSection.Text = loc.GetString("Settings.AppearanceSection", "Оформление");
        TxtThemeLabel.Text = loc.GetString("Settings.ThemeLabel", "Цветовая тема интерфейса и пользовательские палитры");
        BtnOpenThemesFolder.Content = loc.GetString("Settings.ThemesFolder", "Папка тем");
        TxtLanguageLabel.Text = loc.GetString("Settings.LanguageLabel", "Язык интерфейса");
        RadioLangRu.Content = loc.GetString("Settings.LangRu", "Русский");
        RadioLangEn.Content = loc.GetString("Settings.LangEn", "English");
        TxtUpdatesSection.Text = loc.GetString("Settings.UpdatesSection", "Автоматическая проверка обновлений");
        TxtCurrentVersion.Text = string.Format(loc.GetString("Settings.CurrentVersionFmt", "Текущая версия: v{0}"), ver);
        TxtAutoUpdatesLabel.Text = loc.GetString("Settings.AutoCheckUpdates", "Проверять обновления при запуске программы");
        TxtCheckUpdates.Text = loc.GetString("Settings.CheckNow", "Проверить обновления");
        BtnInstallUpdate.Content = loc.GetString("Settings.InstallUpdate", "Установить");
        BtnClose.Content = loc.GetString("Settings.Close", "Закрыть");
    }

    private void OnThemeSelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;

        if (CmbTheme.SelectedItem is ColorThemeDefinition def)
        {
            ThemeManager.Instance.SetThemeByName(def.Name);
            SavePersistentSettings();
        }
    }

    private void OnOpenThemesFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            ThemeManager.EnsureUserThemeTemplate();
            var dir = ThemeManager.GetUserThemesDirectory();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = dir,
                UseShellExecute = true
            });
        }
        catch { }
    }

    private void OnLanguageRadioChecked(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;

        var targetLang = RadioLangEn.IsChecked == true ? "en-US" : "ru-RU";
        LocalizationManager.Instance.SetLanguage(targetLang);
        ApplyLocalizedText();
        SavePersistentSettings();
    }

    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        var vm = OwnerViewModel;
        if (vm == null) return;

        BtnCheckUpdates.IsEnabled = false;
        TxtUpdateStatus.Visibility = Visibility.Visible;
        TxtUpdateStatus.Text = "Проверка обновлений...";

        try
        {
            var res = await vm.CheckForUpdatesAsync(silent: true).ConfigureAwait(true);
            if (!res.IsSuccess)
            {
                BtnInstallUpdate.Visibility = Visibility.Collapsed;
                TxtUpdateStatus.Text = $"Ошибка проверки обновлений: {res.ErrorMessage}";
            }
            else if (res.IsUpdateAvailable)
            {
                TxtUpdateStatus.Text = $"Доступна новая версия: v{res.LatestVersion}";
                BtnInstallUpdate.Visibility = Visibility.Visible;
            }
            else
            {
                BtnInstallUpdate.Visibility = Visibility.Collapsed;
                TxtUpdateStatus.Text = $"Установлена актуальная версия (v{vm.CurrentAppVersion})";
            }
        }
        finally
        {
            BtnCheckUpdates.IsEnabled = true;
        }
    }

    private async void OnInstallUpdateClick(object sender, RoutedEventArgs e)
    {
        var vm = OwnerViewModel;
        if (vm?.AvailableUpdateResult == null || !vm.AvailableUpdateResult.IsUpdateAvailable)
        {
            return;
        }

        if (vm.ShowUpdateDialog(vm.AvailableUpdateResult) == true)
        {
            Close();
            await vm.ExecuteInstallUpdateAsync(parameter: true).ConfigureAwait(true);
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        SavePersistentSettings();
        Close();
    }
}
