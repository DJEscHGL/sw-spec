using System.Collections.Generic;
using System.Linq;
using SWSpec.Core.Enums;

namespace SWSpec.Core.Models;

/// <summary>
/// Раздел спецификации по ГОСТ 2.106-96 (например, «Документация», «Сборочные единицы», «Детали» и т.д.).
/// </summary>
public sealed class SpecificationSection
{
    /// <summary>Тип раздела (1..8 по ГОСТ 2.106-96).</summary>
    public SectionType SectionType { get; set; }

    /// <summary>Отображаемый заголовок раздела (например, «Детали»).</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Строки компонентов данного раздела (без учета служебной строки заголовка).</summary>
    public List<SpecificationRow> Rows { get; set; } = new();

    /// <summary>Количество резервных позиций в конце данного раздела.</summary>
    public int ReservePositions { get; set; }

    /// <summary>Количество пустых строк после заголовка раздела (по умолчанию 1 по ГОСТ 2.106).</summary>
    public int EmptyLinesAfterHeader { get; set; } = 1;

    /// <summary>Количество пустых строк после завершения раздела перед следующим разделом (по умолчанию 1).</summary>
    public int EmptyLinesAfterSection { get; set; } = 1;

    /// <summary>Признак блока «Переменные данные для исполнений» групповой спецификации (Вариант А/В).</summary>
    public bool IsVariableDataSection { get; set; }

    /// <summary>Порядок следования раздела (по умолчанию соответствует номеру SectionType 1..8).</summary>
    public int SortOrder => IsVariableDataSection ? 100 : (int)SectionType;

    /// <summary>Указывает, содержит ли раздел хотя бы одну строку компонента.</summary>
    public bool HasComponents => Rows.Any(r => r.Kind == RowKind.Component);

    public SpecificationSection()
    {
    }

    public SpecificationSection(SectionType sectionType, string? languageCode = "ru-RU")
    {
        SectionType = sectionType;
        Title       = sectionType.GetTitle(languageCode);
    }
}
