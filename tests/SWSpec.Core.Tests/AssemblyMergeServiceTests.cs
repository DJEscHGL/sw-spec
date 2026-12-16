using FluentAssertions;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using Xunit;

namespace SWSpec.Core.Tests;

public sealed class AssemblyMergeServiceTests
{
    private readonly AssemblyMergeService _service = new();

    [Fact]
    public void Merge_ToolboxFastenerWithFileNameAsProductName_ShouldClassifyToStandardProductsAndSumQuantity()
    {
        var snapshot = new SwAssemblySnapshot
        {
            FilePath            = @"C:\CAD\Assembly\Unit.SLDASM",
            ActiveConfiguration = "00",
            SolidWorksVersion   = "2024 SP2.0",
            Designation         = "АБВГ.301182.001",
            Name                = "Узел приводной",
            Format              = "А2",
            Components = new[]
            {
                new SwComponentSnapshot
                {
                    FilePath              = @"C:\Toolbox\bolt_m8x25.sldprt",
                    FileNameWithoutExt    = "Болт М8х25 ГОСТ 7805-70",
                    Configuration         = "M8x25",
                    Name                  = "Hex Bolt ISO",
                    SectionRaw            = "",
                    Quantity              = 2,
                    IsToolbox             = true,
                    FileNameAsProductName = true
                },
                new SwComponentSnapshot
                {
                    FilePath              = @"C:\Toolbox\bolt_m8x25.sldprt",
                    FileNameWithoutExt    = "Болт М8х25 ГОСТ 7805-70",
                    Configuration         = "M8x25",
                    Name                  = "Hex Bolt ISO",
                    SectionRaw            = "",
                    Quantity              = 4,
                    IsToolbox             = true,
                    FileNameAsProductName = true
                },
                new SwComponentSnapshot
                {
                    FilePath              = @"C:\Toolbox\washer_8.sldprt",
                    FileNameWithoutExt    = "Шайба 8 ГОСТ 11371-78",
                    Configuration         = "M8",
                    Name                  = "Шайба 8 ГОСТ 11371-78",
                    SectionRaw            = "",
                    Quantity              = 6,
                    IsToolbox             = true,
                    FileNameAsProductName = false
                }
            }
        };

        var doc = new SpecificationDocument();
        var result = _service.MergeIntoDocument(doc, snapshot);

        result.UnclassifiedComponents.Should().BeEmpty();
        var stdSection = doc.Sections.Single(s => s.SectionType == SectionType.StandardProducts);
        stdSection.Rows.Should().HaveCount(2);

        var bolt = stdSection.Rows.Single(r => r.Name == "Болт М8х25 ГОСТ 7805-70");
        bolt.Quantity.Should().Be("6");
        bolt.NumericQuantity.Should().Be(6);
        bolt.IsSolidWorksLinked.Should().BeTrue();

        var washer = stdSection.Rows.Single(r => r.Name == "Шайба 8 ГОСТ 11371-78");
        washer.Quantity.Should().Be("6");
    }

    [Fact]
    public void Merge_UnclassifiedComponents_ShouldBeExcludedFromTableAndReturnedInResult()
    {
        var snapshot = new SwAssemblySnapshot
        {
            FilePath    = @"C:\CAD\Unit.SLDASM",
            Designation = "АБВГ.100000.001",
            Name        = "Механизм",
            Format      = "А3",
            Components = new[]
            {
                new SwComponentSnapshot
                {
                    FilePath           = @"C:\CAD\part_ok.sldprt",
                    FileNameWithoutExt = "Корпус",
                    Format             = "А4",
                    Designation        = "АБВГ.100000.002",
                    Name               = "Корпус",
                    SectionRaw         = "Детали",
                    Quantity           = 1
                },
                new SwComponentSnapshot
                {
                    FilePath           = @"C:\CAD\no_section.sldprt",
                    FileNameWithoutExt = "Крышка_черновик",
                    Name               = "Крышка черновик",
                    SectionRaw         = "",
                    Quantity           = 2
                },
                new SwComponentSnapshot
                {
                    FilePath           = @"C:\CAD\bad_section.sldprt",
                    FileNameWithoutExt = "Вставка_неизвестная",
                    Name               = "",
                    SectionRaw         = "НесуществующийРаздел",
                    Quantity           = 1
                }
            }
        };

        var doc = new SpecificationDocument();
        var result = _service.MergeIntoDocument(doc, snapshot);

        var allComponents = doc.Sections.SelectMany(s => s.Rows).ToList();
        allComponents.Should().NotContain(r => r.Name.Contains("черновик") || r.Name.Contains("Вставка"));
        allComponents.Should().ContainSingle(r => r.Section == SectionType.Parts && r.Name == "Корпус");

        result.UnclassifiedComponents.Should().HaveCount(2);
        result.UnclassifiedComponents.Should().Contain(u => u.DisplayName == "Крышка черновик" && u.Quantity == 2);
        result.UnclassifiedComponents.Should().Contain(u => u.DisplayName == "Вставка_неизвестная" && u.Quantity == 1);
    }

