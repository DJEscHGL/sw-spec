using System;
using System.Diagnostics;
using System.Windows.Input;
using SWSpec.Core.Services;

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

        NewVersion = updateResult.LatestVersion;
        CurrentVersion = updateResult.CurrentVersion;
        ReleaseTitle = string.IsNullOrWhiteSpace(updateResult.ReleaseTitle)
            ? $"Обновление {updateResult.LatestVersion}"
            : updateResult.ReleaseTitle;
        ReleaseNotes = string.IsNullOrWhiteSpace(updateResult.ReleaseNotes)
            ? "Информация об изменениях в данном выпуске отсутствует."
            : updateResult.ReleaseNotes;
        ReleaseDateText = updateResult.PublishedAt.HasValue
            ? updateResult.PublishedAt.Value.ToLocalTime().ToString("dd.MM.yyyy")
            : "Не указана";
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
        if (!bytes.HasValue || bytes.Value <= 0)
        {
            return "Не указан";
        }

        double value = bytes.Value;
        if (value >= 1024 * 1024)
        {
            return $"{value / (1024 * 1024):0.##} МБ";
        }

        if (value >= 1024)
        {
            return $"{value / 1024:0.#} КБ";
        }

        return $"{bytes.Value} Б";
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
