using System;
using System.Globalization;
using System.Windows;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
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
        Closed += (_, _) =>
        {
            SavePersistentSettings();
            OwnerViewModel?.ReloadRuntimeSettings();
        };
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
        AppSettings? loadedSettings = null;
        if (cfgMgr != null)
        {
            try
            {
                loadedSettings = cfgMgr.LoadSettings();
                ChkAutoUpdates.IsChecked = loadedSettings.Updates.AutoCheckOnStartup;
                splitView = vm != null ? vm.IsSplitViewEnabled : loadedSettings.General.SplitViewTableAndPreview;
            }
            catch (Exception ex)
            {
                DiagnosticLog.Warn("SettingsWindow", "Не удалось загрузить настройки при открытии окна.", ex);
            }
        }

        loadedSettings ??= new AppSettings();
        ChkSplitView.IsChecked = splitView;
        ChkAutoWrap.IsChecked = loadedSettings.Formatting.AutoWrapText;
        TxtEmptyAfterHeader.Text = loadedSettings.Pagination.EmptyLinesAfterHeader.ToString(CultureInfo.InvariantCulture);
        TxtEmptyBetweenSections.Text = loadedSettings.Pagination.EmptyLinesBetweenSections.ToString(CultureInfo.InvariantCulture);
        TxtReserveComplexes.Text = loadedSettings.Pagination.GetReservePositions(SectionType.Complexes).ToString(CultureInfo.InvariantCulture);
        TxtReserveAssembly.Text = loadedSettings.Pagination.GetReservePositions(SectionType.AssemblyUnits).ToString(CultureInfo.InvariantCulture);
        TxtReserveParts.Text = loadedSettings.Pagination.GetReservePositions(SectionType.Parts).ToString(CultureInfo.InvariantCulture);
        TxtReserveStandard.Text = loadedSettings.Pagination.GetReservePositions(SectionType.StandardProducts).ToString(CultureInfo.InvariantCulture);
        TxtReserveOther.Text = loadedSettings.Pagination.GetReservePositions(SectionType.OtherProducts).ToString(CultureInfo.InvariantCulture);
        TxtReserveMaterials.Text = loadedSettings.Pagination.GetReservePositions(SectionType.Materials).ToString(CultureInfo.InvariantCulture);
        TxtReserveKits.Text = loadedSettings.Pagination.GetReservePositions(SectionType.Kits).ToString(CultureInfo.InvariantCulture);

        PopulateUpdateChannelItems(loadedSettings.Updates.UpdateChannel);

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
            if (CmbUpdateChannel.SelectedValue is string channel && !string.IsNullOrWhiteSpace(channel))
            {
                settings.Updates.UpdateChannel = channel;
            }

            settings.Formatting.AutoWrapText = ChkAutoWrap.IsChecked == true;
            settings.Pagination.EmptyLinesAfterHeader = ParseClampedInt(TxtEmptyAfterHeader.Text, settings.Pagination.EmptyLinesAfterHeader, 0, 5);
            settings.Pagination.EmptyLinesBetweenSections = ParseClampedInt(TxtEmptyBetweenSections.Text, settings.Pagination.EmptyLinesBetweenSections, 0, 5);
            settings.Pagination.SetReservePositions(SectionType.Complexes, ParseClampedInt(TxtReserveComplexes.Text, 2, 0, 30));
            settings.Pagination.SetReservePositions(SectionType.AssemblyUnits, ParseClampedInt(TxtReserveAssembly.Text, 2, 0, 30));
            settings.Pagination.SetReservePositions(SectionType.Parts, ParseClampedInt(TxtReserveParts.Text, 5, 0, 30));
            settings.Pagination.SetReservePositions(SectionType.StandardProducts, ParseClampedInt(TxtReserveStandard.Text, 3, 0, 30));
            settings.Pagination.SetReservePositions(SectionType.OtherProducts, ParseClampedInt(TxtReserveOther.Text, 2, 0, 30));
            settings.Pagination.SetReservePositions(SectionType.Materials, ParseClampedInt(TxtReserveMaterials.Text, 1, 0, 30));
            settings.Pagination.SetReservePositions(SectionType.Kits, ParseClampedInt(TxtReserveKits.Text, 0, 0, 30));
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
        TxtFormattingHeader.Text = loc.GetString("Settings.FormattingHeader", "Оформление и отступы ЕСКД");
        TxtFormattingHint.Text = loc.GetString("Settings.FormattingHint", "Автоперенос длинных строк по ГОСТ 2.304, пустые строки и резервные позиции");
        TxtEmptyAfterHeaderLabel.Text = loc.GetString("Settings.EmptyAfterHeader", "Пустых после заголовка:");
        TxtEmptyBetweenSectionsLabel.Text = loc.GetString("Settings.EmptyBetweenSections", "Пустых между разделами:");
        TxtReservesHeader.Text = loc.GetString("Settings.ReservesHeader", "Резерв позиций по разделам:");
        TxtResComplexes.Text = loc.GetString("Settings.ResComplexes", "Комплексы:");
        TxtResAssembly.Text = loc.GetString("Settings.ResAssembly", "Сбор. ед.:");
        TxtResParts.Text = loc.GetString("Settings.ResParts", "Детали:");
        TxtResStandard.Text = loc.GetString("Settings.ResStandard", "Стандарт.:");
        TxtResOther.Text = loc.GetString("Settings.ResOther", "Прочие:");
        TxtResMaterials.Text = loc.GetString("Settings.ResMaterials", "Материалы:");
        TxtResKits.Text = loc.GetString("Settings.ResKits", "Комплекты:");
        TxtUpdatesSection.Text = loc.GetString("Settings.UpdatesSection", "Автоматическая проверка обновлений");
        TxtAutoUpdatesLabel.Text = loc.GetString("Settings.AutoCheckUpdates", "Проверять обновления при запуске программы");
        TxtVersionSection.Text = loc.GetString("Settings.VersionSection", "Версия программы");
        TxtCurrentVersion.Text = string.Format(loc.GetString("Settings.CurrentVersionFmt", "Текущая версия: v{0}"), ver);
        TxtCheckUpdates.Text = loc.GetString("Settings.CheckNow", "Проверить обновления");
        BtnInstallUpdate.Content = loc.GetString("Settings.InstallUpdate", "Установить");
        BtnClose.Content = loc.GetString("Settings.Close", "Закрыть");
        RefreshUpdateChannelLabels();
        ApplyUpdateStatusText();
    }

    private sealed record UpdateChannelOption(string Id, string Label);

    private void PopulateUpdateChannelItems(string? currentChannel)
    {
        var selectedId = string.Equals(currentChannel, "prerelease", StringComparison.OrdinalIgnoreCase)
            ? "prerelease"
            : "stable";
        var loc = LocalizationManager.Instance;
        CmbUpdateChannel.ItemsSource = new[]
        {
            new UpdateChannelOption("stable", loc.GetString("Settings.ChannelStable", "Стабильный")),
            new UpdateChannelOption("prerelease", loc.GetString("Settings.ChannelPrerelease", "Бета (prerelease)"))
        };
        CmbUpdateChannel.DisplayMemberPath = nameof(UpdateChannelOption.Label);
        CmbUpdateChannel.SelectedValuePath = nameof(UpdateChannelOption.Id);
        CmbUpdateChannel.SelectedValue = selectedId;
    }

    private void RefreshUpdateChannelLabels()
    {
        var current = CmbUpdateChannel.SelectedValue as string;
        var prevInit = _isInitializing;
        _isInitializing = true;
        try
        {
            PopulateUpdateChannelItems(current);
        }
        finally
        {
            _isInitializing = prevInit;
        }
    }

    private void OnFormattingSettingChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        SavePersistentSettings();
    }

    private void OnUpdateChannelChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_isInitializing) return;
        SavePersistentSettings();
    }

    private static int ParseClampedInt(string? raw, int fallback, int min, int max) =>
        int.TryParse((raw ?? string.Empty).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? Math.Clamp(parsed, min, max)
            : fallback;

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
