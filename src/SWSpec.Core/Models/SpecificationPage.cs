using System.Collections.Generic;

namespace SWSpec.Core.Models;

/// <summary>
/// Сформированный лист спецификации (Лист 1 — Форма 2 / 26 строк; Листы 2+ — Форма 2а / 30 строк).
/// </summary>
public sealed class SpecificationPage
{
    /// <summary>Порядковый номер листа (1..N).</summary>
    public int PageNumber { get; set; } = 1;

    /// <summary>Общее количество листов в документе.</summary>
    public int TotalPages { get; set; } = 1;

    /// <summary>Признак первого листа (основная надпись Форма 2, 185x40 мм).</summary>
    public bool IsFirstSheet => PageNumber == 1;

    /// <summary>Максимальная вместимость строк на данном листе.</summary>
    public int MaxRows { get; set; } = 26;

    /// <summary>Строки спецификации, размещенные на данном листе.</summary>
    public List<SpecificationRow> Rows { get; set; } = new();

    /// <summary>Основная надпись данного листа (с проставленными SheetNumber и TotalSheets).</summary>
    public StampData Stamp { get; set; } = new();

    /// <summary>Количество оставшихся свободных строк на листе.</summary>
    public int FreeRowsCount => MaxRows > Rows.Count ? MaxRows - Rows.Count : 0;
}
