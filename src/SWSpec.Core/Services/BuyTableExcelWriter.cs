using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace SWSpec.Core.Services;

/// <summary>
/// Позиция ведомости покупных изделий (BuyTable).
/// </summary>
public sealed record BuyTableItem(string DisplayName, int Quantity);

/// <summary>
/// Метаданные шапки и блока подписей ведомости покупных изделий.
/// </summary>
public sealed record BuyTableMetadata(
    string ProjectName = "",
    string Note = "Заявка №",
    string DateText = "",
    string DevelopedBy = "",
    string CheckedBy = "",
    string ProjectManager = "",
    string Manager = "");

/// <summary>
/// Автономный генератор Excel-файла «Ведомость покупных изделий» (.xlsx) с собственными правилами оформления,
/// фиксированной шапкой и блоком подписей снизу (без зависимости от внешнего файла шаблона).
/// </summary>
public static class BuyTableExcelWriter
{
    private const int StartRow = 6;
    private const int MinDataRows = 5;

    private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PkgRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace CtNs = "http://schemas.openxmlformats.org/package/2006/content-types";

    /// <summary>
    /// Формирует путь выходного файла рядом со сборкой: <c>&lt;ИмяСборки&gt; - В-Покупные.xlsx</c>.
    /// </summary>
    public static string BuildOutputPath(string assemblyPath)
    {
        if (string.IsNullOrWhiteSpace(assemblyPath))
        {
            throw new ArgumentException("Путь к сборке не может быть пустым.", nameof(assemblyPath));
        }

        var dir = Path.GetDirectoryName(assemblyPath) ?? string.Empty;
        var baseName = Path.GetFileNameWithoutExtension(assemblyPath);
        return Path.Combine(dir, $"{baseName} - В-Покупные.xlsx");
    }

    /// <summary>
    /// Генерирует оформленный файл <c>.xlsx</c> с фиксированной шапкой, таблицей позиций и блоком подписей снизу.
    /// </summary>
    public static void WriteDocument(
        string outputPath,
        BuyTableMetadata metadata,
        IReadOnlyList<BuyTableItem> items)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(items);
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
                WriteXmlEntry(archive, "xl/worksheets/sheet1.xml", BuildWorksheetXml(metadata, items));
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
                        new XAttribute("name", "Ведомость покупных"),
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

    private static XDocument BuildStylesXml() =>
        new(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(MainNs + "styleSheet",
                new XElement(MainNs + "numFmts", new XAttribute("count", "1"),
                    new XElement(MainNs + "numFmt", new XAttribute("numFmtId", "164"), new XAttribute("formatCode", "dd.mm.yyyy"))),
                new XElement(MainNs + "fonts", new XAttribute("count", "4"),
                    MakeFont(11, false),
                    MakeFont(14, true),
                    MakeFont(11, true),
                    MakeFont(10, true)),
                new XElement(MainNs + "fills", new XAttribute("count", "3"),
                    new XElement(MainNs + "fill", new XElement(MainNs + "patternFill", new XAttribute("patternType", "none"))),
                    new XElement(MainNs + "fill", new XElement(MainNs + "patternFill", new XAttribute("patternType", "gray125"))),
                    new XElement(MainNs + "fill",
                        new XElement(MainNs + "patternFill", new XAttribute("patternType", "solid"),
                            new XElement(MainNs + "fgColor", new XAttribute("rgb", "FFEDEDED"))))),
                new XElement(MainNs + "borders", new XAttribute("count", "3"),
                    new XElement(MainNs + "border", new XElement(MainNs + "left"), new XElement(MainNs + "right"), new XElement(MainNs + "top"), new XElement(MainNs + "bottom"), new XElement(MainNs + "diagonal")),
                    MakeThinGridBorder(),
                    MakeBottomOnlyBorder()),
                new XElement(MainNs + "cellStyleXfs", new XAttribute("count", "1"),
                    new XElement(MainNs + "xf", new XAttribute("numFmtId", "0"), new XAttribute("fontId", "0"), new XAttribute("fillId", "0"), new XAttribute("borderId", "0"))),
                new XElement(MainNs + "cellXfs", new XAttribute("count", "11"),
                    MakeXf(0, 0, 0, 0, null, null, false),
                    MakeXf(0, 1, 0, 0, "center", "center", false),
                    MakeXf(0, 2, 0, 0, "left", "center", false),
                    MakeXf(0, 0, 0, 2, "left", "center", false),
                    MakeXf(164, 0, 0, 2, "left", "center", false),
                    MakeXf(0, 2, 2, 1, "center", "center", true),
                    MakeXf(0, 0, 0, 1, "center", "center", false),
                    MakeXf(0, 0, 0, 1, "left", "center", true),
                    MakeXf(0, 3, 2, 1, "center", "center", false),
                    MakeXf(0, 0, 0, 1, "left", "center", false),
                    MakeXf(164, 0, 0, 1, "center", "center", false))));

