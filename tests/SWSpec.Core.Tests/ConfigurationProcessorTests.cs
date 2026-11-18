using FluentAssertions;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using Xunit;

namespace SWSpec.Core.Tests;

public sealed class ConfigurationProcessorTests
{
    private readonly ConfigurationProcessor _processor = new();

    private static List<ConfigurationData> CreateThreeExecutions() => new()
    {
        new ConfigurationData { Name = "00", Suffix = "00", Designation = "АБВГ.301182.001", IsBase = true },
        new ConfigurationData { Name = "01", Suffix = "01", Designation = "АБВГ.301182.001-01", IsBase = false },
        new ConfigurationData { Name = "02", Suffix = "02", Designation = "АБВГ.301182.001-02", IsBase = false }
    };

    private static List<ComponentItem> CreateSampleGroupComponents() => new()
    {
        // Постоянный компонент: одинаковое кол-во (1) во всех 3 исполнениях
        new ComponentItem
        {
            Kind        = ComponentKind.Part,
            Format      = "А4",
            Designation = "АБВГ.713141.001",
            Name        = "Корпус базовый",
            ConfigurationQuantities = new Dictionary<string, double>
            {
                ["00"] = 1,
                ["01"] = 1,
                ["02"] = 1
            }
        },
        // Переменный компонент: разное кол-во по исполнениям (2, 4, 0)
        new ComponentItem
        {
            Kind = ComponentKind.StandardProduct,
            Name = "Болт М8х25 ГОСТ 7805-70",
            ConfigurationQuantities = new Dictionary<string, double>
            {
                ["00"] = 2,
                ["01"] = 4,
                ["02"] = 0
            }
        },
        // Компонент только в исполнении -02
        new ComponentItem
        {
            Kind        = ComponentKind.Part,
            Format      = "БЧ",
            HasDrawing  = false,
            Designation = "АБВГ.715112.010",
            Name        = "Проставка удлиненная",
            ConfigurationQuantities = new Dictionary<string, double>
            {
                ["00"] = 0,
                ["01"] = 0,
                ["02"] = 2
            }
        }
    };

    [Fact]
    public void Process_VariantA_ShouldSeparateCommonAndVariableDataPerConfiguration()
    {
        var result = _processor.Process(
            CreateSampleGroupComponents(),
            CreateThreeExecutions(),
            SpecificationFormType.GroupVariantA,
            "АБВГ.301182.001");

        // Постоянные данные: только Корпус базовый
        result.CommonSections[SectionType.Parts].Should().HaveCount(1);
        result.CommonSections[SectionType.Parts][0].Name.Should().Be("Корпус базовый");
        result.CommonSections[SectionType.StandardProducts].Should().BeEmpty();

        // Переменные данные по 3 исполнениям
        result.VariableBlocks.Should().HaveCount(3);

        // Исп. 00: Болт (2)
        result.VariableBlocks[0].HeaderTitle.Should().Be("АБВГ.301182.001");
        result.VariableBlocks[0].Sections[SectionType.StandardProducts].Should().HaveCount(1);
        result.VariableBlocks[0].Sections[SectionType.StandardProducts][0].Quantity.Should().Be("2");
        result.VariableBlocks[0].Sections[SectionType.Parts].Should().BeEmpty();

        // Исп. 01: Болт (4)
        result.VariableBlocks[1].HeaderTitle.Should().Be("АБВГ.301182.001-01");
        result.VariableBlocks[1].Sections[SectionType.StandardProducts][0].Quantity.Should().Be("4");

        // Исп. 02: только Проставка (2), Болт отсутствует
        result.VariableBlocks[2].HeaderTitle.Should().Be("АБВГ.301182.001-02");
        result.VariableBlocks[2].Sections[SectionType.StandardProducts].Should().BeEmpty();
        result.VariableBlocks[2].Sections[SectionType.Parts].Should().HaveCount(1);
        result.VariableBlocks[2].Sections[SectionType.Parts][0].Name.Should().Be("Проставка удлиненная");
        result.VariableBlocks[2].Sections[SectionType.Parts][0].Quantity.Should().Be("2");
    }

    [Fact]
    public void Process_VariantB_ShouldBuildQuantityMatrixWithDashesForAbsentItems()
    {
        var result = _processor.Process(
            CreateSampleGroupComponents(),
            CreateThreeExecutions(),
            SpecificationFormType.GroupVariantB,
            "АБВГ.301182.001");

        result.MatrixSections[SectionType.Parts].Should().HaveCount(2);
        result.MatrixSections[SectionType.StandardProducts].Should().HaveCount(1);

        var boltRow = result.MatrixSections[SectionType.StandardProducts][0];
        boltRow.ConfigurationQuantities["00"].Should().Be("2");
        boltRow.ConfigurationQuantities["01"].Should().Be("4");
        boltRow.ConfigurationQuantities["02"].Should().Be("-");

        var spacerRow = result.MatrixSections[SectionType.Parts].Single(r => r.Name == "Проставка удлиненная");
        spacerRow.ConfigurationQuantities["00"].Should().Be("-");
        spacerRow.ConfigurationQuantities["01"].Should().Be("-");
        spacerRow.ConfigurationQuantities["02"].Should().Be("2");
    }

    [Fact]
    public void Process_VariantB_WithMoreThan10Configurations_ShouldSplitIntoBlocksOf10()
    {
        var configs = Enumerable.Range(0, 14)
            .Select(i => new ConfigurationData
            {
                Name        = i.ToString("D2"),
                Suffix      = i.ToString("D2"),
                Designation = i == 0 ? "АБВГ.001" : $"АБВГ.001-{i:D2}",
                IsBase      = i == 0
            })
            .ToList();

        var components = new List<ComponentItem>
        {
            new() { Kind = ComponentKind.Part, Designation = "АБВГ.002", Name = "Втулка", Quantity = 1 }
        };

        var result = _processor.Process(components, configs, SpecificationFormType.GroupVariantB, "АБВГ.001");

        result.ConfigurationColumnBlocks.Should().HaveCount(2);
        result.ConfigurationColumnBlocks[0].Should().HaveCount(10);
        result.ConfigurationColumnBlocks[1].Should().HaveCount(4);
    }

    [Fact]
    public void Process_VariantVAndVariantG_ShouldApplyCorrectlyToDocument()
    {
        var docV = new SpecificationDocument { Language = "ru-RU" };
        var resV = _processor.Process(CreateSampleGroupComponents(), CreateThreeExecutions(), SpecificationFormType.GroupVariantV, "АБВГ.301182.001");
        _processor.ApplyToDocument(docV, resV);

        docV.FormType.Should().Be(SpecificationFormType.GroupVariantV);
        docV.Sections.Should().Contain(s => s.Title == "Переменные данные для исполнений");

        var docG = new SpecificationDocument { Language = "ru-RU" };
        var resG = _processor.Process(CreateSampleGroupComponents(), CreateThreeExecutions(), SpecificationFormType.GroupVariantG, "АБВГ.301182.001");
        _processor.ApplyToDocument(docG, resG);

        docG.FormType.Should().Be(SpecificationFormType.GroupVariantG);
        docG.Sections.SelectMany(s => s.Rows).Should().Contain(r => r.ConfigurationQuantities.Count == 3);
    }
}
