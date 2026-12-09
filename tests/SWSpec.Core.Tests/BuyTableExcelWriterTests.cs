using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using FluentAssertions;
using SWSpec.Core.Services;
using Xunit;

namespace SWSpec.Core.Tests;

public sealed class BuyTableExcelWriterTests
{
    [Fact]
    public void BuildOutputPath_ShouldAppendRussianSuffix()
    {
        var outPath = BuyTableExcelWriter.BuildOutputPath(@"D:\CAD\АБВГ.301182.001_Сборка.SLDASM");
        outPath.Should().Be(@"D:\CAD\АБВГ.301182.001_Сборка - В-Покупные.xlsx");
    }

    [Fact]
    public void WriteDocument_MoreThanFiveItems_ShouldBuildValidXlsxWithFixedHeaderAndFooter()
    {
        var outputPath = Path.Combine(Path.GetTempPath(), $"buytable_test_{Guid.NewGuid():N}.xlsx");
        var items = Enumerable.Range(1, 7)
            .Select(i => new BuyTableItem($"Болт М{i} ГОСТ 7798-70", i * 2))
            .ToList();

        try
        {
            BuyTableExcelWriter.WriteDocument(outputPath, "АБВГ.301182.001_Тест", items);

            File.Exists(outputPath).Should().BeTrue();
            using var archive = ZipFile.OpenRead(outputPath);

            using (var ctReader = new StreamReader(archive.GetEntry("[Content_Types].xml")!.Open()))
            {
                var ctXml = ctReader.ReadToEnd();
                ctXml.Should().Contain("spreadsheetml.sheet.main+xml");
            }

            var ns = (XNamespace)"http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var wsDoc = XDocument.Load(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            var rows = wsDoc.Root!.Element(ns + "sheetData")!.Elements(ns + "row").ToList();

            // 7 items start at row 6 -> rows 6..12, footer at rows 13..17
            rows.Any(r => r.Attribute("r")?.Value == "12").Should().BeTrue();
            rows.Any(r => r.Attribute("r")?.Value == "17").Should().BeTrue();

            var row6 = rows.First(r => r.Attribute("r")?.Value == "6");
            var cellB6 = row6.Elements(ns + "c").First(c => c.Attribute("r")?.Value == "B6");
            cellB6.Element(ns + "is")!.Element(ns + "t")!.Value.Should().Be("Болт М1 ГОСТ 7798-70");

            var row12 = rows.First(r => r.Attribute("r")?.Value == "12");
            var cellE12 = row12.Elements(ns + "c").First(c => c.Attribute("r")?.Value == "E12");
            cellE12.Element(ns + "v")!.Value.Should().Be("14");
        }
        finally
        {
            if (File.Exists(outputPath)) File.Delete(outputPath);
        }
    }
}