    private static XElement MakeFont(int size, bool bold)
    {
        var el = new XElement(MainNs + "font");
        if (bold) el.Add(new XElement(MainNs + "b"));
        el.Add(new XElement(MainNs + "sz", new XAttribute("val", size.ToString(CultureInfo.InvariantCulture))));
        el.Add(new XElement(MainNs + "name", new XAttribute("val", "Calibri")));
        return el;
    }

    private static XElement MakeThinGridBorder() =>
        new(MainNs + "border",
            new XElement(MainNs + "left", new XAttribute("style", "thin"), new XElement(MainNs + "color", new XAttribute("auto", "1"))),
            new XElement(MainNs + "right", new XAttribute("style", "thin"), new XElement(MainNs + "color", new XAttribute("auto", "1"))),
            new XElement(MainNs + "top", new XAttribute("style", "thin"), new XElement(MainNs + "color", new XAttribute("auto", "1"))),
            new XElement(MainNs + "bottom", new XAttribute("style", "thin"), new XElement(MainNs + "color", new XAttribute("auto", "1"))),
            new XElement(MainNs + "diagonal"));

    private static XElement MakeBottomOnlyBorder() =>
        new(MainNs + "border",
            new XElement(MainNs + "left"),
            new XElement(MainNs + "right"),
            new XElement(MainNs + "top"),
            new XElement(MainNs + "bottom", new XAttribute("style", "thin"), new XAttribute("color", "auto")),
            new XElement(MainNs + "diagonal"));

