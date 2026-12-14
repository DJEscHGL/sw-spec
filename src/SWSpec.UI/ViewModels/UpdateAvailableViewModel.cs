using System;
using System.Diagnostics;
using System.Windows.Input;
using SWSpec.Core.Services;
using SWSpec.UI.Services;

namespace SWSpec.UI.ViewModels;

/// <summary>
/// ViewModel диалогового окна информации о доступном обновлении SW-Specification.
/// Отображает номер версии, дату, заголовок и подробный список изменений (Release Notes).
/// </summary>
public sealed class UpdateAvailableViewModel : ViewModelBase
{
    private readonly UpdateCheckResult _updateResult;
    private bool? _dialogResult;

    public UpdateAvailableViewModel(UpdateCheckResult updateResult)
    {
        ArgumentNullException.ThrowIfNull(updateResult);
        _updateResult = updateResult;

        var loc = LocalizationManager.Instance;
        var isRu = loc.IsRussian;
        NewVersion = updateResult.LatestVersion;
        CurrentVersion = updateResult.CurrentVersion;
        ReleaseTitle = string.IsNullOrWhiteSpace(updateResult.ReleaseTitle)
            ? loc.Format("Update.FallbackTitleFmt", isRu ? "Обновление {0}" : "Update {0}", updateResult.LatestVersion)
            : updateResult.ReleaseTitle;
        ReleaseNotes = string.IsNullOrWhiteSpace(updateResult.ReleaseNotes)
            ? loc.GetString("Update.NoNotes", isRu ? "Информация об изменениях в данном выпуске отсутствует." : "No release notes provided for this version.")
            : updateResult.ReleaseNotes;
        ReleaseDateText = updateResult.PublishedAt.HasValue
            ? updateResult.PublishedAt.Value.ToLocalTime().ToString("dd.MM.yyyy")
            : loc.GetString("Update.NotSpecified", isRu ? "Не указана" : "Not specified");
        UpdateSizeText = FormatBytes(updateResult.DownloadSizeBytes);
        DownloadUrl = updateResult.DownloadUrl;
        ReleasePageUrl = updateResult.ReleasePageUrl;

        UpdateNowCommand = new RelayCommand(ExecuteUpdateNow);
        RemindLaterCommand = new RelayCommand(ExecuteRemindLater);
        OpenReleasePageCommand = new RelayCommand(ExecuteOpenReleasePage, () => !string.IsNullOrWhiteSpace(ReleasePageUrl));
    }

    /// <summary>
    /// Новая доступная версия приложения.
    /// </summary>
    public string NewVersion { get; }

    /// <summary>
    /// Текущая установленная версия приложения.
    /// </summary>
    public string CurrentVersion { get; }

    /// <summary>
    /// Заголовок релиза.
    /// </summary>
    public string ReleaseTitle { get; }

    /// <summary>
    /// Список изменений (Release Notes / Changelog).
    /// </summary>
    public string ReleaseNotes { get; }

    /// <summary>
    /// Текстовое представление даты публикации релиза.
    /// </summary>
    public string ReleaseDateText { get; }

    /// <summary>
    /// Текстовое представление размера пакета обновления.
    /// </summary>
    public string UpdateSizeText { get; }

    private static string FormatBytes(long? bytes)
    {
        var loc = LocalizationManager.Instance;
        var isRu = loc.IsRussian;
        if (!bytes.HasValue || bytes.Value <= 0)
        {
            return loc.GetString("Update.NotSpecifiedMasc", isRu ? "Не указан" : "Not specified");
        }

        double value = bytes.Value;
        if (value >= 1024 * 1024)
        {
            return $"{value / (1024 * 1024):0.##} {loc.GetString("Update.SizeUnitMB", isRu ? "МБ" : "MB")}";
        }

        if (value >= 1024)
        {
            return $"{value / 1024:0.#} {loc.GetString("Update.SizeUnitKB", isRu ? "КБ" : "KB")}";
        }

        return $"{bytes.Value} {loc.GetString("Update.SizeUnitB", isRu ? "Б" : "B")}";
    }

    /// <summary>
    /// Прямая ссылка на загрузку пакета обновления.
    /// </summary>
    public string DownloadUrl { get; }

    /// <summary>
    /// Ссылка на веб-страницу релиза на GitHub.
    /// </summary>
    public string ReleasePageUrl { get; }

    /// <summary>
    /// Исходный объект результата проверки обновлений.
    /// </summary>
    public UpdateCheckResult UpdateResult => _updateResult;

    /// <summary>
    /// Результат диалога: true — пользователь нажал «Обновить сейчас», false — «Напомнить позже».
    /// </summary>
    public bool? DialogResult
    {
        get => _dialogResult;
        set => SetField(ref _dialogResult, value);
    }

    /// <summary>
    /// Команда подтверждения обновления («Обновить сейчас»).
    /// </summary>
    public ICommand UpdateNowCommand { get; }

    /// <summary>
    /// Команда откладывания обновления («Напомнить позже»).
    /// </summary>
    public ICommand RemindLaterCommand { get; }

    /// <summary>
    /// Команда открытия страницы релиза в браузере.
    /// </summary>
    public ICommand OpenReleasePageCommand { get; }

    private void ExecuteUpdateNow()
    {
        DialogResult = true;
    }

    private void ExecuteRemindLater()
    {
        DialogResult = false;
    }

    private void ExecuteOpenReleasePage()
    {
        if (string.IsNullOrWhiteSpace(ReleasePageUrl)) return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = ReleasePageUrl,
                UseShellExecute = true
            });
        }
        catch
        {
            // Подавление ошибок при отсутствии сопоставленного браузера
        }
    }
}