    [Fact]
    public void Merge_EnvelopeSuppressedAndExcludedFromBom_ShouldBeSkippedCompletely()
    {
        var snapshot = new SwAssemblySnapshot
        {
            FilePath    = @"C:\CAD\Unit.SLDASM",
            Designation = "АБВГ.200000.001",
            Name        = "Привод",
            Format      = "А3",
            Components = new[]
            {
                new SwComponentSnapshot { FilePath = @"C:\CAD\env.sldprt", Name = "Конверт", SectionRaw = "Детали", IsEnvelope = true },
                new SwComponentSnapshot { FilePath = @"C:\CAD\sup.sldprt", Name = "Погашенная", SectionRaw = "Детали", IsSuppressed = true },
                new SwComponentSnapshot { FilePath = @"C:\CAD\exb.sldprt", Name = "Исключенная", SectionRaw = "Детали", IsExcludedFromBom = true },
                new SwComponentSnapshot { FilePath = @"C:\CAD\env_unclass.sldprt", Name = "КонвертБР", SectionRaw = "", IsEnvelope = true },
                new SwComponentSnapshot { FilePath = @"C:\CAD\real.sldprt", Format = "А4", Designation = "АБВГ.200000.002", Name = "Вал", SectionRaw = "Детали", Quantity = 1 }
            }
        };

        var doc = new SpecificationDocument();
        var result = _service.MergeIntoDocument(doc, snapshot);

        result.UnclassifiedComponents.Should().BeEmpty();
        var parts = doc.Sections.Single(s => s.SectionType == SectionType.Parts).Rows;
        parts.Should().HaveCount(1);
        parts[0].Name.Should().Be("Вал");
    }

    [Fact]
    public void Merge_RootAssemblyStampAndDocumentationAutoRow_ShouldApplyActiveStampProfile()
    {
        var profile = new StampProfile
        {
            ProfileName = "team_profile",
            Stamp = new StampProfileData
            {
                DevelopedBy   = "Инженер А.",
                CheckedBy     = "Инженер Б.",
                TechControlBy = "Инженер В.",
                NormControlBy = "Инженер Г.",
                ApprovedBy    = "Инженер Д.",
                Organization  = "КБ Механика",
                Letter1       = "О",
                Letter2       = "1"
            }
        };

        var snapshot = new SwAssemblySnapshot
        {
            FilePath            = @"C:\CAD\Hinge.SLDASM",
            ActiveConfiguration = "00",
            SolidWorksVersion   = "2024 SP2.0",
            Designation         = "АБВГ.301182.001",
            Name                = "Шарнир",
            Format              = "А3",
            Components          = Array.Empty<SwComponentSnapshot>()
        };

        var doc = new SpecificationDocument();
        var result = _service.MergeIntoDocument(doc, snapshot, profile);

        result.AddedCount.Should().Be(1);
        doc.ProfileName.Should().Be("team_profile");
        doc.Stamp.Designation.Should().Be("АБВГ.301182.001");
        doc.Stamp.Name.Should().Be("Шарнир");
        doc.Stamp.DevelopedBy.Should().Be("Инженер А.");
        doc.Stamp.CheckedBy.Should().Be("Инженер Б.");
        doc.Stamp.TechControlBy.Should().Be("Инженер В.");
        doc.Stamp.NormControlBy.Should().Be("Инженер Г.");
        doc.Stamp.ApprovedBy.Should().Be("Инженер Д.");
        doc.Stamp.Organization.Should().Be("КБ Механика");
        doc.Stamp.Letter1.Should().Be("О");
        doc.Stamp.Letter2.Should().Be("1");

        var docsSection = doc.Sections.Single(s => s.SectionType == SectionType.Documentation);
        docsSection.Rows.Should().HaveCount(1);
        docsSection.Rows[0].Format.Should().Be("А3");
        docsSection.Rows[0].Designation.Should().Be("АБВГ.301182.001СБ");
        docsSection.Rows[0].Name.Should().Be("Сборочный чертеж");
        docsSection.Rows[0].IsSolidWorksLinked.Should().BeTrue();
    }

