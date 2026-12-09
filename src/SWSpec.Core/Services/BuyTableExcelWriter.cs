using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SWSpec.Core.Services;

/// <summary>
/// Позиция ведомости покупных изделий (BuyTable).
/// </summary>
public sealed record BuyTableItem(string DisplayName, int Quantity);

/// <summary>
/// Быстрый генератор Excel-файла «Ведомость покупных изделий» (.xlsx) на основе шаблона <c>buy_table_template.xltx</c>
/// без запуска Excel COM.
/// </summary>
public static class BuyTableExcelWriter
{
    private const int StartRow = 6;
    private const int TemplateDataRows = 5;
    private const int TemplateMiddleRow = 9;
    private const int LastTemplateDataRow = 10;
    private const int FirstFooterRow = 11;

    private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly Regex CellRefRegex = new(@"^([A-Z]+)(\d+)$", RegexOptions.Compiled);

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
    /// Заполняет шаблон <paramref name="templatePath"/> и сохраняет итоговый <c>.xlsx</c> в <paramref name="outputPath"/>.
    /// </summary>
    public static void WriteFromTemplate(
        string templatePath,
        string outputPath,
        string projectTitle,
        IReadOnlyList<BuyTableItem> items)
    {
        if (string.IsNullOrWhiteSpace(templatePath) || !File.Exists(templatePath))
        {
            throw new FileNotFoundException("Шаблон ведомости покупных изделий не найден.", templatePath);
        }

        ArgumentNullException.ThrowIfNull(items);

        var outDir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(outDir))
        {
            Directory.CreateDirectory(outDir);
        }

