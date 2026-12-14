using System;
using System.Collections.Generic;
using SWSpec.Core.Enums;

namespace SWSpec.Core.Configuration;

/// <summary>
/// Корневые настройки приложения (соответствуют файлу config/settings.json).
/// </summary>
public sealed class AppSettings
{
    public GeneralSettings General { get; set; } = new();
    public UpdateSettings Updates { get; set; } = new();
    public PaginationSettings Pagination { get; set; } = new();
    public FormattingSettings Formatting { get; set; } = new();
}

/// <summary>
/// Общие параметры отображения, темы и локализации.
/// </summary>
public sealed class GeneralSettings
{
    public string Theme { get; set; } = "Dark";
    public string Language { get; set; } = "ru-RU";
    public string FontFamily { get; set; } = "ГОСТ тип А";
    public string FontPath { get; set; } = "Fonts/GOST-TypeA.ttf";
    public double FontSize { get; set; } = 12.0;
    public string ActiveProfileName { get; set; } = "default";
    public bool SplitViewTableAndPreview { get; set; } = false;
}

/// <summary>
/// Настройки проверки и загрузки обновлений (GitHub Releases).
/// </summary>
public sealed class UpdateSettings
{
    public bool AutoCheckOnStartup { get; set; } = true;
    public int CheckFrequencyDays { get; set; } = 1;
    public DateTime? LastCheckDate { get; set; }
    public string RepositoryOwner { get; set; } = "";
    public string RepositoryName { get; set; } = "";
    public string UpdateChannel { get; set; } = "stable";
    public string GitHubToken { get; set; } = "";
}

/// <summary>
/// Параметры пагинации и резервирования позиций по ГОСТ 2.106-96.
/// </summary>
public sealed class PaginationSettings
{
    /// <summary>Количество пустых строк после заголовка раздела (по ГОСТ 2.106 — 1).</summary>
    public int EmptyLinesAfterHeader { get; set; } = 1;

    /// <summary>Количество пустых строк между разделами спецификации.</summary>
    public int EmptyLinesBetweenSections { get; set; } = 1;

    /// <summary>Резервные позиции в конце каждого раздела (ключ — имя значения SectionType).</summary>
    public Dictionary<string, int> ReservePositionsPerSection { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(SectionType.Documentation)]    = 0,
        [nameof(SectionType.Complexes)]        = 2,
        [nameof(SectionType.AssemblyUnits)]    = 2,
        [nameof(SectionType.Parts)]            = 5,
        [nameof(SectionType.StandardProducts)] = 3,
        [nameof(SectionType.OtherProducts)]    = 2,
        [nameof(SectionType.Materials)]        = 1,
        [nameof(SectionType.Kits)]             = 0
    };

    /// <summary>Максимальное число строк на первом листе (Форма 2, ГОСТ 2.106 — 26 строк).</summary>
    public int MaxLinesFirstPage { get; set; } = 26;

    /// <summary>Максимальное число строк на последующих листах (Форма 2а, ГОСТ 2.106 — 30 строк).</summary>
    public int MaxLinesSubsequentPages { get; set; } = 30;

    /// <summary>
    /// Возвращает число резервных позиций для указанного раздела.
    /// </summary>
    public int GetReservePositions(SectionType section)
    {
        if (!section.UsesPositionNumbers())
        {
            return 0;
        }

        if (ReservePositionsPerSection.TryGetValue(section.ToString(), out var count))
        {
            return Math.Max(0, count);
        }

        return 0;
    }

    /// <summary>
    /// Устанавливает число резервных позиций для указанного раздела.
    /// </summary>
    public void SetReservePositions(SectionType section, int count)
    {
        ReservePositionsPerSection[section.ToString()] = section.UsesPositionNumbers() ? Math.Max(0, count) : 0;
    }
}

/// <summary>
/// Параметры форматирования и переноса длинных строк.
/// </summary>
public sealed class FormattingSettings
{
    public bool AutoWrapText { get; set; } = true;
    public bool SaveWrapBreaksToCadProperty { get; set; } = true;
    public string WrapPropertyName { get; set; } = "Переносы";
}

/// <summary>
/// Пользовательские настройки сессии (последние файлы, окно, выбранный профиль).
/// </summary>
public sealed class UserSettings
{
    public string SelectedProfile { get; set; } = "default";
    public string LastOpenedDirectory { get; set; } = string.Empty;
    public string LastExportDirectory { get; set; } = string.Empty;
    public double PreviewZoomPercent { get; set; } = 100.0;
    public List<string> RecentFiles { get; set; } = new();
}
