using System;
using System.Collections.Generic;

namespace SWSpec.Core.Configuration;

/// <summary>
/// Конфигурация сопоставления пользовательских свойств SolidWorks с графами спецификации и штампа
/// (соответствует файлу config/property_mappings.json).
/// </summary>
public sealed class PropertyMappingConfig
{
    public string Description { get; set; } = "Таблица сопоставления свойств SolidWorks с графами спецификации ЕСКД (ГОСТ 2.106-96)";
    public string Version { get; set; } = "1.0";

    /// <summary>
    /// Словарь сопоставлений: ключ графы (Format, Designation, Name, DevelopedBy и т.д.) -> описание и список имен свойств.
    /// </summary>
    public Dictionary<string, ColumnMapping> Columns { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Возвращает список имен-кандидатов свойств SolidWorks для указанной графы.
    /// </summary>
    public IReadOnlyList<string> GetCandidates(string columnKey)
    {
        if (string.IsNullOrWhiteSpace(columnKey))
        {
            return Array.Empty<string>();
        }

        if (Columns.TryGetValue(columnKey.Trim(), out var mapping) && mapping.CandidateProperties.Count > 0)
        {
            return mapping.CandidateProperties;
        }

        return Array.Empty<string>();
    }

    /// <summary>
    /// Извлекает первое непустое значение свойства из словаря свойств SolidWorks по заданному ключу графы.
    /// </summary>
    public string? ResolveValue(string columnKey, IDictionary<string, string>? properties)
    {
        if (properties == null || properties.Count == 0)
        {
            return null;
        }

        var candidates = GetCandidates(columnKey);
        foreach (var candidate in candidates)
        {
            if (string.IsNullOrWhiteSpace(candidate))
            {
                continue;
            }

            if (TryGetCaseInsensitive(properties, candidate.Trim(), out var value) &&
                !string.IsNullOrWhiteSpace(value))
            {
                return value.Trim();
            }
        }

        return null;
    }

    private static bool TryGetCaseInsensitive(IDictionary<string, string> properties, string key, out string value)
    {
        if (properties.TryGetValue(key, out value!))
        {
            return true;
        }

        foreach (var pair in properties)
        {
            if (string.Equals(pair.Key, key, StringComparison.OrdinalIgnoreCase))
            {
                value = pair.Value;
                return true;
            }
        }

        value = string.Empty;
        return false;
    }

    /// <summary>
    /// Встроенная схема свойств <c>swTemplates</c>, участвующих в формировании строк спецификации.
    /// Свойства <c>Заготовка</c>, <c>Типоразмер</c>, <c>Материал</c>, <c>Масса</c> в таблицу спецификации не переносятся.
    /// </summary>
    public static readonly IReadOnlyList<string> BuiltInSpecPropertyNames = new[]
    {
        "Формат",
        "Обозначение",
        "Наименование",
        "Примечание",
        "Раздел"
    };

    /// <summary>
    /// Встроенные служебные свойства SolidWorks Toolbox для распознавания стандартного крепежа.
    /// </summary>
    public static readonly IReadOnlyList<string> BuiltInToolboxPropertyNames = new[]
    {
        "file_name_as_product_name",
        "IsFastener",
        "SwToolboxPartType"
    };

    /// <summary>
    /// Свойства шаблонов <c>swTemplates</c>, которые намеренно НЕ используются при заполнении таблицы спецификации.
    /// </summary>
    public static readonly IReadOnlySet<string> NonSpecTemplateProperties = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "Заготовка",
        "Типоразмер",
        "Материал",
        "Масса"
    };

    /// <summary>
    /// Создает конфигурацию сопоставления свойств по умолчанию (встроенная схема <c>swTemplates</c> + Toolbox).
    /// Приоритет чтения в SolidWorks: сначала свойства активной конфигурации (Config), затем общие (Global).
    /// </summary>
    public static PropertyMappingConfig CreateDefault() => new()
    {
        Version = "2.0",
        Columns = new Dictionary<string, ColumnMapping>(StringComparer.OrdinalIgnoreCase)
        {
            // Основные 5 свойств swTemplates для строк спецификации
            ["Format"]      = new("Формат", new() { "Формат", "Format" }),
            ["Designation"] = new("Обозначение", new() { "Обозначение", "Designation" }),
            ["Name"]        = new("Наименование", new() { "Наименование", "Description" }),
            ["Note"]        = new("Примечание", new() { "Примечание", "Note" }),
            ["Section"]     = new("Раздел", new() { "Раздел", "Section" }),

            // Признаки SolidWorks Toolbox
            ["ToolboxFileNameAsProductName"] = new("Имя файла как наименование (Toolbox)", new() { "file_name_as_product_name" }),
            ["ToolboxIsFastener"]            = new("Признак крепежа SolidWorks Toolbox", new() { "IsFastener", "SwToolboxPartType" }),

            // Вспомогательные графы и штамп (совместимость со схемами)
            ["Zone"]               = new("Зона", new() { "Зона", "Zone" }),
            ["Position"]           = new("Поз.", new() { "Позиция", "Position", "ItemNo" }),
            ["Quantity"]           = new("Кол.", new() { "Количество", "Qty", "Quantity" }),
            ["WrapBreaks"]         = new("Переносы", new() { "Переносы", "WrapBreaks" }),
            ["PrimaryApplication"] = new("Перв. примен.", new() { "ППрим", "Перв. примен.", "PrimaryApplication" }),
            ["DevelopedBy"]        = new("Разраб.", new() { "Разработал", "Разраб.", "DevelopedBy", "Author" }),
            ["CheckedBy"]          = new("Пров.", new() { "Проверил", "Пров.", "CheckedBy" }),
            ["TechControlBy"]      = new("Т.контр.", new() { "ТКонтр", "Т.контр.", "TechControlBy" }),
            ["NormControlBy"]      = new("Н.контр.", new() { "НКонтр", "Н.контр.", "NormControlBy" }),
            ["ApprovedBy"]         = new("Утв.", new() { "Утвердил", "Утв.", "ApprovedBy" }),
            ["Organization"]       = new("Организация", new() { "Организация", "Organization", "Company" }),
            ["Letter1"]            = new("Литера 1", new() { "Литера", "Литера1", "Letter1" })
        }
    };
}

/// <summary>
/// Описание сопоставления одной графы спецификации со списком свойств-кандидатов SolidWorks.
/// </summary>
public sealed class ColumnMapping
{
    public string ColumnTitle { get; set; } = string.Empty;
    public List<string> CandidateProperties { get; set; } = new();

    public ColumnMapping()
    {
    }

    public ColumnMapping(string columnTitle, List<string> candidateProperties)
    {
        ColumnTitle         = columnTitle;
        CandidateProperties = candidateProperties;
    }
}
