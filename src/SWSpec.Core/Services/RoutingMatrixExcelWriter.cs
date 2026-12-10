using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace SWSpec.Core.Services;

/// <summary>
/// Строка маршрутной ведомости («Шахматка»).
/// </summary>
public sealed record RoutingMatrixRow
{
    public int Level { get; init; }
    public int Quantity { get; init; }
    public bool IsAssembly { get; init; }
    public string DisplayName { get; init; } = string.Empty;
    public string Material { get; init; } = string.Empty;
    public bool Cutting { get; init; }
    public bool Bending { get; init; }
    public bool Locksmith { get; init; }
    public bool Turning { get; init; }
    public bool Milling { get; init; }
    public bool Welding { get; init; }
    public bool Print3D { get; init; }
    public bool AssemblyOp { get; init; }
    public bool Coating { get; init; }
    public string CoatingType { get; init; } = string.Empty;
    public bool Engraving { get; init; }
    public string Note { get; init; } = string.Empty;
}

/// <summary>
/// Автономный генератор Excel-файла «Шахматка» (маршрутная ведомость изготовления, <c>.xlsx</c>)
/// с собственным оформлением: ступенчатой иерархией в колонках A..F, вертикальными объединениями узлов,
/// отметками операций (X) и автоподбором высоты строк.
/// </summary>
public static class RoutingMatrixExcelWriter
{
    private const int HeaderRow = 1;
    private const int FirstDataRow = 2;
    private const int NameColFirst = 1; // A
    private const int NameColLast = 5;  // E
    private const int LastCol = 19;     // S

    private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PkgRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace CtNs = "http://schemas.openxmlformats.org/package/2006/content-types";

    private static readonly string[] ColumnHeaders =
    {
        "Наименование", "", "", "", "",
        "Кол-во", "Материал", "Резка", "Гибка", "Слесар.", "Токар.", "Фрез.",
        "Сварка", "На 3D", "Сборка", "Покрытие", "Тип покрытия", "Надпись", "Примечание"
    };

    // Ширины в единицах OpenXML (с учётом +0.71 отступа Excel, чтобы заголовки помещались в одну строку без обрезки)
    private static readonly double[] ColumnWidths =
    {
        9.14, 9.14, 9.14, 9.14, 40.86, // A..E (64px x4, 286px)
        11.00, 30.86,                  // F (Кол-во 77px), G (Материал 216px)
        7.14, 7.14, 8.86, 7.86, 7.29,  // H..L (Резка, Гибка, Слесар., Токар., Фрез.)
        8.29, 7.29, 8.57, 11.00,       // M..P (Сварка, На 3D, Сборка, Покрытие)
        27.86, 9.57, 34.57             // Q..S (Тип покрытия, Надпись, Примечание)
    };

    /// <summary>
    /// Формирует путь выходного файла рядом со сборкой: <c>&lt;ИмяСборки&gt; - Шахматка.xlsx</c>.
    /// </summary>
    public static string BuildOutputPath(string assemblyPath)
    {
        if (string.IsNullOrWhiteSpace(assemblyPath))
        {
            throw new ArgumentException("Путь к сборке не может быть пустым.", nameof(assemblyPath));
        }

        var dir = Path.GetDirectoryName(assemblyPath) ?? string.Empty;
        var baseName = Path.GetFileNameWithoutExtension(assemblyPath);
        var primary = Path.Combine(dir, $"{baseName} - Шахматка.xlsx");
        if (!File.Exists(primary))
        {
            return primary;
        }

        return Path.Combine(dir, $"{baseName} - Шахматка_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx");
    }

    /// <summary>
    /// Генерирует оформленный файл <c>.xlsx</c> маршрутной ведомости по списку строк иерархии.
    /// </summary>
    public static void WriteDocument(string outputPath, IReadOnlyList<RoutingMatrixRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            throw new ArgumentException("Путь выходного файла не может быть пустым.", nameof(outputPath));
        }

