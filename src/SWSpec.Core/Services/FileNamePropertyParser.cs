using System;
using System.IO;
using System.Linq;

namespace SWSpec.Core.Services;

/// <summary>
/// Результат разбора имени файла SolidWorks формата «Обозначение_Наименование».
/// </summary>
public sealed record FileNamePropertyParseResult(string BaseDesignation, string BaseName);

/// <summary>
/// Разбирает имя файла САПР в формате «Обозначение_Наименование» и формирует обозначение с учётом конфигурации
/// (логика макроса FileNameAsProp).
/// </summary>
public static class FileNamePropertyParser
{
    /// <summary>
    /// Разбирает путь или имя файла по первому символу «_».
    /// Возвращает <c>null</c>, если разделитель отсутствует либо одна из частей пуста.
    /// </summary>
    public static FileNamePropertyParseResult? Parse(string? filePathOrName)
    {
        if (string.IsNullOrWhiteSpace(filePathOrName))
        {
            return null;
        }

        var stem = Path.GetFileNameWithoutExtension(filePathOrName.Trim());
        if (string.IsNullOrWhiteSpace(stem))
        {
            return null;
        }

        var underscoreIdx = stem.IndexOf('_');
        if (underscoreIdx <= 0 || underscoreIdx >= stem.Length - 1)
        {
            return null;
        }

        var designation = stem[..underscoreIdx].Trim();
        var name = stem[(underscoreIdx + 1)..].Trim();
        if (designation.Length == 0 || name.Length == 0)
        {
            return null;
        }

        return new FileNamePropertyParseResult(designation, name);
    }

    /// <summary>
    /// Определяет, является ли конфигурация базовой (не добавляющей суффикс исполнения).
    /// </summary>
    public static bool IsBaseConfiguration(string? configurationName)
    {
        if (string.IsNullOrWhiteSpace(configurationName))
        {
            return true;
        }

        var trimmed = configurationName.Trim();
        return string.Equals(trimmed, "По умолчанию", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "Default", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "00", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Формирует значение свойства «Обозначение» для указанной конфигурации:
    /// базовые («По умолчанию», «Default», «00») — без суффикса;
    /// «-01» — дописывается как есть; «01» (только цифры) — автоматически добавляется дефис («-01»).
    /// </summary>
    public static string FormatDesignationForConfiguration(string baseDesignation, string? configurationName)
    {
        if (string.IsNullOrWhiteSpace(baseDesignation))
        {
            return string.Empty;
        }

        if (IsBaseConfiguration(configurationName))
        {
            return baseDesignation.Trim();
        }

        var conf = configurationName!.Trim();
        if (conf.StartsWith('-'))
        {
            return baseDesignation.Trim() + conf;
        }

        if (conf.All(char.IsDigit))
        {
            return $"{baseDesignation.Trim()}-{conf}";
        }

        return baseDesignation.Trim() + conf;
    }
}