        var tempOutput = outputPath + ".tmp";
        try
        {
            File.Copy(templatePath, tempOutput, overwrite: true);

            using (var archive = ZipFile.Open(tempOutput, ZipArchiveMode.Update))
            {
                ConvertTemplateContentTypeToSheet(archive);
                UpdateWorksheet(archive, projectTitle, items);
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

    private static void ConvertTemplateContentTypeToSheet(ZipArchive archive)
    {
        var entry = archive.GetEntry("[Content_Types].xml");
        if (entry == null) return;

        string xml;
        using (var reader = new StreamReader(entry.Open()))
        {
            xml = reader.ReadToEnd();
        }

        const string templateType = "application/vnd.openxmlformats-officedocument.spreadsheetml.template.main+xml";
        const string sheetType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml";
        if (!xml.Contains(templateType, StringComparison.Ordinal)) return;

        xml = xml.Replace(templateType, sheetType, StringComparison.Ordinal);
        entry.Delete();
        var updated = archive.CreateEntry("[Content_Types].xml", CompressionLevel.Optimal);
        using var writer = new StreamWriter(updated.Open());
        writer.Write(xml);
    }

    private static void UpdateWorksheet(
        ZipArchive archive,
        string projectTitle,
        IReadOnlyList<BuyTableItem> items)
    {
        var sheetEntry = archive.GetEntry("xl/worksheets/sheet1.xml")
            ?? throw new InvalidOperationException("В шаблоне отсутствует xl/worksheets/sheet1.xml.");

        XDocument doc;
        using (var stream = sheetEntry.Open())
        {
            doc = XDocument.Load(stream);
        }

        var root = doc.Root ?? throw new InvalidOperationException("Некорректный XML листа.");
        var sheetData = root.Element(MainNs + "sheetData")
            ?? throw new InvalidOperationException("В листе отсутствует sheetData.");

        var extraRows = Math.Max(0, items.Count - TemplateDataRows);
        var totalDataRows = Math.Max(TemplateDataRows, items.Count);

        // 1. Сдвигаем строки подвала (>= 11) вниз, если позиций больше 5
        if (extraRows > 0)
        {
            var rows = sheetData.Elements(MainNs + "row").ToList();
            var middleTemplateRow = rows.FirstOrDefault(r => GetRowIndex(r) == TemplateMiddleRow);
            var bottomTemplateRow = rows.FirstOrDefault(r => GetRowIndex(r) == LastTemplateDataRow);

            foreach (var row in rows.Where(r => GetRowIndex(r) >= FirstFooterRow))
            {
                ShiftRowElement(row, extraRows);
            }

            if (bottomTemplateRow != null)
            {
                ShiftRowElement(bottomTemplateRow, extraRows);
            }

            // Вставляем дополнительные строки со стилем средней строки (Row 9)
            if (middleTemplateRow != null && bottomTemplateRow != null)
            {
                for (var idx = 0; idx < extraRows; idx++)
                {
                    var newRowIndex = LastTemplateDataRow + idx;
                    var cloned = CloneRowForIndex(middleTemplateRow, newRowIndex);
                    bottomTemplateRow.AddBeforeSelf(cloned);
                }
            }

            UpdateMergeCells(root, extraRows);
        }

        // 2. Заполняем заголовок проекта (C2)
        var row2 = sheetData.Elements(MainNs + "row").FirstOrDefault(r => GetRowIndex(r) == 2);
        if (row2 != null)
        {
            SetCellInlineString(row2, "C2", projectTitle ?? string.Empty);
        }

        // 3. Очищаем область данных и записываем позиции
        var dataRowsByIndex = sheetData.Elements(MainNs + "row")
            .Where(r =>
            {
                var idx = GetRowIndex(r);
                return idx >= StartRow && idx < StartRow + totalDataRows;
            })
            .ToDictionary(GetRowIndex);

        for (var i = 0; i < totalDataRows; i++)
        {
            var rowNum = StartRow + i;
            if (!dataRowsByIndex.TryGetValue(rowNum, out var rowEl)) continue;

            ClearRowCellValues(rowEl);
            if (i < items.Count)
            {
                var item = items[i];
                SetCellNumber(rowEl, $"A{rowNum}", i + 1);
                SetCellInlineString(rowEl, $"B{rowNum}", item.DisplayName);
                SetCellNumber(rowEl, $"E{rowNum}", item.Quantity);
            }
        }

        sheetEntry.Delete();
        var newEntry = archive.CreateEntry("xl/worksheets/sheet1.xml", CompressionLevel.Optimal);
        using var outStream = newEntry.Open();
        doc.Save(outStream);
    }

    private static int GetRowIndex(XElement row)
    {
        return int.TryParse(row.Attribute("r")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx)
            ? idx
            : 0;
    }

    private static void ShiftRowElement(XElement row, int delta)
    {
        var oldIdx = GetRowIndex(row);
        if (oldIdx <= 0) return;

        var newIdx = oldIdx + delta;
        row.SetAttributeValue("r", newIdx.ToString(CultureInfo.InvariantCulture));
        foreach (var cell in row.Elements(MainNs + "c"))
        {
            var cellRef = cell.Attribute("r")?.Value;
            if (string.IsNullOrEmpty(cellRef)) continue;
            var m = CellRefRegex.Match(cellRef);
            if (m.Success)
            {
                cell.SetAttributeValue("r", m.Groups[1].Value + newIdx.ToString(CultureInfo.InvariantCulture));
            }
        }
    }

    private static XElement CloneRowForIndex(XElement sourceRow, int targetRowIndex)
    {
        var clone = new XElement(sourceRow);
        clone.SetAttributeValue("r", targetRowIndex.ToString(CultureInfo.InvariantCulture));
        foreach (var cell in clone.Elements(MainNs + "c"))
        {
            var cellRef = cell.Attribute("r")?.Value;
            if (!string.IsNullOrEmpty(cellRef))
            {
                var m = CellRefRegex.Match(cellRef);
                if (m.Success)
                {
                    cell.SetAttributeValue("r", m.Groups[1].Value + targetRowIndex.ToString(CultureInfo.InvariantCulture));
                }
            }

            ClearCell(cell);
        }

        return clone;
    }

    private static void UpdateMergeCells(XElement root, int extraRows)
    {
        var mergeCells = root.Element(MainNs + "mergeCells");
        if (mergeCells == null) return;

        foreach (var mc in mergeCells.Elements(MainNs + "mergeCell"))
        {
            var refAttr = mc.Attribute("ref")?.Value;
            if (string.IsNullOrEmpty(refAttr)) continue;

            var parts = refAttr.Split(':');
            if (parts.Length != 2) continue;

            var m1 = CellRefRegex.Match(parts[0]);
            var m2 = CellRefRegex.Match(parts[1]);
            if (!m1.Success || !m2.Success) continue;

            var r1 = int.Parse(m1.Groups[2].Value, CultureInfo.InvariantCulture);
            var r2 = int.Parse(m2.Groups[2].Value, CultureInfo.InvariantCulture);

            if (r1 >= LastTemplateDataRow) r1 += extraRows;
            if (r2 >= LastTemplateDataRow) r2 += extraRows;

            mc.SetAttributeValue("ref", $"{m1.Groups[1].Value}{r1}:{m2.Groups[1].Value}{r2}");
        }

        // Добавляем объединения B{r}:D{r} и F{r}:H{r} для новых строк
        for (var idx = 0; idx < extraRows; idx++)
        {
            var r = LastTemplateDataRow + idx;
            mergeCells.Add(new XElement(MainNs + "mergeCell", new XAttribute("ref", $"B{r}:D{r}")));
            mergeCells.Add(new XElement(MainNs + "mergeCell", new XAttribute("ref", $"F{r}:H{r}")));
        }

        mergeCells.SetAttributeValue("count", mergeCells.Elements(MainNs + "mergeCell").Count().ToString(CultureInfo.InvariantCulture));
    }

    private static void ClearRowCellValues(XElement row)
    {
        foreach (var cell in row.Elements(MainNs + "c"))
        {
            ClearCell(cell);
        }
    }

    private static void ClearCell(XElement cell)
    {
        cell.Attribute("t")?.Remove();
        cell.Element(MainNs + "v")?.Remove();
        cell.Element(MainNs + "f")?.Remove();
        cell.Element(MainNs + "is")?.Remove();
    }

    private static void SetCellInlineString(XElement row, string cellRef, string value)
    {
        var cell = FindOrCreateCell(row, cellRef);
        ClearCell(cell);
        cell.SetAttributeValue("t", "inlineStr");
        cell.Add(new XElement(MainNs + "is", new XElement(MainNs + "t", value)));
    }

    private static void SetCellNumber(XElement row, string cellRef, int value)
    {
        var cell = FindOrCreateCell(row, cellRef);
        ClearCell(cell);
        cell.Add(new XElement(MainNs + "v", value.ToString(CultureInfo.InvariantCulture)));
    }

    private static XElement FindOrCreateCell(XElement row, string cellRef)
    {
        var existing = row.Elements(MainNs + "c")
            .FirstOrDefault(c => string.Equals(c.Attribute("r")?.Value, cellRef, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            return existing;
        }

        var created = new XElement(MainNs + "c", new XAttribute("r", cellRef));
        row.Add(created);
        return created;
    }
}