    [Fact]
    public void SmartMerge_ShouldProtectLockedRowsUpdateUnlockedRemoveStaleAndKeepManualRows()
    {
        var lockedDocRow = SpecificationRow.CreateComponent(
            SectionType.Documentation,
            format: "А2",
            designation: "АБВГ.301182.001СБ",
            name: "Сборочный чертеж (ручной формат)");
        lockedDocRow.IsSolidWorksLinked = true;
        lockedDocRow.IsRowLocked = true;

        var lockedPartRow = SpecificationRow.CreateComponent(
            SectionType.Parts,
            format: "А4",
            designation: "АБВГ.713141.001",
            name: "Вилка наружная (ручная правка)",
            quantity: "99");
        lockedPartRow.CadFilePath = @"C:\CAD\fork1.sldprt";
        lockedPartRow.CadConfiguration = "00";
        lockedPartRow.IsSolidWorksLinked = true;
        lockedPartRow.IsRowLocked = true;

        var lockedRemovedPartRow = SpecificationRow.CreateComponent(
            SectionType.Parts,
            format: "А4",
            designation: "АБВГ.713141.999",
            name: "Защищенная удаленная деталь",
            quantity: "1");
        lockedRemovedPartRow.CadFilePath = @"C:\CAD\removed_but_locked.sldprt";
        lockedRemovedPartRow.IsSolidWorksLinked = true;
        lockedRemovedPartRow.IsRowLocked = true;

        var unlockedUpdateRow = SpecificationRow.CreateComponent(
            SectionType.Parts,
            format: "А4",
            designation: "АБВГ.713141.002",
            name: "Вилка внутренняя (старое имя)",
            quantity: "1");
        unlockedUpdateRow.CadFilePath = @"C:\CAD\fork2.sldprt";
        unlockedUpdateRow.CadConfiguration = "00";
        unlockedUpdateRow.IsSolidWorksLinked = true;
        unlockedUpdateRow.IsRowLocked = false;

        var unlockedStaleRow = SpecificationRow.CreateComponent(
            SectionType.Parts,
            format: "А4",
            designation: "АБВГ.713141.888",
            name: "Удаленная из сборки деталь",
            quantity: "1");
        unlockedStaleRow.CadFilePath = @"C:\CAD\deleted.sldprt";
        unlockedStaleRow.IsSolidWorksLinked = true;
        unlockedStaleRow.IsRowLocked = false;

        var manualRow = SpecificationRow.CreateComponent(
            SectionType.Materials,
            name: "Краска ПФ-115 (ручная строка)",
            note: "0.2 кг");
        manualRow.IsSolidWorksLinked = false;
        manualRow.IsRowLocked = false;

        var existingFlat = new List<SpecificationRow>
        {
            SpecificationRow.CreateSectionHeader(SectionType.Documentation),
            SpecificationRow.CreateBlank(SectionType.Documentation),
            lockedDocRow,
            SpecificationRow.CreateBlank(SectionType.Documentation),
            SpecificationRow.CreateSectionHeader(SectionType.Parts),
            SpecificationRow.CreateBlank(SectionType.Parts),
            lockedPartRow,
            lockedRemovedPartRow,
            unlockedUpdateRow,
            unlockedStaleRow,
            SpecificationRow.CreateBlank(SectionType.Parts),
            SpecificationRow.CreateSectionHeader(SectionType.Materials),
            SpecificationRow.CreateBlank(SectionType.Materials),
            manualRow
        };

        var snapshot = new SwAssemblySnapshot
        {
            FilePath            = @"C:\CAD\Hinge.SLDASM",
            ActiveConfiguration = "00",
            Designation         = "АБВГ.301182.001",
            Name                = "Шарнир",
            Format              = "А3",
            Components = new[]
            {
                new SwComponentSnapshot
                {
                    FilePath      = @"C:\CAD\fork1.sldprt",
                    Configuration = "00",
                    Format        = "А4",
                    Designation   = "АБВГ.713141.001",
                    Name          = "Вилка наружная",
                    SectionRaw    = "Детали",
                    Quantity      = 1
                },
                new SwComponentSnapshot
                {
                    FilePath      = @"C:\CAD\fork2.sldprt",
                    Configuration = "00",
                    Format        = "А3",
                    Designation   = "АБВГ.713141.002",
                    Name          = "Вилка внутренняя",
                    SectionRaw    = "Детали",
                    Quantity      = 3
                },
                new SwComponentSnapshot
                {
                    FilePath      = @"C:\CAD\new_axis.sldprt",
                    Configuration = "00",
                    Format        = "БЧ",
                    Designation   = "АБВГ.715112.003",
                    Name          = "Ось",
                    SectionRaw    = "Детали",
                    Quantity      = 2
                }
            }
        };

        var stamp = new StampData();
        var (merged, result) = _service.MergeFlatRows(existingFlat, stamp, snapshot);

        result.SkippedLockedCount.Should().Be(2); // lockedDocRow + lockedPartRow
        result.UpdatedCount.Should().Be(1);       // fork2 updated in-place
        result.RemovedCount.Should().Be(1);       // unlockedStaleRow removed
        result.AddedCount.Should().Be(1);         // new_axis added

        // Locked rows untouched
        merged.Should().ContainSingle(r => r.Name == "Сборочный чертеж (ручной формат)" && r.Format == "А2" && r.IsRowLocked);
        merged.Should().ContainSingle(r => r.Name == "Вилка наружная (ручная правка)" && r.Quantity == "99" && r.IsRowLocked);
        merged.Should().ContainSingle(r => r.Name == "Защищенная удаленная деталь" && r.IsRowLocked);

        // Unlocked CAD row updated in-place
        merged.Should().ContainSingle(r => r.CadFilePath == @"C:\CAD\fork2.sldprt" && r.Name == "Вилка внутренняя" && r.Format == "А3" && r.Quantity == "3");

        // Stale unlocked CAD row removed
        merged.Should().NotContain(r => r.Name == "Удаленная из сборки деталь");

        // New CAD component added
        merged.Should().ContainSingle(r => r.Name == "Ось" && r.Format == "БЧ" && r.Quantity == "2" && r.IsSolidWorksLinked);

        // Manual non-CAD row preserved
        merged.Should().ContainSingle(r => r.Name == "Краска ПФ-115 (ручная строка)" && !r.IsSolidWorksLinked);
    }

