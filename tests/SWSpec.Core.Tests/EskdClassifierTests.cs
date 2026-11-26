using FluentAssertions;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using Xunit;

namespace SWSpec.Core.Tests;

public sealed class EskdClassifierTests
{
    private readonly EskdClassifier _classifier = new(
        GroupsConfig.CreateDefault(),
        PropertyMappingConfig.CreateDefault(),
        new MaterialsDatabase());

    [Theory]
    [InlineData("АБВГ.301182.001СБ", "Сборочный чертеж", SectionType.Documentation)]
    [InlineData("АБВГ.301182.001ВО", "Чертеж общего вида", SectionType.Documentation)]
    [InlineData("АБВГ.301182.001Э3", "Схема электрическая принципиальная", SectionType.Documentation)]
    [InlineData("АБВГ.301182.001РЭ", "Руководство по эксплуатации", SectionType.Documentation)]
    public void Classify_ShouldDetectDocumentation_BySuffixAndName(string designation, string name, SectionType expected)
    {
        var item = new ComponentItem
        {
            Designation = designation,
            Name        = name
        };

        var result = _classifier.Classify(item);

        result.Section.Should().Be(expected);
    }

    [Fact]
    public void Classify_ShouldDetectAllEightEskdSections()
    {
        var items = new[]
        {
            new ComponentItem { Designation = "АБВГ.301182.001СБ", Name = "Сборочный чертеж" },
            new ComponentItem { Kind = ComponentKind.Complex, Designation = "АБВГ.100000.001", Name = "Комплекс приводной" },
            new ComponentItem { FilePath = @"C:\CAD\handle.sldasm", Designation = "АБВГ.301182.010", Name = "Рукоятка", Format = "А4" },
            new ComponentItem { FilePath = @"C:\CAD\fork.sldprt", Designation = "АБВГ.713141.001", Name = "Вилка наружная", Format = "А4" },
            new ComponentItem { Name = "Болт М8х25 ГОСТ 7805-70" },
            new ComponentItem { Name = "Разъем РП10-15 ТУ 16-526.011-78" },
            new ComponentItem { Name = "Сталь 45 ГОСТ 1050-88", Unit = "кг" },
            new ComponentItem { Name = "Комплект запасных частей ЗИП" }
        };

        var sections = items.Select(i => _classifier.Classify(i).Section).ToList();

        sections.Should().Equal(
            SectionType.Documentation,
            SectionType.Complexes,
            SectionType.AssemblyUnits,
            SectionType.Parts,
            SectionType.StandardProducts,
            SectionType.OtherProducts,
            SectionType.Materials,
            SectionType.Kits);
    }

    [Fact]
    public void Classify_ShouldAssignBchFormat_WhenPartHasNoDrawing()
    {
        var partNoDrawing = new ComponentItem
        {
            FilePath    = @"C:\CAD\axis.sldprt",
            Designation = "АБВГ.715112.003",
            Name        = "Ось",
            HasDrawing  = false
        };

        var result = _classifier.Classify(partNoDrawing);

        result.Section.Should().Be(SectionType.Parts);
        result.IsWithoutDrawing.Should().BeTrue();
        result.ResolvedFormat.Should().Be("БЧ");
    }

    [Fact]
    public void Classify_ShouldClearFormat_ForStandardOtherAndMaterials()
    {
        var bolt = new ComponentItem
        {
            Name   = "Шайба 8 ГОСТ 11371-78",
            Format = "А4"
        };

        var result = _classifier.Classify(bolt);

        result.Section.Should().Be(SectionType.StandardProducts);
        result.ResolvedFormat.Should().BeEmpty();
    }

    [Fact]
    public void Classify_ShouldRespectExplicitSectionProperty_OverHeuristics()
    {
        var item = new ComponentItem
        {
            FilePath    = @"C:\CAD\special.sldprt",
            Designation = "АБВГ.999999.001",
            Name        = "Нестандартный узел",
            CustomProperties = new Dictionary<string, string>
            {
                ["Раздел"] = "Прочие изделия"
            }
        };

        var result = _classifier.Classify(item);

        result.Section.Should().Be(SectionType.OtherProducts);
    }

    [Fact]
    public void ShouldIncludeInSpecification_ShouldExcludeBomEnvelopeAndSuppressed()
    {
        var normal = new ComponentItem { Name = "Деталь 1" };
        var excluded = new ComponentItem { Name = "Деталь 2", IsExcludedFromBom = true };
        var envelope = new ComponentItem { Name = "Конверт", IsEnvelope = true };
        var suppressed = new ComponentItem { Name = "Погашенная", IsSuppressed = true };

        _classifier.ShouldIncludeInSpecification(normal).Should().BeTrue();
        _classifier.ShouldIncludeInSpecification(excluded).Should().BeFalse();
        _classifier.ShouldIncludeInSpecification(envelope).Should().BeFalse();
        _classifier.ShouldIncludeInSpecification(suppressed).Should().BeFalse();
        _classifier.ShouldIncludeInSpecification(suppressed, includeSuppressed: true).Should().BeTrue();
    }

    [Fact]
    public void ApplyPropertyMappings_ShouldExtractSolidWorksTemplateProperties()
    {
        var item = new ComponentItem
        {
            CustomProperties = new Dictionary<string, string>
            {
                ["Обозначение"]  = "АБВГ.713141.005",
                ["Наименование"] = "Кронштейн опорный",
                ["Формат"]       = "А3",
                ["Материал"]     = "Сталь 45 ГОСТ 1050-88",
                ["Заготовка"]    = "Лист",
                ["Типоразмер"]   = "6 мм",
                ["Переносы"]     = "$1$Кронштейн$2$опорный",
                ["Масса"]        = "1,45 кг",
                ["Раздел"]       = "Детали"
            }
        };

        _classifier.ApplyPropertyMappings(item);

        item.Designation.Should().Be("АБВГ.713141.005");
        item.Name.Should().Be("Кронштейн опорный");
        item.Format.Should().Be("А3");
        item.WrapBreaksRaw.Should().Be("$1$Кронштейн$2$опорный");
        item.ExplicitSection.Should().Be(SectionType.Parts);
        // По схеме swTemplates технологические свойства (Материал, Заготовка, Типоразмер, Масса) в таблицу не переносятся
        item.Material.Should().BeEmpty();
        item.BlankType.Should().BeEmpty();
        item.ProfileSize.Should().BeEmpty();
        item.Mass.Should().BeNull();
    }
}
