using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace SWSpec.Core.Services;

/// <summary>
/// Общие примитивы генерации OpenXML (.xlsx) таблиц без запуска Excel COM.
/// </summary>
internal static class OpenXmlSpreadsheetHelper
{
    public static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace PkgRelNs = "http://schemas.openxmlformats.org/package/2006/relationships";
    private static readonly XNamespace CtNs = "http://schemas.openxmlformats.org/package/2006/content-types";

    /// <summary>Сериализует XML-часть таблицы в указанную запись ZIP-архива <c>.xlsx</c>.</summary>
    public static void WriteXmlEntry(ZipArchive archive, string entryName, XDocument doc)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Optimal);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        doc.Save(writer);
    }

    /// <summary>Формирует манифест типов содержимого OpenXML (<c>[Content_Types].xml</c>).</summary>
    public static XDocument BuildContentTypesXml() =>
        new(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(CtNs + "Types",
                new XElement(CtNs + "Default", new XAttribute("Extension", "rels"), new XAttribute("ContentType", "application/vnd.openxmlformats-package.relationships+xml")),
                new XElement(CtNs + "Default", new XAttribute("Extension", "xml"), new XAttribute("ContentType", "application/xml")),
                new XElement(CtNs + "Override", new XAttribute("PartName", "/xl/workbook.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml")),
                new XElement(CtNs + "Override", new XAttribute("PartName", "/xl/worksheets/sheet1.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml")),
                new XElement(CtNs + "Override", new XAttribute("PartName", "/xl/styles.xml"), new XAttribute("ContentType", "application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"))));

    /// <summary>Формирует корневые связи пакета (<c>_rels/.rels</c>).</summary>
    public static XDocument BuildRootRelsXml() =>
        new(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(PkgRelNs + "Relationships",
                new XElement(PkgRelNs + "Relationship",
                    new XAttribute("Id", "rId1"),
                    new XAttribute("Type", "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"),
                    new XAttribute("Target", "xl/workbook.xml"))));

    /// <summary>Формирует описание книги (<c>xl/workbook.xml</c>) с одним листом.</summary>
    public static XDocument BuildWorkbookXml(string sheetName) =>
        new(
            new XDeclaration("1.0", "UTF-8", "yes"),
            new XElement(MainNs + "workbook",
                new XAttribute(XNamespace.Xmlns + "r", RelNs.NamespaceName),
                new XElement(MainNs + "sheets",
                    new XElement(MainNs + "sheet",
                        new XAttribute("name", string.IsNullOrWhiteSpace(sheetName) ? "Лист1" : sheetName),
                        new XAttribute("sheetId", "1"),
                        new XAttribute(RelNs + "id", "rId1")))));

    /// <summary>Формирует связи книги (<c>xl/_rels/workbook.xml.rels</c>) на лист и стили.</summary>
    public static XDocument BuildWorkbookRelsXml() =>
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

    /// <summary>Создаёт элемент шрифта Calibri заданного кегля для таблицы стилей <c>styles.xml</c>.</summary>
    public static XElement MakeFont(int size, bool bold)
    {
        var el = new XElement(MainNs + "font");
        if (bold) el.Add(new XElement(MainNs + "b"));
        el.Add(new XElement(MainNs + "sz", new XAttribute("val", size.ToString(CultureInfo.InvariantCulture))));
        el.Add(new XElement(MainNs + "name", new XAttribute("val", "Calibri")));
        return el;
    }

    /// <summary>Создаёт элемент рамки ячейки (<c>thin</c> / <c>medium</c> / <c>null</c> по четырём сторонам).</summary>
    public static XElement MakeBorder(string? left, string? right, string? top, string? bottom)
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

    /// <summary>Создаёт формат ячейки <c>xf</c>, связывающий числовой формат, шрифт, заливку, рамки и выравнивание.</summary>
    public static XElement MakeXf(int numFmtId, int fontId, int fillId, int borderId, string? hAlign, string? vAlign, bool wrapText)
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

    /// <summary>Формирует XML-элемент строки листа <c>&lt;row&gt;</c> с высотой и набором ячеек.</summary>
    public static XElement BuildRow(int rowIndex, double height, bool customHeight, IEnumerable<XElement> cells)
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

    /// <summary>Создаёт строковую ячейку (<c>t="inlineStr"</c>), не требующую таблицы общих строк <c>sharedStrings</c>.</summary>
    public static XElement MakeTextCell(string cellRef, string text, int styleIndex) =>
        new(MainNs + "c",
            new XAttribute("r", cellRef),
            new XAttribute("s", styleIndex.ToString(CultureInfo.InvariantCulture)),
            new XAttribute("t", "inlineStr"),
            new XElement(MainNs + "is", new XElement(MainNs + "t", text)));

    /// <summary>Создаёт числовую ячейку с целым значением.</summary>
    public static XElement MakeNumberCell(string cellRef, int number, int styleIndex) =>
        new(MainNs + "c",
            new XAttribute("r", cellRef),
            new XAttribute("s", styleIndex.ToString(CultureInfo.InvariantCulture)),
            new XElement(MainNs + "v", number.ToString(CultureInfo.InvariantCulture)));

    /// <summary>Создаёт пустую стилизованную ячейку (для корректной отрисовки границ объединённых диапазонов).</summary>
    public static XElement MakeEmptyCell(string cellRef, int styleIndex) =>
        new(MainNs + "c",
            new XAttribute("r", cellRef),
            new XAttribute("s", styleIndex.ToString(CultureInfo.InvariantCulture)));

    /// <summary>Оценивает количество визуальных строк текста с учётом ручных переносов и автопереноса по ширине.</summary>
    public static int EstimateWrappedLines(string? text, int maxCharsPerLine)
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
}