    [Fact]
    public void PropertyMappingConfig_CreateDefault_ShouldExposeSwTemplatesSpecAndToolboxSchema()
    {
        var cfg = PropertyMappingConfig.CreateDefault();

        PropertyMappingConfig.BuiltInSpecPropertyNames.Should().BeEquivalentTo(
            new[] { "Формат", "Обозначение", "Наименование", "Примечание", "Раздел" });
        PropertyMappingConfig.NonSpecTemplateProperties.Should().Contain(
            new[] { "Заготовка", "Типоразмер", "Материал", "Масса" });

        cfg.GetCandidates("Format").Should().Contain("Формат");
        cfg.GetCandidates("Designation").Should().Contain("Обозначение");
        cfg.GetCandidates("Name").Should().Contain("Наименование");
        cfg.GetCandidates("Note").Should().Contain("Примечание");
        cfg.GetCandidates("Section").Should().Contain("Раздел");
        cfg.GetCandidates("ToolboxFileNameAsProductName").Should().Contain("file_name_as_product_name");
        cfg.GetCandidates("ToolboxIsFastener").Should().Contain("IsFastener");
    }

    [Fact]
    public void Merge_ToolboxFastenerWithEmptyName_ShouldUseConfigurationInsteadOfInternalFileName()
    {
        var snapshot = new SwAssemblySnapshot
        {
            FilePath = @"C:\CAD\Assembly\Unit.SLDASM",
            Components = new List<SwComponentSnapshot>
            {
                new SwComponentSnapshot
                {
                    FilePath              = @"C:\SolidWorks Data\browser\gost\SC GOST 11738_gost.sldprt",
                    FileNameWithoutExt    = "SC GOST 11738_gost",
                    Configuration         = "Винт М6х16 ГОСТ 11738-84",
                    Name                  = string.Empty,
                    SectionRaw            = string.Empty,
                    Quantity              = 2,
                    IsToolbox             = true,
                    FileNameAsProductName = false
                },
                new SwComponentSnapshot
                {
                    FilePath              = @"C:\SolidWorks Data\browser\gost\Washer 11371_gost.sldprt",
                    FileNameWithoutExt    = "Washer 11371_gost",
                    Configuration         = "Шайба 6 ГОСТ 11371-78",
                    Name                  = string.Empty,
                    SectionRaw            = string.Empty,
                    Quantity              = 2,
                    IsToolbox             = true,
                    FileNameAsProductName = false
                }
            }
        };

        var svc = new AssemblyMergeService();
        var (merged, result) = svc.MergeFlatRows(Array.Empty<SpecificationRow>(), new StampData(), snapshot);

        result.UnclassifiedComponents.Should().BeEmpty();
        merged.Should().ContainSingle(r =>
            r.Section == SectionType.StandardProducts &&
            r.Name == "Винт М6х16 ГОСТ 11738-84" &&
            r.Quantity == "2");
        merged.Should().ContainSingle(r =>
            r.Section == SectionType.StandardProducts &&
            r.Name == "Шайба 6 ГОСТ 11371-78" &&
            r.Quantity == "2");
    }

