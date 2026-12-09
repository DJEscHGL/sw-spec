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
/// фиксированной шапкой, визуальным выделением блоков рамками и блоком подписей снизу.
/// </summary>
public static class BuyTableExcelWriter
{
    private const int StartRow = 6;

    private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PkgRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace CtNs = "http://schemas.openxmlformats.org/package/2006/content-types";

    /// <summary>
    /// Формирует путь выходного файла рядом со сборкой: <c>&lt;ИмяСборки&gt; - В-Покупные.xlsx</c> (или иной суффикс).
    /// </summary>
    public static string BuildOutputPath(string assemblyPath, string fileSuffix = "В-Покупные")
    {
        if (string.IsNullOrWhiteSpace(assemblyPath))
        {
            throw new ArgumentException("Путь к сборке не может быть пустым.", nameof(assemblyPath));
        }

        var dir = Path.GetDirectoryName(assemblyPath) ?? string.Empty;
        var baseName = Path.GetFileNameWithoutExtension(assemblyPath);
        return Path.Combine(dir, $"{baseName} - {fileSuffix}.xlsx");
    }

    /// <summary>
    /// Генерирует оформленный файл <c>.xlsx</c> с фиксированной шапкой, таблицей позиций и блоком подписей снизу.
    /// </summary>
    public static void WriteDocument(
        string outputPath,
        BuyTableMetadata metadata,
        IReadOnlyList<BuyTableItem> items,
        string documentTitle = "Ведомость покупных изделий",
        string sheetName = "Ведомость покупных")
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
                WriteXmlEntry(archive, "xl/workbook.xml", BuildWorkbookXml(sheetName));
                WriteXmlEntry(archive, "xl/_rels/workbook.xml.rels", BuildWorkbookRelsXml());
                WriteXmlEntry(archive, "xl/styles.xml", BuildStylesXml());
                WriteXmlEntry(archive, "xl/worksheets/sheet1.xml", BuildWorksheetXml(metadata, items, documentTitle));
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

