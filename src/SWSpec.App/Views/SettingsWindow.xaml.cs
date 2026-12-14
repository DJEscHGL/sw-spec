using System;
using System.Windows;
using SWSpec.Core.Configuration;
using SWSpec.Core.Services;
using SWSpec.UI.Services;
using SWSpec.UI.ViewModels;

namespace SWSpec.App.Views;

/// <summary>
/// Модальное окно настроек приложения SW-Specification (оформление, язык интерфейса, профиль штампа, обновления).
/// </summary>
public partial class SettingsWindow : Window
{
    private bool _isInitializing = true;
    private string? _lastUpdateStatusKey;
    private string? _lastUpdateStatusFallback;
    private object? _lastUpdateStatusArg;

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

        var vm = OwnerViewModel;
        bool splitView = vm?.IsSplitViewEnabled ?? false;
        var cfgMgr = vm?.ConfigManager;
        if (cfgMgr != null)
        {
            try
            {
                var settings = cfgMgr.LoadSettings();
                ChkAutoUpdates.IsChecked = settings.Updates.AutoCheckOnStartup;
                splitView = vm != null ? vm.IsSplitViewEnabled : settings.General.SplitViewTableAndPreview;
            }
            catch (Exception ex)
            {
                DiagnosticLog.Warn("SettingsWindow", "Не удалось загрузить настройки при открытии окна.", ex);
            }
        }

        ChkSplitView.IsChecked = splitView;

        if (vm?.IsUpdateBannerVisible == true && vm.AvailableUpdateResult?.IsUpdateAvailable == true)
        {
            SetUpdateStatus("Settings.UpdateAvailableFmt", "Доступна новая версия: v{0}", vm.AvailableUpdateResult.LatestVersion);
            BtnInstallUpdate.Visibility = Visibility.Visible;
        }
    }

    private void SetUpdateStatus(string key, string fallback, object? arg = null)
    {
        _lastUpdateStatusKey = key;
        _lastUpdateStatusFallback = fallback;
        _lastUpdateStatusArg = arg;
        TxtUpdateStatus.Visibility = Visibility.Visible;
        ApplyUpdateStatusText();
    }

    private void ApplyUpdateStatusText()
    {
        if (string.IsNullOrWhiteSpace(_lastUpdateStatusKey)) return;
        var loc = LocalizationManager.Instance;
        TxtUpdateStatus.Text = _lastUpdateStatusArg != null
            ? loc.Format(_lastUpdateStatusKey, _lastUpdateStatusFallback ?? string.Empty, _lastUpdateStatusArg)
            : loc.GetString(_lastUpdateStatusKey, _lastUpdateStatusFallback ?? string.Empty);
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
            settings.General.SplitViewTableAndPreview = ChkSplitView.IsChecked == true;
            if (!string.IsNullOrWhiteSpace(vm?.SelectedStampProfileName))
            {
                settings.General.ActiveProfileName = vm.SelectedStampProfileName;
            }
            settings.Updates.AutoCheckOnStartup = ChkAutoUpdates.IsChecked == true;
            cfgMgr.SaveSettings(settings);
        }
        catch (Exception ex)
        {
            DiagnosticLog.Error("SettingsWindow", "Ошибка сохранения пользовательских настроек.", ex);
        }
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
        BtnOpenThemesFolder.ToolTip = loc.GetString("Settings.ThemesFolderTip", "Открыть папку пользовательских JSON-тем");
        TxtLanguageLabel.Text = loc.GetString("Settings.LanguageLabel", "Язык интерфейса");
        TxtLanguageHint.Text = loc.GetString("Settings.LanguageHint", "Локализация заголовков, меню и уведомлений");
        RadioLangRu.Content = loc.GetString("Settings.LangRu", "Русский");
        RadioLangEn.Content = loc.GetString("Settings.LangEn", "English");
        TxtStampProfileHeader.Text = loc.GetString("Settings.StampProfileHeader", "Шаблон штампа по умолчанию");
        TxtStampProfileHint.Text = loc.GetString("Settings.StampProfileHint", "Автозаполнение подписантов и организации");
        BtnEditStampProfile.Content = loc.GetString("Settings.EditStampProfile", "Настроить");
        TxtSplitViewHeader.Text = loc.GetString("Settings.SplitViewHeader", "Параллельная рабочая область");
        TxtSplitViewHint.Text = loc.GetString("Settings.SplitViewHint", "Показывать табличный редактор и предпросмотр 1:1 рядом в одном окне");
        TxtUpdatesSection.Text = loc.GetString("Settings.UpdatesSection", "Автоматическая проверка обновлений");
        TxtAutoUpdatesLabel.Text = loc.GetString("Settings.AutoCheckUpdates", "Проверять обновления при запуске программы");
        TxtVersionSection.Text = loc.GetString("Settings.VersionSection", "Версия программы");
        TxtCurrentVersion.Text = string.Format(loc.GetString("Settings.CurrentVersionFmt", "Текущая версия: v{0}"), ver);
        TxtCheckUpdates.Text = loc.GetString("Settings.CheckNow", "Проверить обновления");
        BtnInstallUpdate.Content = loc.GetString("Settings.InstallUpdate", "Установить");
        BtnClose.Content = loc.GetString("Settings.Close", "Закрыть");
        ApplyUpdateStatusText();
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
        catch (Exception ex)
        {
            DiagnosticLog.Error("SettingsWindow", "Не удалось открыть папку пользовательских тем.", ex);
        }
    }

    private void OnSplitViewChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;

        var enabled = ChkSplitView.IsChecked == true;
        if (OwnerViewModel != null)
        {
            OwnerViewModel.IsSplitViewEnabled = enabled;
        }

        SavePersistentSettings();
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
        SetUpdateStatus("Settings.CheckingUpdates", "Проверка обновлений...");

        try
        {
            var res = await vm.CheckForUpdatesAsync(silent: true).ConfigureAwait(true);
            if (!res.IsSuccess)
            {
                BtnInstallUpdate.Visibility = Visibility.Collapsed;
                SetUpdateStatus("Settings.UpdateCheckErrorFmt", "Ошибка проверки обновлений: {0}", res.ErrorMessage);
            }
            else if (res.IsUpdateAvailable)
            {
                SetUpdateStatus("Settings.UpdateAvailableFmt", "Доступна новая версия: v{0}", res.LatestVersion);
                BtnInstallUpdate.Visibility = Visibility.Visible;
            }
            else
            {
                BtnInstallUpdate.Visibility = Visibility.Collapsed;
                SetUpdateStatus("Settings.UpToDate", "Установлена актуальная версия (v{0})", vm.CurrentAppVersion);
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