    [Fact]
    public void Merge_ReReadingWrappedCadRows_ShouldNotLeaveOrphanedContinuationsOrDuplicateName()
    {
        var snapshot = new SwAssemblySnapshot
        {
            FilePath = @"C:\CAD\Assembly\Unit.SLDASM",
            Components = new List<SwComponentSnapshot>
            {
                new SwComponentSnapshot
                {
                    FilePath           = @"C:\CAD\Parts\handle.sldprt",
                    FileNameWithoutExt = "handle",
                    Configuration      = "Default",
                    Name               = "Ручка скоба Essentra (Mesan) 287-200",
                    SectionRaw         = "Прочие изделия",
                    Quantity           = 1
                }
            }
        };

        var parentRow = SpecificationRow.CreateComponent(
            SectionType.OtherProducts,
            string.Empty,
            string.Empty,
            "Ручка скоба Essentra",
            "1");
        parentRow.CadFilePath = @"C:\CAD\Parts\handle.sldprt";
        parentRow.CadConfiguration = "Default";
        parentRow.IsSolidWorksLinked = true;

        var wrappedChild = new SpecificationRow
        {
            Kind = RowKind.WrappedContinuation,
            Section = SectionType.OtherProducts,
            Name = "(Mesan) 287-200",
            IsSolidWorksLinked = false
        };

        var existing = new List<SpecificationRow>
        {
            SpecificationRow.CreateSectionHeader(SectionType.OtherProducts),
            SpecificationRow.CreateBlank(SectionType.OtherProducts),
            parentRow,
            wrappedChild
        };

        var svc = new AssemblyMergeService();
        var (merged, _) = svc.MergeFlatRows(existing, new StampData(), snapshot);

        merged.Count(r => r.Kind == RowKind.WrappedContinuation).Should().Be(0);
        merged.Should().ContainSingle(r =>
            r.Kind == RowKind.Component &&
            r.Name == "Ручка скоба Essentra (Mesan) 287-200" &&
            r.Quantity == "1");
    }

