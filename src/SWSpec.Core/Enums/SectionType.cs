using System;

namespace SWSpec.Core.Enums;

/// <summary>
/// Восемь стандартных разделов спецификации по ГОСТ 2.106-96
/// (значения 1..8 полностью соответствуют схеме SWR specification.xsd).
/// </summary>
public enum SectionType
{
    /// <summary>1 — Документация.</summary>
    Documentation = 1,

    /// <summary>2 — Комплексы.</summary>
    Complexes = 2,

    /// <summary>3 — Сборочные единицы.</summary>
    AssemblyUnits = 3,

    /// <summary>4 — Детали.</summary>
    Parts = 4,

    /// <summary>5 — Стандартные изделия.</summary>
    StandardProducts = 5,

    /// <summary>6 — Прочие изделия.</summary>
    OtherProducts = 6,

    /// <summary>7 — Материалы.</summary>
    Materials = 7,

    /// <summary>8 — Комплекты.</summary>
    Kits = 8
}

/// <summary>
/// Вспомогательные методы для работы с разделами спецификации по ГОСТ 2.106-96.
/// </summary>
public static class SectionTypeExtensions
{
    /// <summary>
    /// Возвращает каноническое русское наименование раздела по ГОСТ 2.106-96.
    /// </summary>
    public static string GetRussianTitle(this SectionType section) => section switch
    {
        SectionType.Documentation    => "Документация",
        SectionType.Complexes        => "Комплексы",
        SectionType.AssemblyUnits    => "Сборочные единицы",
        SectionType.Parts            => "Детали",
        SectionType.StandardProducts => "Стандартные изделия",
        SectionType.OtherProducts    => "Прочие изделия",
        SectionType.Materials        => "Материалы",
        SectionType.Kits             => "Комплекты",
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, "Неизвестный раздел спецификации.")
    };

    /// <summary>
    /// Возвращает английское наименование раздела для локализованного интерфейса.
    /// </summary>
    public static string GetEnglishTitle(this SectionType section) => section switch
    {
        SectionType.Documentation    => "Documentation",
        SectionType.Complexes        => "Complexes",
        SectionType.AssemblyUnits    => "Sub-assemblies",
        SectionType.Parts            => "Parts",
        SectionType.StandardProducts => "Standard components",
        SectionType.OtherProducts    => "Other components",
        SectionType.Materials        => "Materials",
        SectionType.Kits             => "Kits",
        _ => throw new ArgumentOutOfRangeException(nameof(section), section, "Unknown specification section.")
    };

    /// <summary>
    /// Возвращает заголовок раздела с учетом кода языка (ru-RU / en-US).
    /// </summary>
    public static string GetTitle(this SectionType section, string? languageCode = "ru-RU")
    {
        if (!string.IsNullOrWhiteSpace(languageCode) &&
            languageCode.StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            return section.GetEnglishTitle();
        }

        return section.GetRussianTitle();
    }

    /// <summary>
    /// Указывает, присваиваются ли позиционные номера строкам данного раздела по ГОСТ 2.106-96.
    /// Для раздела «Документация» графа «Поз.» не заполняется.
    /// </summary>
    public static bool UsesPositionNumbers(this SectionType section) =>
        section != SectionType.Documentation;

    /// <summary>
    /// Пытается распознать раздел спецификации по строковому наименованию (русскому, английскому или числовому коду).
    /// </summary>
    public static bool TryParseSection(string? value, out SectionType section)
    {
        section = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var normalized = value.Trim();

        if (int.TryParse(normalized, out var numeric) && Enum.IsDefined(typeof(SectionType), numeric))
        {
            section = (SectionType)numeric;
            return true;
        }

        if (Enum.TryParse<SectionType>(normalized, ignoreCase: true, out var parsedEnum) &&
            Enum.IsDefined(typeof(SectionType), parsedEnum))
        {
            section = parsedEnum;
            return true;
        }

        var lower = normalized.ToLowerInvariant();
        if (lower.Contains("документ") || lower.Contains("document"))
        {
            section = SectionType.Documentation;
            return true;
        }

        if (lower.Contains("комплекс") || lower.Contains("complex"))
        {
            section = SectionType.Complexes;
            return true;
        }

        if (lower.Contains("сбороч") || lower.Contains("сборк") || lower.Contains("assembl"))
        {
            section = SectionType.AssemblyUnits;
            return true;
        }

        if (lower.Contains("детал") || lower is "part" or "parts")
        {
            section = SectionType.Parts;
            return true;
        }

        if (lower.Contains("стандарт") || lower.Contains("standard") || lower.Contains("крепеж"))
        {
            section = SectionType.StandardProducts;
            return true;
        }

        if (lower.Contains("проч") || lower.Contains("покупн") || lower.Contains("other") || lower.Contains("purchased"))
        {
            section = SectionType.OtherProducts;
            return true;
        }

        if (lower.Contains("материал") || lower.Contains("material"))
        {
            section = SectionType.Materials;
            return true;
        }

        if (lower.Contains("комплект") || lower is "kit" or "kits")
        {
            section = SectionType.Kits;
            return true;
        }

        return false;
    }
}
