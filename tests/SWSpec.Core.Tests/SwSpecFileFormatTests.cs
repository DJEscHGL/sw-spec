using FluentAssertions;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using Xunit;

namespace SWSpec.Core.Tests;

public sealed class SwSpecFileFormatTests
{
    private readonly SwSpecFileSerializer _serializer = new();
    private readonly SwSpecFileValidator _validator = new();

    [Fact]
    public void SerializeAndDeserialize_V2_ShouldLosslesslyPreserveAllMetadataStampLayoutAndCadLinks()
    {
        var doc = new SpecificationDocument
        {
            Language            = "ru-RU",
            FormType            = SpecificationFormType.Single,
            SourceAssemblyPath  = @"D:\Projects\Hinge\Шарнир.SLDASM",
            ActiveConfiguration = "00",
            SolidWorksVersion   = "2024 SP2.0",
            ProfileName         = "default",
            AutoWrapText        = true,
            Stamp = new StampData
            {
                Designation              = "АБВГ.301182.001",
                Name                     = "Шарнир приводной",
                Organization             = "КБ Конструктор",
                Department               = "ОГК-1",
                DevelopedBy              = "Инженер-1",
                DevelopedDate            = "18.11.26",
                CheckedBy                = "Инженер-2",
                CheckedDate              = "18.11.26",
                TechControlBy            = "Технолог",
                NormControlBy            = "Нормоконтролер",
                ApprovedBy               = "Начальник",
                Letter1                  = "О",
                Letter2                  = "1",
                PrimaryApplication       = "АБВГ.300000.001",
                ReferenceNumber          = "СП-14",
                OriginalInventoryNumber  = "1024",
                ReplacedInventoryNumber  = "0998",
                DuplicateInventoryNumber = "2048",
                SheetFormat              = "А4"
            }
        };

        doc.Pagination.MaxLinesFirstPage = 26;
        doc.Pagination.MaxLinesSubsequentPages = 30;
        doc.ReservePositionsBySection[SectionType.Parts] = 4;

        var parts = doc.GetOrCreateSection(SectionType.Parts);
        parts.ReservePositions = 4;

        var row = SpecificationRow.CreateComponent(
            SectionType.Parts,
            format: "БЧ",
            zone: "А2",
            position: "5",
            designation: "АБВГ.715112.003",
            name: "Ось",
            quantity: "2",
            note: "Термообработка",
            sourceComponentId: "cmp_axis");
        row.IsPositionLocked   = true;
        row.IsRowLocked        = true;
        row.PositionDirective  = "|5";
        row.IsSolidWorksLinked = true;
        row.CadFilePath        = @"D:\Projects\Hinge\axis.sldprt";
        row.CadConfiguration   = "00";
        row.WrapBreaksRaw      = "$1$Ось";
        row.IsModified         = true;
        parts.Rows.Add(row);

        var lockedBlank = SpecificationRow.CreateBlank(SectionType.Parts);
        lockedBlank.IsRowLocked = true;
        parts.Rows.Add(lockedBlank);

        new PaginationEngine(doc.Pagination).Paginate(doc);

        var json = _serializer.Serialize(doc);
        var validation = _validator.ValidateJson(json);
        validation.IsValid.Should().BeTrue(string.Join("; ", validation.Errors));
        validation.DetectedSchemaVersion.Should().Be("2.0");

        var restored = _serializer.Deserialize(json);

        restored.SchemaVersion.Should().Be("2.0");
        restored.SourceAssemblyPath.Should().Be(@"D:\Projects\Hinge\Шарнир.SLDASM");
        restored.SolidWorksVersion.Should().Be("2024 SP2.0");
        restored.ReservePositionsBySection[SectionType.Parts].Should().Be(4);

        restored.Stamp.Designation.Should().Be("АБВГ.301182.001");
        restored.Stamp.TechControlBy.Should().Be("Технолог");
        restored.Stamp.Letter1.Should().Be("О");
        restored.Stamp.Letter2.Should().Be("1");
        restored.Stamp.PrimaryApplication.Should().Be("АБВГ.300000.001");
        restored.Stamp.OriginalInventoryNumber.Should().Be("1024");
        restored.Stamp.DuplicateInventoryNumber.Should().Be("2048");

        var restoredRow = restored.Sections.Single(s => s.SectionType == SectionType.Parts).Rows[0];
        restoredRow.Format.Should().Be("БЧ");
        restoredRow.Zone.Should().Be("А2");
        restoredRow.PositionNumber.Should().Be(5);
        restoredRow.IsPositionLocked.Should().BeTrue();
        restoredRow.IsRowLocked.Should().BeTrue();
        restoredRow.PositionDirective.Should().Be("|5");
        restored.GetAllFlatRows().Should().Contain(r => r.Kind == RowKind.Blank && r.IsRowLocked);
        restoredRow.IsSolidWorksLinked.Should().BeTrue();
        restoredRow.CadFilePath.Should().Be(@"D:\Projects\Hinge\axis.sldprt");
        restoredRow.WrapBreaksRaw.Should().Be("$1$Ось");
        restoredRow.IsModified.Should().BeTrue();
    }