    private static XDocument BuildWorkbookXml(string sheetName) =>
        new(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(MainNs + "workbook",
                new XAttribute(XNamespace.Xmlns + "r", RelNs.NamespaceName),
                new XElement(MainNs + "sheets",
                    new XElement(MainNs + "sheet",
                        new XAttribute("name", string.IsNullOrWhiteSpace(sheetName) ? "Ведомость" : sheetName),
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

    // Индексы рамок (borderId):
    // 0: нет рамки
    // 1: thin/thin/thin/thin (базовая сетка)
    // 2: medium/thin/medium/thin (левая и верхняя внешние — A1)
    // 3: thin/thin/medium/thin (верхняя внешняя — B1..G1)
    // 4: thin/medium/medium/thin (правая и верхняя внешние — H1)
    // 5: medium/thin/thin/thin (левая внешняя — A2, A3, B12..B14)
    // 6: thin/medium/thin/thin (правая внешняя — H2, H3, F12..F14)
    // 7: medium/thin/thin/medium (левая и нижняя внешние — A4, A_last, B15)
    // 8: thin/thin/thin/medium (нижняя внешняя — B4..G4, B..G_last, C15..E15)
    // 9: thin/medium/thin/medium (правая и нижняя внешние — H4, H_last, F15)
    // 10: medium/medium/medium/medium (полная жирная рамка — A5)
    // 11: thin/thin/medium/medium (верх+низ жирные — B5..D5, E5, F5..G5)
    // 12: thin/medium/medium/medium (право+верх+низ жирные — H5, F11)
    // 13: medium/medium/thin/thin (лево+право жирные — A6..A_{last-1})
    // 14: medium/medium/thin/medium (лево+право+низ жирные — A_last)
    // 15: medium/thin/medium/medium (лево+верх+низ жирные — B11)

    // Индексы стилей (cellXf):
    // 0: default
    // 1..3: title (A1=b2, B1..G1=b3, H1=b4)
    // 4..5: header label bold left (A2/A3=b5, A4=b7, B2/B3=b1, B4=b8)
    // 6..8: header value left (C..G 2/3=b1, H 2/3=b6, C..G 4=b8, H4=b9)
    // 9: header date centered (C4:D4 = b8, fmt 164)
    // 10..12: table header bold centered wrap (A5=b10, B5..G5=b11, H5=b12)
    // 13..14: data pos № п/п bold centered (normal=b13, last=b14)
    // 15..16: data name text left wrap (normal=b1, last=b8)
    // 17..18: data qty centered (normal=b1, last=b8)
    // 19..20: data note right-edge (normal=b6, last=b9)
    // 21..23: footer header bold centered (B11=b15, C11..E11=b11, F11=b12)
    // 24..25: footer role bold left (B12..B14=b5, B15=b7)
    // 26..27: footer value left (C..E 12..14=b1, C..E 15=b8)
    // 28: footer date centered merged (F12..F15 = b6/b9 -> F12=b6, F15=b9)

    private static XDocument BuildStylesXml() =>
        new(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(MainNs + "styleSheet",
                new XElement(MainNs + "numFmts", new XAttribute("count", "1"),
                    new XElement(MainNs + "numFmt", new XAttribute("numFmtId", "164"), new XAttribute("formatCode", "dd.mm.yy"))),
                new XElement(MainNs + "fonts", new XAttribute("count", "3"),
                    MakeFont(11, false),
                    MakeFont(12, true),
                    MakeFont(11, true)),
                new XElement(MainNs + "fills", new XAttribute("count", "2"),
                    new XElement(MainNs + "fill", new XElement(MainNs + "patternFill", new XAttribute("patternType", "none"))),
                    new XElement(MainNs + "fill", new XElement(MainNs + "patternFill", new XAttribute("patternType", "gray125")))),
                new XElement(MainNs + "borders", new XAttribute("count", "16"),
                    MakeBorder(null, null, null, null),                      // 0
                    MakeBorder("thin", "thin", "thin", "thin"),              // 1
                    MakeBorder("medium", "thin", "medium", "thin"),          // 2
                    MakeBorder("thin", "thin", "medium", "thin"),            // 3
                    MakeBorder("thin", "medium", "medium", "thin"),          // 4
                    MakeBorder("medium", "thin", "thin", "thin"),            // 5
                    MakeBorder("thin", "medium", "thin", "thin"),            // 6
                    MakeBorder("medium", "thin", "thin", "medium"),          // 7
                    MakeBorder("thin", "thin", "thin", "medium"),            // 8
                    MakeBorder("thin", "medium", "thin", "medium"),          // 9
                    MakeBorder("medium", "medium", "medium", "medium"),      // 10
                    MakeBorder("thin", "thin", "medium", "medium"),          // 11
                    MakeBorder("thin", "medium", "medium", "medium"),        // 12
                    MakeBorder("medium", "medium", "thin", "thin"),          // 13
                    MakeBorder("medium", "medium", "thin", "medium"),        // 14
                    MakeBorder("medium", "thin", "medium", "medium")),       // 15
                new XElement(MainNs + "cellStyleXfs", new XAttribute("count", "1"),
                    new XElement(MainNs + "xf", new XAttribute("numFmtId", "0"), new XAttribute("fontId", "0"), new XAttribute("fillId", "0"), new XAttribute("borderId", "0"))),
                new XElement(MainNs + "cellXfs", new XAttribute("count", "31"),
                    MakeXf(0, 0, 0, 0, null, null, false),                   // 0: default
                    MakeXf(0, 1, 0, 2, "center", "center", false),           // 1: A1 title
                    MakeXf(0, 1, 0, 3, "center", "center", false),           // 2: B1..G1 title
                    MakeXf(0, 1, 0, 4, "center", "center", false),           // 3: H1 title
                    MakeXf(0, 2, 0, 5, "left", "center", false),             // 4: A2/A3 label
                    MakeXf(0, 2, 0, 1, "left", "center", false),             // 5: B2/B3 label
                    MakeXf(0, 2, 0, 7, "left", "center", false),             // 6: A4 label
                    MakeXf(0, 2, 0, 8, "left", "center", false),             // 7: B4 label
                    MakeXf(0, 0, 0, 1, "left", "center", false),             // 8: C..G 2/3 value
                    MakeXf(0, 0, 0, 6, "left", "center", false),             // 9: H 2/3 value
                    MakeXf(164, 0, 0, 8, "center", "center", false),         // 10: C4:D4 date
                    MakeXf(0, 0, 0, 8, "left", "center", false),             // 11: E..G 4
                    MakeXf(0, 0, 0, 9, "left", "center", false),             // 12: H4
                    MakeXf(0, 2, 0, 10, "center", "center", true),           // 13: A5 header
                    MakeXf(0, 2, 0, 11, "center", "center", true),           // 14: B5..G5 header
                    MakeXf(0, 2, 0, 12, "center", "center", true),           // 15: H5 header
                    MakeXf(0, 2, 0, 13, "center", "center", false),          // 16: data № п/п
                    MakeXf(0, 2, 0, 14, "center", "center", false),          // 17: data № п/п last
                    MakeXf(0, 0, 0, 1, "left", "center", true),              // 18: data text
                    MakeXf(0, 0, 0, 8, "left", "center", true),              // 19: data text last
                    MakeXf(0, 0, 0, 1, "center", "center", false),           // 20: data qty
                    MakeXf(0, 0, 0, 8, "center", "center", false),           // 21: data qty last
                    MakeXf(0, 0, 0, 6, "left", "center", false),             // 22: data note right
                    MakeXf(0, 0, 0, 9, "left", "center", false),             // 23: data note right last
                    MakeXf(0, 2, 0, 15, "center", "center", false),          // 24: B11 footer hdr
                    MakeXf(0, 2, 0, 11, "center", "center", false),          // 25: C11..E11 footer hdr
                    MakeXf(0, 2, 0, 12, "center", "center", false),          // 26: F11 footer hdr
                    MakeXf(0, 2, 0, 5, "left", "center", false),             // 27: B12..B14 role
                    MakeXf(0, 2, 0, 7, "left", "center", false),             // 28: B15 role last
                    MakeXf(164, 0, 0, 6, "center", "center", false),         // 29: F12..F14 date
                    MakeXf(164, 0, 0, 9, "center", "center", false))));      // 30: F15 date last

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

    private static XDocument BuildWorksheetXml(BuyTableMetadata metadata, IReadOnlyList<BuyTableItem> items, string documentTitle)
    {
        var sheetData = new XElement(MainNs + "sheetData");
        var merges = new List<string>();

        var dateValue = DateTime.Today;
        if (!string.IsNullOrWhiteSpace(metadata.DateText) &&
            DateTime.TryParseExact(metadata.DateText.Trim(), new[] { "dd.MM.yyyy", "dd.MM.yy", "d.M.yyyy", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedDate))
        {
            dateValue = parsedDate;
        }

        var excelDateSerial = (dateValue - new DateTime(1899, 12, 30)).Days;

        // --- Фиксированная шапка (строки 1..5) ---
        sheetData.Add(BuildRow(1, 18, true,
            MakeTextCell("A1", string.IsNullOrWhiteSpace(documentTitle) ? "Ведомость покупных изделий" : documentTitle, 1),
            MakeEmptyCell("B1", 2), MakeEmptyCell("C1", 2), MakeEmptyCell("D1", 2),
            MakeEmptyCell("E1", 2), MakeEmptyCell("F1", 2), MakeEmptyCell("G1", 2), MakeEmptyCell("H1", 3)));
        merges.Add("A1:H1");

        sheetData.Add(BuildRow(2, 16, true,
            MakeTextCell("A2", "Наименование проекта:", 4), MakeEmptyCell("B2", 5),
            MakeTextCell("C2", metadata.ProjectName ?? string.Empty, 8),
            MakeEmptyCell("D2", 8), MakeEmptyCell("E2", 8), MakeEmptyCell("F2", 8), MakeEmptyCell("G2", 8), MakeEmptyCell("H2", 9)));
        merges.Add("A2:B2");
        merges.Add("C2:H2");

        sheetData.Add(BuildRow(3, 16, true,
            MakeTextCell("A3", "Примечания:", 4), MakeEmptyCell("B3", 5),
            MakeTextCell("C3", metadata.Note ?? string.Empty, 8),
            MakeEmptyCell("D3", 8), MakeEmptyCell("E3", 8), MakeEmptyCell("F3", 8), MakeEmptyCell("G3", 8), MakeEmptyCell("H3", 9)));
        merges.Add("A3:B3");
        merges.Add("C3:H3");

        sheetData.Add(BuildRow(4, 16, true,
            MakeTextCell("A4", "Дата составления:", 6), MakeEmptyCell("B4", 7),
            MakeNumberCell("C4", excelDateSerial, 10), MakeEmptyCell("D4", 11),
            MakeEmptyCell("E4", 11), MakeEmptyCell("F4", 11), MakeEmptyCell("G4", 11), MakeEmptyCell("H4", 12)));
        merges.Add("A4:B4");
        merges.Add("C4:D4");
        merges.Add("E4:H4");

        sheetData.Add(BuildRow(5, 28, true,
            MakeTextCell("A5", "№ п/п", 13),
            MakeTextCell("B5", "Наименование", 14), MakeEmptyCell("C5", 14), MakeEmptyCell("D5", 14),
            MakeTextCell("E5", "Кол-во", 14),
            MakeTextCell("F5", "Примечание", 14), MakeEmptyCell("G5", 14), MakeEmptyCell("H5", 15)));
        merges.Add("B5:D5");
        merges.Add("F5:H5");

        // --- Строки данных (стандартная высота 15, авторасширение при переносе длинного названия) ---
        var dataRowCount = items.Count;
        for (var i = 0; i < dataRowCount; i++)
        {
            var r = StartRow + i;
            var isLast = i == dataRowCount - 1;
            var item = items[i];

            var posStyle = isLast ? 17 : 16;
            var textStyle = isLast ? 19 : 18;
            var qtyStyle = isLast ? 21 : 20;
            var noteRightStyle = isLast ? 23 : 22;

            // Примерная ширина объединённой колонки B:D ~ 56 символов; при превышении увеличиваем высоту кратно строкам
            var wrappedLines = EstimateWrappedLines(item.DisplayName, 54);
            var rowHeight = wrappedLines > 1 ? wrappedLines * 15.0 : 15.0;
            var fixHeight = wrappedLines > 1;

            sheetData.Add(BuildRow(r, rowHeight, fixHeight,
                MakeNumberCell($"A{r}", i + 1, posStyle),
                MakeTextCell($"B{r}", item.DisplayName, textStyle),
                MakeEmptyCell($"C{r}", textStyle),
                MakeEmptyCell($"D{r}", textStyle),
                MakeNumberCell($"E{r}", item.Quantity, qtyStyle),
                MakeEmptyCell($"F{r}", textStyle),
                MakeEmptyCell($"G{r}", textStyle),
                MakeEmptyCell($"H{r}", noteRightStyle)));

            merges.Add($"B{r}:D{r}");
            merges.Add($"F{r}:H{r}");
        }

        // --- Фиксированный блок подписей снизу ---
        var f = StartRow + dataRowCount;
        sheetData.Add(BuildRow(f, 16, true,
            MakeTextCell($"B{f}", "Должность:", 24),
            MakeTextCell($"C{f}", "Ф.И.О.", 25),
            MakeEmptyCell($"D{f}", 25),
            MakeTextCell($"E{f}", "Подпись", 25),
            MakeTextCell($"F{f}", "Дата", 26)));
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
            var isLastFooter = idx == roles.Length - 1;
            var roleStyle = isLastFooter ? 28 : 27;
            var valStyle = isLastFooter ? 19 : 8;
            var dateStyle = isLastFooter ? 30 : 29;

            var dateCell = idx == 0
                ? MakeNumberCell($"F{rr}", excelDateSerial, dateStyle)
                : MakeEmptyCell($"F{rr}", dateStyle);

            sheetData.Add(BuildRow(rr, 22, true,
                MakeTextCell($"B{rr}", roles[idx].Label, roleStyle),
                MakeTextCell($"C{rr}", roles[idx].Fio, valStyle),
                MakeEmptyCell($"D{rr}", valStyle),
                MakeEmptyCell($"E{rr}", valStyle),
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

    private static XElement BuildRow(int rowIndex, double height, bool customHeight, params XElement[] cells)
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
