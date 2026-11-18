using System;
using System.Collections.Generic;
using System.Linq;

namespace SWSpec.Core.Configuration;

/// <summary>
/// Геометрические размеры бланка спецификации по ГОСТ 2.106-96 и ГОСТ 2.104-2006
/// (соответствует файлу templates/tables/blank_dimensions.json).
/// </summary>
public sealed class BlankDimensionsConfig
{
    public string Description { get; set; } = "Точные геометрические размеры спецификации по ГОСТ 2.106-96 и ГОСТ 2.104-2006 (в мм)";
    public SheetGeometry Sheet { get; set; } = new();
    public TableGeometry Table { get; set; } = new();
    public StampsGeometry Stamps { get; set; } = new();
    public SideMarginBoxesGeometry SideMarginBoxes { get; set; } = new();

    /// <summary>
    /// Возвращает точную ширину графы таблицы в миллиметрах (по ГОСТ 2.106: Формат=6, Зона=6, Поз=8, Обозначение=70, Наименование=63, Кол=10, Примечание=22).
    /// </summary>
    public double GetColumnWidthMm(string columnKey)
    {
        var column = Table.Columns.FirstOrDefault(c =>
            string.Equals(c.Key, columnKey, StringComparison.OrdinalIgnoreCase));

        return column?.WidthMm ?? columnKey.ToLowerInvariant() switch
        {
            "format"      => 6.0,
            "zone"        => 6.0,
            "position"    => 8.0,
            "designation" => 70.0,
            "name"        => 63.0,
            "quantity"    => 10.0,
            "note"        => 22.0,
            _             => 63.0
        };
    }

    public static BlankDimensionsConfig CreateDefault() => new()
    {
        Table = new TableGeometry
        {
            WidthMm = 185.0,
            HeaderHeightMm = 15.0,
            RowHeightMm = 8.0,
            Columns = new List<ColumnDimension>
            {
                new() { Key = "Format", Title = "Формат", WidthMm = 6.0, Alignment = "Center" },
                new() { Key = "Zone", Title = "Зона", WidthMm = 6.0, Alignment = "Center" },
                new() { Key = "Position", Title = "Поз.", WidthMm = 8.0, Alignment = "Center" },
                new() { Key = "Designation", Title = "Обозначение", WidthMm = 70.0, Alignment = "Left" },
                new() { Key = "Name", Title = "Наименование", WidthMm = 63.0, Alignment = "Left" },
                new() { Key = "Quantity", Title = "Кол.", WidthMm = 10.0, Alignment = "Center" },
                new() { Key = "Note", Title = "Примечание", WidthMm = 22.0, Alignment = "Left" }
            }
        },
        Stamps = new StampsGeometry
        {
            Sheet1 = new StampGeometry { Type = "Form2", HeightMm = 40.0, WidthMm = 185.0, MaxLines = 26 },
            Sheet2Plus = new StampGeometry { Type = "Form2a", HeightMm = 15.0, WidthMm = 185.0, MaxLines = 30 }
        }
    };
}

public sealed class SheetGeometry
{
    public string Format { get; set; } = "A4";
    public string Orientation { get; set; } = "Portrait";
    public double WidthMm { get; set; } = 210.0;
    public double HeightMm { get; set; } = 297.0;
    public SheetMargins MarginsMm { get; set; } = new();
}

public sealed class SheetMargins
{
    public double Left { get; set; } = 20.0;
    public double Top { get; set; } = 5.0;
    public double Right { get; set; } = 5.0;
    public double Bottom { get; set; } = 5.0;
}

public sealed class TableGeometry
{
    public double WidthMm { get; set; } = 185.0;
    public double HeaderHeightMm { get; set; } = 15.0;
    public double RowHeightMm { get; set; } = 8.0;
    public List<ColumnDimension> Columns { get; set; } = new();
}

public sealed class ColumnDimension
{
    public string Key { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public double WidthMm { get; set; }
    public string Alignment { get; set; } = "Left";
}

public sealed class StampsGeometry
{
    public StampGeometry Sheet1 { get; set; } = new() { Type = "Form2", HeightMm = 40.0, WidthMm = 185.0, MaxLines = 26 };
    public StampGeometry Sheet2Plus { get; set; } = new() { Type = "Form2a", HeightMm = 15.0, WidthMm = 185.0, MaxLines = 30 };
}

public sealed class StampGeometry
{
    public string Type { get; set; } = string.Empty;
    public double HeightMm { get; set; }
    public double WidthMm { get; set; } = 185.0;
    public int MaxLines { get; set; }
}

public sealed class SideMarginBoxesGeometry
{
    public double WidthMm { get; set; } = 20.0;
    public List<SideBoxDimension> BottomUpBoxes { get; set; } = new();
    public List<SideBoxDimension> TopBoxes { get; set; } = new();
}

public sealed class SideBoxDimension
{
    public string Key { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public double HeightMm { get; set; }
}