    [Fact]
    public void Deserialize_LegacyV1_ShouldMigrateCleanlyToV2()
    {
        const string legacyV1 = """
            {
              "format": "swspec",
              "schema_version": "1.0",
              "source_assembly": "C:\\CAD\\Old.SLDASM",
              "active_configuration": "Default",
              "document": {
                "designation": "АБВГ.111111.001",
                "name": "Спецификация"
              },
              "rows": [
                { "type": "section", "name": "Детали" },
                { "type": "empty" },
                { "type": "row", "format": "А4", "pos": "1", "designation": "АБВГ.111111.002", "name": "Крышка", "qty": "2" }
              ]
            }
            """;

        var check = _validator.ValidateJson(legacyV1);
        check.IsValid.Should().BeTrue();
        check.DetectedSchemaVersion.Should().Be("1.0");

        var doc = _serializer.Deserialize(legacyV1);

        doc.SchemaVersion.Should().Be("2.0");
        doc.SourceAssemblyPath.Should().Be(@"C:\CAD\Old.SLDASM");
        doc.ActiveConfiguration.Should().Be("Default");
        doc.Pagination.MaxLinesFirstPage.Should().Be(26);
        doc.Pagination.MaxLinesSubsequentPages.Should().Be(30);
        doc.Sections.Single(s => s.SectionType == SectionType.Parts).Rows[0].Name.Should().Be("Крышка");
    }

    [Fact]
    public void SaveToFile_ShouldPerformAtomicWriteAndOptionalBackup()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"swspec_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var path = Path.Combine(tempDir, "Шарнир.swspec");
            var doc = new SpecificationDocument
            {
                Stamp = new StampData { Designation = "АБВГ.001", Name = "Тест 1" }
            };
            doc.GetOrCreateSection(SectionType.Parts).Rows.Add(
                SpecificationRow.CreateComponent(SectionType.Parts, position: "1", name: "Деталь 1", quantity: "1"));

            _serializer.SaveToFile(doc, path, createBackup: false);
            File.Exists(path).Should().BeTrue();
            File.Exists(path + ".bak").Should().BeFalse();

            // Обновляем и сохраняем с бэкапом
            doc.Stamp.Name = "Тест 2";
            _serializer.SaveToFile(doc, path, createBackup: true);

            File.Exists(path + ".bak").Should().BeTrue();
            Directory.GetFiles(tempDir, "*.tmp").Should().BeEmpty();

            var (loaded, validation) = _serializer.ValidateAndLoadFromFile(path);
            validation.IsValid.Should().BeTrue();
            loaded.Should().NotBeNull();
            loaded!.Stamp.Name.Should().Be("Тест 2");

            var backupDoc = _serializer.LoadFromFile(path + ".bak");
            backupDoc.Stamp.Name.Should().Be("Тест 1");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Validator_ShouldDetectInvalidJsonUnsupportedVersionAndDuplicatePositions()
    {
        _validator.ValidateJson("{ broken json").IsValid.Should().BeFalse();

        var badVersion = _validator.ValidateJson("""{"format":"swspec","schema_version":"9.9","document":{},"rows":[]}""");
        badVersion.IsValid.Should().BeFalse();

        var badRowType = _validator.ValidateJson("""{"format":"swspec","schema_version":"2.0","document":{},"rows":[{"type":"alien"}]}""");
        badRowType.IsValid.Should().BeFalse();

        var docWithDup = new SpecificationDocument
        {
            Stamp = new StampData { Designation = "АБВГ.001" }
        };
        var parts = docWithDup.GetOrCreateSection(SectionType.Parts);
        parts.Rows.Add(SpecificationRow.CreateComponent(SectionType.Parts, position: "3", designation: "АБВГ.002", name: "Деталь А", quantity: "1"));
        parts.Rows.Add(SpecificationRow.CreateComponent(SectionType.Parts, position: "3", designation: "АБВГ.003", name: "Деталь Б", quantity: "1"));

        var semCheck = _validator.ValidateDocument(docWithDup);
        semCheck.Warnings.Should().Contain(w => w.Contains("дублирующийся номер позиции 3", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MultiSheetDocument_ShouldValidateAndLoadWithTwoSheets()
    {
        var doc = new SpecificationDocument
        {
            Language = "ru-RU",
            FormType = SpecificationFormType.Single,
            Stamp = new StampData
            {
                Designation = "АБВГ.301182.001",
                Name = "Петля шарнирная",
                Organization = ""
            }
        };

        var parts = doc.GetOrCreateSection(SectionType.Parts);
        for (var i = 1; i <= 30; i++)
        {
            parts.Rows.Add(SpecificationRow.CreateComponent(SectionType.Parts, position: i.ToString(), designation: $"АБВГ.301182.{i:D3}", name: $"Деталь {i}", quantity: "1"));
        }

        var tempFile = Path.Combine(Path.GetTempPath(), $"swspec_multisheet_{Guid.NewGuid():N}.swspec");
        try
        {
            _serializer.SaveToFile(doc, tempFile);
            var (loaded, validation) = _serializer.ValidateAndLoadFromFile(tempFile);

            validation.IsValid.Should().BeTrue(string.Join("; ", validation.Errors));
            validation.DetectedSchemaVersion.Should().Be("2.0");
            loaded.Should().NotBeNull();
            loaded!.Pages.Should().HaveCount(2);
            loaded.Stamp.Designation.Should().Be("АБВГ.301182.001");
            loaded.Stamp.DevelopedBy.Should().BeEmpty();
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }
}