    [Fact]
    public void Merge_ToolboxFastenerWithFileNameAsProductNameOrEnglishName_ShouldPreferCyrillicConfiguration()
    {
        var snapshot = new SwAssemblySnapshot
        {
            FilePath = @"C:\CAD\Assembly\Unit.SLDASM",
            Components = new List<SwComponentSnapshot>
            {
                new SwComponentSnapshot
                {
                    FilePath              = @"C:\SolidWorks Data\browser\gost\SC GOST 11738_gost.sldprt",
                    FileNameWithoutExt    = "SC GOST 11738_gost",
                    Configuration         = "Винт М6х16 ГОСТ 11738-84",
                    Name                  = "SC GOST 11738_gost",
                    SectionRaw            = "Стандартные изделия",
                    Quantity              = 2,
                    IsToolbox             = true,
                    FileNameAsProductName = true
                },
                new SwComponentSnapshot
                {
                    FilePath              = @"C:\SolidWorks Data\browser\gost\Washer 11371_gost.sldprt",
                    FileNameWithoutExt    = "Washer 11371_gost",
                    Configuration         = "Шайба С.6 ГОСТ 11371-78",
                    Name                  = string.Empty,
                    SectionRaw            = "Стандартные изделия",
                    Quantity              = 2,
                    IsToolbox             = true,
                    FileNameAsProductName = true
                }
            }
        };

        var svc = new AssemblyMergeService();
        var (merged, _) = svc.MergeFlatRows(Array.Empty<SpecificationRow>(), new StampData(), snapshot);

        merged.Should().ContainSingle(r =>
            r.Section == SectionType.StandardProducts &&
            r.Name == "Винт М6х16 ГОСТ 11738-84" &&
            r.Quantity == "2");
        merged.Should().ContainSingle(r =>
            r.Section == SectionType.StandardProducts &&
            r.Name == "Шайба С.6 ГОСТ 11371-78" &&
            r.Quantity == "2");
    }

    [Fact]
    public void SmartMerge_WhenComponentPropertiesAndSectionChangeInSolidWorks_ShouldUpdateAndMoveToNewSection()
    {
        var oldDocRow = SpecificationRow.CreateSectionHeader(SectionType.Parts);
        var oldPartRow = SpecificationRow.CreateComponent(
            SectionType.Parts,
            format: "А4",
            position: "1",
            designation: "АБВГ.001.001",
            name: "Кронштейн старый",
            quantity: "2");
        oldPartRow.CadFilePath = @"C:\CAD\Part1.SLDPRT";
        oldPartRow.CadConfiguration = "00";
        oldPartRow.IsSolidWorksLinked = false; // Проверяем обновление даже при отсутствии флага IsSolidWorksLinked

        var existingRows = new[] { oldDocRow, oldPartRow };

        var updatedSnapshot = new SwAssemblySnapshot
        {
            FilePath = @"C:\CAD\Unit.SLDASM",
            ActiveConfiguration = "00",
            Designation = "АБВГ.001.000",
            Name = "Сборка обновленная",
            Format = "А3",
            Components = new[]
            {
                new SwComponentSnapshot
                {
                    FilePath = @"c:/CAD/Part1.SLDPRT",
                    FileNameWithoutExt = "Part1",
                    Configuration = "01",
                    Format = "А3",
                    Designation = "АБВГ.001.099",
                    Name = "Блок покупной новый",
                    Note = "Прим. обновлено",
                    SectionRaw = "Прочие изделия",
                    Quantity = 4
                }
            }
        };

        var svc = new AssemblyMergeService();
        var stamp = new StampData();
        var (merged, res) = svc.MergeFlatRows(existingRows, stamp, updatedSnapshot);

        res.UpdatedCount.Should().Be(1);
        res.AddedCount.Should().Be(1); // Авто-строка СБ в Документации
        stamp.Designation.Should().Be("АБВГ.001.000");
        stamp.Name.Should().Be("Сборка обновленная");

        var updatedRow = merged.Single(r => r.Kind == RowKind.Component && r.Section != SectionType.Documentation);
        updatedRow.Section.Should().Be(SectionType.OtherProducts);
        updatedRow.Format.Should().Be("А3");
        updatedRow.Designation.Should().Be("АБВГ.001.099");
        updatedRow.Name.Should().Be("Блок покупной новый");
        updatedRow.Note.Should().Be("Прим. обновлено");
        updatedRow.Quantity.Should().Be("4");
        updatedRow.CadConfiguration.Should().Be("01");
        updatedRow.IsSolidWorksLinked.Should().BeTrue();

        var otherIdx = merged.FindIndex(r => r.Kind == RowKind.SectionHeader && r.Section == SectionType.OtherProducts);
        var updatedIdx = merged.IndexOf(updatedRow);
        otherIdx.Should().BeGreaterThanOrEqualTo(0);
        updatedIdx.Should().BeGreaterThan(otherIdx);
    }
}
