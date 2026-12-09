using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml.Linq;
using FluentAssertions;
using SWSpec.Core.Services;
using Xunit;

namespace SWSpec.Core.Tests;

public sealed class RoutingMatrixExcelWriterTests
{
    [Fact]
    public void BuildOutputPath_ShouldAppendRussianRoutingMatrixSuffix()
    {
        var path = RoutingMatrixExcelWriter.BuildOutputPath(@"D:\NonExistent\АБВГ.301182.001_Привод.SLDASM");
        path.Should().Be(@"D:\NonExistent\АБВГ.301182.001_Привод - Шахматка.xlsx");
    }

    [Fact]
    public void WriteDocument_ShouldCreateHierarchyMergesOperationsAndAutoCoatingMark()
    {
        var outPath = Path.Combine(Path.GetTempPath(), $"routing_matrix_{Guid.NewGuid():N}.xlsx");
        var rows = new[]
        {
            new RoutingMatrixRow
            {
                Level = 0,
                Quantity = 1,
                IsAssembly = true,
                DisplayName = "АБВГ.000_Главное изделие"
            },
            new RoutingMatrixRow
            {
                Level = 1,
                Quantity = 2,
                IsAssembly = true,
                DisplayName = "АБВГ.100_Узел сварной",
                Welding = true
            },
            new RoutingMatrixRow
            {
                Level = 2,
                Quantity = 4,
                IsAssembly = false,
                DisplayName = "АБВГ.101_Кронштейн",
                Material = "Лист Ст3, S=3 мм",
                Cutting = true,
                Bending = true,
                CoatingType = "Цинкование"
            },
            new RoutingMatrixRow
            {
                Level = 1,
                Quantity = 1,
                IsAssembly = true,
                DisplayName = "АБВГ.200_Плата управления",
                Note = "Плата"
            }
        };

        try
        {
            RoutingMatrixExcelWriter.WriteDocument(outPath, rows);
            File.Exists(outPath).Should().BeTrue();

            using var archive = ZipFile.OpenRead(outPath);
            var ns = (XNamespace)"http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var wsDoc = XDocument.Load(archive.GetEntry("xl/worksheets/sheet1.xml")!.Open());

            var merges = wsDoc.Root!.Element(ns + "mergeCells")!
                .Elements(ns + "mergeCell")
                .Select(m => m.Attribute("ref")!.Value)
                .ToList();

            // Header merge + vertical hierarchy merge on column A (rows 3..5) + horizontal name merges
            merges.Should().Contain("A1:F1");
            merges.Should().Contain("A3:A5");
            merges.Should().Contain("B3:F3");
            merges.Should().Contain("C4:F4");

            var sheetRows = wsDoc.Root.Element(ns + "sheetData")!.Elements(ns + "row").ToList();
            var bracketRow = sheetRows.First(r => r.Attribute("r")?.Value == "4"); // row index 4 = Level 2 part

            string? GetCellText(XElement rowEl, string cellRef)
            {
                var c = rowEl.Elements(ns + "c").First(x => x.Attribute("r")?.Value == cellRef);
                return c.Element(ns + "is")?.Element(ns + "t")?.Value ?? c.Element(ns + "v")?.Value;
            }

            GetCellText(bracketRow, "C4").Should().Be("АБВГ.101_Кронштейн");
            GetCellText(bracketRow, "G4").Should().Be("4");
            GetCellText(bracketRow, "H4").Should().Be("Лист Ст3, S=3 мм");
            GetCellText(bracketRow, "I4").Should().Be("X"); // Резка
            GetCellText(bracketRow, "J4").Should().Be("X"); // Гибка
            GetCellText(bracketRow, "Q4").Should().Be("X"); // Покрытие автоматически при заполненном Тип покрытия
            GetCellText(bracketRow, "R4").Should().Be("Цинкование");
        }
        finally
        {
            if (File.Exists(outPath)) File.Delete(outPath);
        }
    }
}