    private static XElement MakeXf(int numFmtId, int fontId, int fillId, int borderId, string? hAlign, string? vAlign, bool wrapText)
    {
        var xf = new XElement(MainNs + "xf",
            new XAttribute("numFmtId", numFmtId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("fontId", fontId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("fillId", fillId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("borderId", borderId.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("xfId", "0"));

        if (numFmtId > 0) xf.Add(new XAttribute("applyNumberFormat", "1"));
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

    private static XDocument BuildWorksheetXml(BuyTableMetadata metadata, IReadOnlyList<BuyTableItem> items)
    {
        var sheetData = new XElement(MainNs + "sheetData");
        var merges = new List<string>();

        var dateValue = DateTime.Today;
        if (!string.IsNullOrWhiteSpace(metadata.DateText) &&
            DateTime.TryParseExact(metadata.DateText.Trim(), new[] { "dd.MM.yyyy", "d.M.yyyy", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
        {
            dateValue = parsedDate;
        }

        var excelDateSerial = (dateValue - new DateTime(1899, 12, 30)).Days;

        // --- Фиксированная шапка (строки 1..5) ---
        sheetData.Add(BuildRow(1, 24, MakeTextCell("A1", "Ведомость покупных изделий", 1)));
        merges.Add("A1:H1");

        sheetData.Add(BuildRow(2, 20,
            MakeTextCell("A2", "Наименование проекта:", 2),
            MakeTextCell("C2", metadata.ProjectName ?? string.Empty, 3),
            MakeEmptyCell("D2", 3), MakeEmptyCell("E2", 3), MakeEmptyCell("F2", 3), MakeEmptyCell("G2", 3), MakeEmptyCell("H2", 3)));
        merges.Add("A2:B2");
        merges.Add("C2:H2");

        sheetData.Add(BuildRow(3, 20,
            MakeTextCell("A3", "Примечания:", 2),
            MakeTextCell("C3", metadata.Note ?? string.Empty, 3),
            MakeEmptyCell("D3", 3), MakeEmptyCell("E3", 3), MakeEmptyCell("F3", 3), MakeEmptyCell("G3", 3), MakeEmptyCell("H3", 3)));
        merges.Add("A3:B3");
        merges.Add("C3:H3");

        sheetData.Add(BuildRow(4, 20,
            MakeTextCell("A4", "Дата составления:", 2),
            MakeNumberCell("C4", excelDateSerial, 4),
            MakeEmptyCell("D4", 4)));
        merges.Add("A4:B4");
        merges.Add("C4:D4");

        sheetData.Add(BuildRow(5, 28,
            MakeTextCell("A5", "№ п/п", 5),
            MakeTextCell("B5", "Наименование", 5),
            MakeEmptyCell("C5", 5),
            MakeEmptyCell("D5", 5),
            MakeTextCell("E5", "Кол-во", 5),
            MakeTextCell("F5", "Примечание", 5),
            MakeEmptyCell("G5", 5),
            MakeEmptyCell("H5", 5)));
        merges.Add("B5:D5");
        merges.Add("F5:H5");

        // --- Строки данных (начиная с 6) ---
        var dataRowCount = Math.Max(MinDataRows, items.Count);
        for (var i = 0; i < dataRowCount; i++)
        {
            var r = StartRow + i;
            if (i < items.Count)
            {
                var item = items[i];
                sheetData.Add(BuildRow(r, 20,
                    MakeNumberCell($"A{r}", i + 1, 6),
                    MakeTextCell($"B{r}", item.DisplayName, 7),
                    MakeEmptyCell($"C{r}", 7),
                    MakeEmptyCell($"D{r}", 7),
                    MakeNumberCell($"E{r}", item.Quantity, 6),
                    MakeEmptyCell($"F{r}", 7),
                    MakeEmptyCell($"G{r}", 7),
                    MakeEmptyCell($"H{r}", 7)));
            }
            else
            {
                sheetData.Add(BuildRow(r, 20,
                    MakeEmptyCell($"A{r}", 6),
                    MakeEmptyCell($"B{r}", 7),
                    MakeEmptyCell($"C{r}", 7),
                    MakeEmptyCell($"D{r}", 7),
                    MakeEmptyCell($"E{r}", 6),
                    MakeEmptyCell($"F{r}", 7),
                    MakeEmptyCell($"G{r}", 7),
                    MakeEmptyCell($"H{r}", 7)));
            }

            merges.Add($"B{r}:D{r}");
            merges.Add($"F{r}:H{r}");
        }

        // --- Фиксированный блок подписей снизу ---
        var f = StartRow + dataRowCount;
        sheetData.Add(BuildRow(f, 18,
            MakeTextCell($"B{f}", "Должность:", 8),
            MakeTextCell($"C{f}", "Ф.И.О.", 8),
            MakeEmptyCell($"D{f}", 8),
            MakeTextCell($"E{f}", "Подпись", 8),
            MakeTextCell($"F{f}", "Дата", 8)));
        merges.Add($"C{f}:D{f}");

        var roles = new (string Label, string Fio)[]
        {
            ("Разработал:", metadata.DevelopedBy ?? string.Empty),
            ("Проверил:", metadata.CheckedBy ?? string.Empty),
            ("Руководитель проекта:", metadata.ProjectManager ?? string.Empty),
            ("Руководитель:", metadata.Manager ?? string.Empty)
        };
        for (var idx = 0; idx < roles.Length; idx++)
        {
            var rr = f + 1 + idx;
            var dateCell = idx == 0
                ? MakeNumberCell($"F{rr}", excelDateSerial, 10)
                : MakeEmptyCell($"F{rr}", 10);

            sheetData.Add(BuildRow(rr, 22,
                MakeTextCell($"B{rr}", roles[idx].Label, 9),
                MakeTextCell($"C{rr}", roles[idx].Fio, 9),
                MakeEmptyCell($"D{rr}", 9),
                MakeEmptyCell($"E{rr}", 9),
                dateCell));
            merges.Add($"C{rr}:D{rr}");
        }

        merges.Add($"F{f + 1}:F{f + 4}");

        var mergeElements = new XElement(MainNs + "mergeCells", new XAttribute("count", merges.Count.ToString(CultureInfo.InvariantCulture)));
        foreach (var m in merges)
        {
            mergeElements.Add(new XElement(MainNs + "mergeCell", new XAttribute("ref", m)));
        }

        return new XDocument(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(MainNs + "worksheet",
                new XElement(MainNs + "cols",
                    new XElement(MainNs + "col", new XAttribute("min", "1"), new XAttribute("max", "1"), new XAttribute("width", "8"), new XAttribute("customWidth", "1")),
                    new XElement(MainNs + "col", new XAttribute("min", "2"), new XAttribute("max", "2"), new XAttribute("width", "24"), new XAttribute("customWidth", "1")),
                    new XElement(MainNs + "col", new XAttribute("min", "3"), new XAttribute("max", "4"), new XAttribute("width", "16"), new XAttribute("customWidth", "1")),
                    new XElement(MainNs + "col", new XAttribute("min", "5"), new XAttribute("max", "5"), new XAttribute("width", "11"), new XAttribute("customWidth", "1")),
                    new XElement(MainNs + "col", new XAttribute("min", "6"), new XAttribute("max", "8"), new XAttribute("width", "13"), new XAttribute("customWidth", "1"))),
                sheetData,
                mergeElements,
                new XElement(MainNs + "pageSetup",
                    new XAttribute("paperSize", "9"),
                    new XAttribute("orientation", "portrait"))));
    }

    private static XElement BuildRow(int rowIndex, double height, params XElement[] cells) =>
        new(MainNs + "row",
            new XAttribute("r", rowIndex.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("ht", height.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("customHeight", "1"),
            cells);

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

    private static XElement MakeFormulaCell(string cellRef, string formula, string cachedValue, int styleIndex) =>
        new(MainNs + "c",
            new XAttribute("r", cellRef),
            new XAttribute("s", styleIndex.ToString(CultureInfo.InvariantCulture)),
            new XElement(MainNs + "f", formula),
            new XElement(MainNs + "v", cachedValue));

    private static XElement MakeEmptyCell(string cellRef, int styleIndex) =>
        new(MainNs + "c",
            new XAttribute("r", cellRef),
            new XAttribute("s", styleIndex.ToString(CultureInfo.InvariantCulture)));
}
