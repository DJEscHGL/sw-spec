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

    /// <summary>
    /// Нормализует многострочное текстовое свойство SolidWorks: приводит переносы к <c>\n</c>,
    /// обрезает пробелы в каждой строке и убирает пустые строки, сохраняя все слова.
    /// </summary>
    public static string NormalizeMultilineProperty(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var lines = value.Replace("\r\n", "\n").Replace('\r', '\n')
            .Split('\n')
            .Select(l => string.Join(" ", l.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)))
            .Where(l => l.Length > 0);
        return string.Join("\n", lines);
    }

    /// <summary>
    /// Проверяет, похож ли токен на конструкторское обозначение (содержит цифру, точку или дефис).
    /// </summary>
    public static bool LooksLikeDesignation(string? token) =>
        !string.IsNullOrWhiteSpace(token) &&
        token.Trim().Any(ch => char.IsDigit(ch) || ch == '.' || ch == '-');

    /// <summary>
    /// Определяет «Обозначение» и «Наименование» корневой сборки для штампа.
    /// Пустые свойства дополняются из имени файла: сначала по «_», затем по пробелу —
    /// только если первое слово похоже на обозначение; иначе многословное имя сохраняется целиком.
    /// </summary>
    public static (string Designation, string Name) ResolveRootAssemblyIdentity(
        string? propDesignation,
        string? propName,
        string? filePathOrTitle)
    {
        var desig = (propDesignation ?? string.Empty).Trim();
        var name = NormalizeMultilineProperty(propName);

        if ((desig.Length > 0 && name.Length > 0) || string.IsNullOrWhiteSpace(filePathOrTitle))
        {
            return (desig, name);
        }

        var stem = Path.GetFileNameWithoutExtension(filePathOrTitle.Trim())?.Trim() ?? string.Empty;
        if (stem.Length == 0)
        {
            return (desig, name);
        }

        string fileDesig = string.Empty;
        string fileName = string.Empty;

        var uIdx = stem.IndexOf('_');
        var spaceIdx = stem.IndexOf(' ');
        if (uIdx > 0 && uIdx < stem.Length - 1)
        {
            fileDesig = stem[..uIdx].Trim();
            fileName = stem[(uIdx + 1)..].Trim();
        }
        else if (spaceIdx > 0 && spaceIdx < stem.Length - 1 && LooksLikeDesignation(stem[..spaceIdx]))
        {
            fileDesig = stem[..spaceIdx].Trim();
            fileName = stem[(spaceIdx + 1)..].Trim();
        }
        else if (spaceIdx < 0 && LooksLikeDesignation(stem))
        {
            fileDesig = stem;
        }
        else
        {
            // Многословное название без кода обозначения (например «Каркас нижний») сохраняется целиком
            fileName = stem;
        }

        if (desig.Length == 0) desig = fileDesig;
        if (name.Length == 0) name = fileName;
        return (desig, name);
    }
}
