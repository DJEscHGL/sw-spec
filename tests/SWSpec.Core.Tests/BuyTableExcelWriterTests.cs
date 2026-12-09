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

        var meta = new BuyTableMetadata(
            ProjectName: "АБВГ.301182.001_Тест",
            Note: "Заявка №42",
            DateText: "09.12.2026",
            DevelopedBy: "Иванов И.И.",
            CheckedBy: "Петров П.П.",
            ProjectManager: "Сидоров С.С.",
            Manager: "Кузнецов К.К.");

        try
        {
            BuyTableExcelWriter.WriteDocument(outputPath, meta, items);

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

            var row3 = rows.First(r => r.Attribute("r")?.Value == "3");
            row3.Elements(ns + "c").First(c => c.Attribute("r")?.Value == "C3")
                .Element(ns + "is")!.Element(ns + "t")!.Value.Should().Be("Заявка №42");

            var row6 = rows.First(r => r.Attribute("r")?.Value == "6");
            var cellB6 = row6.Elements(ns + "c").First(c => c.Attribute("r")?.Value == "B6");
            cellB6.Element(ns + "is")!.Element(ns + "t")!.Value.Should().Be("Болт М1 ГОСТ 7798-70");

            var row12 = rows.First(r => r.Attribute("r")?.Value == "12");
            var cellE12 = row12.Elements(ns + "c").First(c => c.Attribute("r")?.Value == "E12");
            cellE12.Element(ns + "v")!.Value.Should().Be("14");

            var row14 = rows.First(r => r.Attribute("r")?.Value == "14");
            row14.Elements(ns + "c").First(c => c.Attribute("r")?.Value == "C14")
                .Element(ns + "is")!.Element(ns + "t")!.Value.Should().Be("Иванов И.И.");
        }
        finally
        {
            if (File.Exists(outputPath)) File.Delete(outputPath);
        }
    }

    [Fact]
    public void WriteDocument_SingleItem_ShouldNotPadExtraBlankRows()
    {
        var outputPath = Path.Combine(Path.GetTempPath(), $"buytable_single_{Guid.NewGuid():N}.xlsx");
        var items = new[] { new BuyTableItem("Винт М4 ГОСТ 17473-80", 4) };

        try
        {
            BuyTableExcelWriter.WriteDocument(outputPath, new BuyTableMetadata(ProjectName: "Тест"), items);

            using var archive = ZipFile.OpenRead(outputPath);
            var ns = (XNamespace)"http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var wsDoc = XDocument.Load(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            var rows = wsDoc.Root!.Element(ns + "sheetData")!.Elements(ns + "row").ToList();

            // 1 item at row 6 -> footer starts immediately at row 7..11
            rows.Any(r => r.Attribute("r")?.Value == "6").Should().BeTrue();
            rows.Any(r => r.Attribute("r")?.Value == "7").Should().BeTrue();
            rows.Any(r => r.Attribute("r")?.Value == "11").Should().BeTrue();
            rows.Any(r => r.Attribute("r")?.Value == "12").Should().BeFalse();
        }
        finally
        {
            if (File.Exists(outputPath)) File.Delete(outputPath);
        }
    }

    [Fact]
    public void WriteDocument_ProductionList_ShouldUseCustomTitleAndSuffix()
    {
        var outPath = BuyTableExcelWriter.BuildOutputPath(@"D:\CAD\АБВГ.301182.001_Сборка.SLDASM", "В-Изготовление");
        outPath.Should().Be(@"D:\CAD\АБВГ.301182.001_Сборка - В-Изготовление.xlsx");

        var tempPath = Path.Combine(Path.GetTempPath(), $"prodtable_{Guid.NewGuid():N}.xlsx");
        var items = new[] { new BuyTableItem("АБВГ.001_Крышка", 2) };

        try
        {
            BuyTableExcelWriter.WriteDocument(
                tempPath,
                new BuyTableMetadata(ProjectName: "Тест"),
                items,
                documentTitle: "Ведомость заказных изделий",
                sheetName: "Ведомость заказных");

            using var archive = ZipFile.OpenRead(tempPath);
            var ns = (XNamespace)"http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var wsDoc = XDocument.Load(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            var row1 = wsDoc.Root!.Element(ns + "sheetData")!.Elements(ns + "row").First(r => r.Attribute("r")?.Value == "1");
            row1.Elements(ns + "c").First(c => c.Attribute("r")?.Value == "A1")
                .Element(ns + "is")!.Element(ns + "t")!.Value.Should().Be("Ведомость заказных изделий");
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }
}