        var outDir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        var tempOutput = outputPath + ".tmp";
        try
        {
            if (File.Exists(tempOutput)) File.Delete(tempOutput);

            using (var archive = ZipFile.Open(tempOutput, ZipArchiveMode.Create))
            {
                WriteXmlEntry(archive, "[Content_Types].xml", BuildContentTypesXml());
                WriteXmlEntry(archive, "_rels/.rels", BuildRootRelsXml());
                WriteXmlEntry(archive, "xl/workbook.xml", BuildWorkbookXml());
                WriteXmlEntry(archive, "xl/_rels/workbook.xml.rels", BuildWorkbookRelsXml());
                WriteXmlEntry(archive, "xl/styles.xml", BuildStylesXml());
                WriteXmlEntry(archive, "xl/worksheets/sheet1.xml", BuildWorksheetXml(rows));
            }

            File.Move(tempOutput, outputPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tempOutput))
            {
                try { File.Delete(tempOutput); } catch { }
            }
        }
    }

    private static void WriteXmlEntry(ZipArchive archive, string entryName, XDocument doc)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        doc.Save(writer);
    }

    private static XDocument BuildContentTypesXml() =>
        new(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(CtNs + "Types",
                new XElement(CtNs + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(CtNs + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                new XElement(CtNs + "Override", new XAttribute("PartName", "/xl/workbook.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),
                new XElement(CtNs + "Override", new XAttribute("PartName", "/xl/worksheets/sheet1.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")),
                new XElement(CtNs + "Override", new XAttribute("PartName", "/xl/styles.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"))));

    private static XDocument BuildRootRelsXml() =>
        new(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(PkgRelNs + "Relationships",
                new XElement(PkgRelNs + "Relationship",
                    new XAttribute("Id", "rId1"),
                    new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"),
                    new XAttribute("Target", "xl/workbook.xml"))));

    private static XDocument BuildWorkbookXml() =>
        new(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(MainNs + "workbook",
                new XAttribute(XNamespace.Xmlns + "r", RelNs.NamespaceName),
                new XElement(MainNs + "sheets",
                    new XElement(MainNs + "sheet",
                        new XAttribute("name", "Шахматка"),
                        new XAttribute("sheetId", "1"),
                        new XAttribute(RelNs + "id", "rId1")))));

    private static XDocument BuildWorkbookRelsXml() =>
        new(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(PkgRelNs + "Relationships",
                new XElement(PkgRelNs + "Relationship",
                    new XAttribute("Id", "rId1"),
                    new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"),
                    new XAttribute("Target", "worksheets/sheet1.xml")),
                new XElement(PkgRelNs + "Relationship",
                    new XAttribute("Id", "rId2"),
                    new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"),
                    new XAttribute("Target", "styles.xml"))));

    // borderId:
    // 0: none
    // 1: thin/thin/thin/thin
    // 2: medium/medium/medium/medium (шапка, вертикальные объединения узлов)
    // 3: thin/thin/medium/thin (верх жирный)
    // 4: thin/thin/thin/medium (низ жирный)
    // 5: thin/thin/medium/medium (верх+низ жирные)
    // 6: medium/thin/medium/thin (лево+верх жирные)
    // 7: medium/thin/thin/medium (лево+низ жирные)
    // 8: medium/thin/medium/medium (лево+верх+низ жирные)
    // 9: medium/thin/thin/thin (лево жирное)
    // 10: thin/medium/medium/thin (право+верх жирные)
    // 11: thin/medium/thin/medium (право+низ жирные)
    // 12: thin/medium/medium/medium (право+верх+низ жирные)
    // 13: thin/medium/thin/thin (право жирное)

    private static XDocument BuildStylesXml()
    {
        var borders = new XElement(MainNs + "borders", new XAttribute("count", "14"),
            MakeBorder(null, null, null, null),                  // 0
            MakeBorder("thin", "thin", "thin", "thin"),          // 1
            MakeBorder("medium", "medium", "medium", "medium"),  // 2
            MakeBorder("thin", "thin", "medium", "thin"),        // 3
            MakeBorder("thin", "thin", "thin", "medium"),        // 4
            MakeBorder("thin", "thin", "medium", "medium"),      // 5
            MakeBorder("medium", "thin", "medium", "thin"),      // 6
            MakeBorder("medium", "thin", "thin", "medium"),      // 7
            MakeBorder("medium", "thin", "medium", "medium"),    // 8
            MakeBorder("medium", "thin", "thin", "thin"),        // 9
            MakeBorder("thin", "medium", "medium", "thin"),      // 10
            MakeBorder("thin", "medium", "thin", "medium"),      // 11
            MakeBorder("thin", "medium", "medium", "medium"),    // 12
            MakeBorder("thin", "medium", "thin", "thin"));       // 13

        // Собираем cellXfs через детерминированный маппер
        var xfs = new XElement(MainNs + "cellXfs");
        xfs.Add(MakeXf(0, 0, 0, null, null, false)); // 0: default

        // 1: Header cell (bold 11pt, без серой заливки, medium box)
        xfs.Add(MakeXf(1, 0, 2, "center", "center", true));

        // 2: Vertical hierarchy bracket cell (normal 11pt, center, medium box)
        xfs.Add(MakeXf(0, 0, 2, "center", "center", true));

        // Динамические стили для ячеек данных: (fontId 0/1/2, hAlign 0=left/1=center, borderId 1..13)
        // Индекс вычисляется через GetDataStyleIndex(...)
        for (var fontId = 0; fontId < 3; fontId++)
        {
            for (var hAlign = 0; hAlign < 2; hAlign++)
            {
                for (var borderId = 1; borderId <= 13; borderId++)
                {
                    xfs.Add(MakeXf(fontId, 0, borderId, hAlign == 0 ? "left" : "center", "center", true));
                }
            }
        }

        xfs.SetAttributeValue("count", xfs.Elements().Count().ToString(CultureInfo.InvariantCulture));

        return new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(MainNs + "styleSheet",
                new XElement(MainNs + "fonts", new XAttribute("count", "3"),
                    MakeFont(11, false), // 0: normal 11
                    MakeFont(11, true),  // 1: bold 11
                    MakeFont(12, true)), // 2: bold 12 (assemblies / parents)
                new XElement(MainNs + "fills", new XAttribute("count", "2"),
                    new XElement(MainNs + "fill", new XElement(MainNs + "patternFill", new XAttribute("patternType", "none"))),
                    new XElement(MainNs + "fill", new XElement(MainNs + "patternFill", new XAttribute("patternType", "gray125")))),
                borders,
                new XElement(MainNs + "cellStyleXfs", new XAttribute("count", "1"),
                    new XElement(MainNs + "xf", new XAttribute("numFmtId", "0"), new XAttribute("fontId", "0"), new XAttribute("fillId", "0"), new XAttribute("borderId", "0"))),
                xfs));
    }

    private static int GetDataStyleIndex(int fontId, bool centered, int borderId)
    {
        var hAlign = centered ? 1 : 0;
        return 3 + ((fontId * 2 + hAlign) * 13) + (borderId - 1);
    }

    private static int ResolveBorderId(bool topMed, bool botMed, bool leftMed, bool rightMed)
    {
        if (topMed && botMed && leftMed && rightMed) return 2;
        if (leftMed)
        {
            if (topMed && botMed) return 8;
            if (topMed) return 6;
            if (botMed) return 7;
            return 9;
        }
        if (rightMed)
        {
            if (topMed && botMed) return 12;
            if (topMed) return 10;
            if (botMed) return 11;
            return 13;
        }
        if (topMed && botMed) return 5;
        if (topMed) return 3;
        if (botMed) return 4;
        return 1;
    }

    private static XElement MakeFont(int size, bool bold)
    {
        var el = new XElement(MainNs + "font");
        if (bold) el.Add(new XElement(MainNs + "b"));
        el.Add(new XElement(MainNs + "sz", new XAttribute("val", size.ToString(CultureInfo.InvariantCulture))));
        el.Add(new XElement(MainNs + "name", new XAttribute("val", "Calibri")));
        return el;
    }

    private static XElement MakeBorder(string? left, string? right, string? top, string? bottom)
    {
        static XElement Side(string name, string? style) =>
            style == null
                ? new XElement(MainNs + name)
                : new XElement(MainNs + name, new XAttribute("style", style), new XElement(MainNs + "color", new XAttribute("auto", "1")));

        return new XElement(MainNs + "border",
            Side("left", left),
            Side("right", right),
            Side("top", top),
            Side("bottom", bottom),
            new XElement(MainNs + "diagonal"));
    }

    private static XElement MakeXf(int fontId, int fillId, int borderId, string? hAlign, string? vAlign, bool wrapText)
    {
        var xf = new XElement(MainNs + "xf",
            new XAttribute("numFmtId", "0"),
            new XAttribute("fontId", fontId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("fillId", fillId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("borderId", borderId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("xfId", "0"));

        if (fontId > 0) xf.Add(new XAttribute("applyFont", "1"));
        if (fillId > 0) xf.Add(new XAttribute("applyFill", "1"));
        if (borderId > 0) xf.Add(new XAttribute("applyBorder", "1"));

        if (hAlign != null || vAlign != null || wrapText)
        {
            xf.Add(new XAttribute("applyAlignment", "1"));
            var al = new XElement(MainNs + "alignment");
            if (hAlign != null) al.Add(new XAttribute("horizontal", hAlign));
            if (vAlign != null) al.Add(new XAttribute("vertical", vAlign));
            if (wrapText) al.Add(new XAttribute("wrapText", "1"));
            xf.Add(al);
        }

        return xf;
    }

    private static XDocument BuildWorksheetXml(IReadOnlyList<RoutingMatrixRow> rows)
    {
        var sheetData = new XElement(MainNs + "sheetData");
        var merges = new List<string>();

        // 1. Шапка (строка 1)
        var headerCells = new List<XElement>();
        for (var c = 1; c <= LastCol; c++)
        {
            var refStr = ColLetter(c) + HeaderRow;
            var text = ColumnHeaders[c - 1];
            headerCells.Add(string.IsNullOrEmpty(text)
                ? MakeEmptyCell(refStr, 1)
                : MakeTextCell(refStr, text, 1));
        }

        sheetData.Add(BuildRow(HeaderRow, 22, true, headerCells));
        merges.Add("A1:E1");

        // Предвычисляем вертикальные объединения для иерархии узлов
        var verticalMergeCellCoords = new HashSet<(int Row, int Col)>();
        for (var i = 0; i < rows.Count; i++)
        {
            if (!RowHasChildren(rows, i)) continue;
            var mergeCol = Math.Min(NameColLast, NameColFirst + rows[i].Level);
            var firstChild = i + 1;
            var lastDesc = GetLastDescendantIndex(rows, i);

            for (var rIdx = firstChild; rIdx <= lastDesc; rIdx++)
            {
                verticalMergeCellCoords.Add((FirstDataRow + rIdx, mergeCol));
            }

            if (lastDesc > firstChild)
            {
                merges.Add($"{ColLetter(mergeCol)}{FirstDataRow + firstChild}:{ColLetter(mergeCol)}{FirstDataRow + lastDesc}");
            }
        }

        // 2. Строки данных
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            var excelRow = FirstDataRow + i;
            var nameCol = Math.Min(NameColLast, NameColFirst + row.Level);
            var hasChildren = RowHasChildren(rows, i);
            var emphasize = row.Level == 0 || row.IsAssembly || hasChildren;

            var topMed = i == 0
                || emphasize
                || rows[i - 1].IsAssembly
                || RowHasChildren(rows, i - 1)
                || row.Level < rows[i - 1].Level;
            var botMed = i == rows.Count - 1
                || emphasize
                || rows[i + 1].IsAssembly
                || RowHasChildren(rows, i + 1)
                || rows[i + 1].Level < row.Level;

            var displayName = row.DisplayName;
            if (row.Level > NameColLast - NameColFirst)
            {
                displayName = new string(' ', (row.Level - (NameColLast - NameColFirst)) * 4) + displayName;
            }

            if (nameCol < NameColLast)
            {
                merges.Add($"{ColLetter(nameCol)}{excelRow}:{ColLetter(NameColLast)}{excelRow}");
            }

            var cells = new List<XElement>(LastCol);
            for (var c = 1; c <= LastCol; c++)
            {
                var cellRef = ColLetter(c) + excelRow;
                if (verticalMergeCellCoords.Contains((excelRow, c)))
                {
                    cells.Add(MakeEmptyCell(cellRef, 2));
                    continue;
                }

                var leftMed = c == 1 || c == nameCol || c == NameColLast + 1;
                var rightMed = c == NameColLast || c == LastCol;
                var borderId = ResolveBorderId(topMed, botMed, leftMed, rightMed);

                if (c >= nameCol && c <= NameColLast)
                {
                    var style = GetDataStyleIndex(emphasize ? 2 : 0, centered: false, borderId);
                    cells.Add(c == nameCol
                        ? MakeTextCell(cellRef, displayName, style)
                        : MakeEmptyCell(cellRef, style));
                }
                else if (c < nameCol)
                {
                    var style = GetDataStyleIndex(1, centered: true, borderId);
                    cells.Add(MakeEmptyCell(cellRef, style));
                }
                else
                {
                    var style = GetDataStyleIndex(1, centered: true, borderId);
                    cells.Add(BuildColumnCell(cellRef, c, row, style));
                }
            }

            var rowHeight = EstimateRowHeight(displayName, nameCol, row, emphasize);
            sheetData.Add(BuildRow(excelRow, rowHeight, rowHeight > 15.5, cells));
        }

        // Колонны
        var colsEl = new XElement(MainNs + "cols");
        for (var c = 1; c <= LastCol; c++)
        {
            colsEl.Add(new XElement(MainNs + "col",
                new XAttribute("min", c.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("max", c.ToString(CultureInfo.InvariantCulture)),
                new XAttribute("width", ColumnWidths[c - 1].ToString(CultureInfo.InvariantCulture)),
                new XAttribute("customWidth", "1")));
        }

        var mergesEl = new XElement(MainNs + "mergeCells", new XAttribute("count", merges.Count.ToString(CultureInfo.InvariantCulture)));
        foreach (var m in merges)
        {
            mergesEl.Add(new XElement(MainNs + "mergeCell", new XAttribute("ref", m)));
        }

        return new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(MainNs + "worksheet",
                new XElement(MainNs + "sheetViews",
                    new XElement(MainNs + "sheetView",
                        new XAttribute("tabSelected", "1"),
                        new XAttribute("workbookViewId", "0"),
                        new XElement(MainNs + "pane",
                            new XAttribute("ySplit", "1"),
                            new XAttribute("topLeftCell", "A2"),
                            new XAttribute("activePane", "bottomLeft"),
                            new XAttribute("state", "frozen")))),
                colsEl,
                sheetData,
                mergesEl,
                new XElement(MainNs + "pageSetup",
                    new XAttribute("paperSize", "9"),
                    new XAttribute("orientation", "landscape"))));
    }

    private static XElement BuildColumnCell(string cellRef, int col, RoutingMatrixRow row, int style) =>
        col switch
        {
            6 => MakeNumberCell(cellRef, row.Quantity, style),
            7 => MakeTextCellOrEmpty(cellRef, row.Material, style),
            8 => MakeMarkCell(cellRef, row.Cutting, style),
            9 => MakeMarkCell(cellRef, row.Bending, style),
            10 => MakeMarkCell(cellRef, row.Locksmith, style),
            11 => MakeMarkCell(cellRef, row.Turning, style),
            12 => MakeMarkCell(cellRef, row.Milling, style),
            13 => MakeMarkCell(cellRef, row.Welding, style),
            14 => MakeMarkCell(cellRef, row.Print3D, style),
            15 => MakeMarkCell(cellRef, row.AssemblyOp || row.IsAssembly, style),
            16 => MakeMarkCell(cellRef, row.Coating || !string.IsNullOrWhiteSpace(row.CoatingType), style),
            17 => MakeTextCellOrEmpty(cellRef, row.CoatingType, style),
            18 => MakeMarkCell(cellRef, row.Engraving, style),
            19 => MakeTextCellOrEmpty(cellRef, row.Note, style),
            _ => MakeEmptyCell(cellRef, style)
        };

    private static XElement MakeMarkCell(string cellRef, bool flag, int style) =>
        flag ? MakeTextCell(cellRef, "X", style) : MakeEmptyCell(cellRef, style);

    private static XElement MakeTextCellOrEmpty(string cellRef, string? text, int style) =>
        string.IsNullOrWhiteSpace(text) ? MakeEmptyCell(cellRef, style) : MakeTextCell(cellRef, text.Trim(), style);

    private static bool RowHasChildren(IReadOnlyList<RoutingMatrixRow> rows, int index) =>
        index + 1 < rows.Count && rows[index + 1].Level > rows[index].Level;

    private static int GetLastDescendantIndex(IReadOnlyList<RoutingMatrixRow> rows, int index)
    {
        var baseLevel = rows[index].Level;
        var last = index;
        for (var i = index + 1; i < rows.Count; i++)
        {
            if (rows[i].Level <= baseLevel) break;
            last = i;
        }

        return last;
    }

    private static double EstimateRowHeight(string displayName, int nameCol, RoutingMatrixRow row, bool emphasize)
    {
        var nameWidth = 0.0;
        for (var c = nameCol; c <= NameColLast; c++)
        {
            nameWidth += ColumnWidths[c - 1];
        }

        var maxLines = Math.Max(
            EstimateWrappedLines(displayName, (int)Math.Max(10, nameWidth * 1.05)),
            EstimateWrappedLines(row.Material, 22));
        maxLines = Math.Max(maxLines, EstimateWrappedLines(row.CoatingType, 16));
        maxLines = Math.Max(maxLines, EstimateWrappedLines(row.Note, 18));

        if (maxLines <= 1) return 15.0;
        return maxLines * (emphasize ? 16.5 : 15.5);
    }

    private static int EstimateWrappedLines(string? text, int maxCharsPerLine)
    {
        if (string.IsNullOrWhiteSpace(text)) return 1;
        var lines = 0;
        foreach (var paragraph in text.Split('\n'))
        {
            var len = paragraph.TrimEnd('\r').Length;
            lines += Math.Max(1, (int)Math.Ceiling(len / (double)maxCharsPerLine));
        }

        return Math.Max(1, lines);
    }

    private static string ColLetter(int colIndex)
    {
        var sb = new StringBuilder();
        var n = colIndex;
        while (n > 0)
        {
            n--;
            sb.Insert(0, (char)('A' + (n % 26)));
            n /= 26;
        }

        return sb.ToString();
    }

    private static XElement BuildRow(int rowIndex, double height, bool customHeight, IEnumerable<XElement> cells)
    {
        var row = new XElement(MainNs + "row",
            new XAttribute("r", rowIndex.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("ht", height.ToString(CultureInfo.InvariantCulture)));
        if (customHeight)
        {
            row.Add(new XAttribute("customHeight", "1"));
        }

        row.Add(cells);
        return row;
    }

    private static XElement MakeTextCell(string cellRef, string text, int styleIndex) =>
        new(MainNs + "c",
            new XAttribute("r", cellRef),
            new XAttribute("s", styleIndex.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("t", "inlineStr"),
            new XElement(MainNs + "is", new XElement(MainNs + "t", text)));

    private static XElement MakeNumberCell(string cellRef, int number, int styleIndex) =>
        new(MainNs + "c",
            new XAttribute("r", cellRef),
            new XAttribute("s", styleIndex.ToString(CultureInfo.InvariantCulture)),
            new XElement(MainNs + "v", number.ToString(CultureInfo.InvariantCulture)));

    private static XElement MakeEmptyCell(string cellRef, int styleIndex) =>
        new(MainNs + "c",
            new XAttribute("r", cellRef),
            new XAttribute("s", styleIndex.ToString(CultureInfo.InvariantCulture)));
}
