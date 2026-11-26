using FluentAssertions;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using Xunit;

namespace SWSpec.Core.Tests;

public sealed class SpecificationBuilderIntegrationTests
{
    [Fact]
    public void Build_FullSingleSpecificationPipeline_ShouldClassifySortNumberWrapAndPaginate()
    {
        var components = new List<ComponentItem>
        {
            // Документация
            new() { Designation = "АБВГ.301182.001РЭ", Name = "Руководство по эксплуатации" },
            new() { Designation = "АБВГ.301182.001СБ", Name = "Сборочный чертеж" },

            // Сборочная единица
            new() { FilePath = @"C:\CAD\handle.sldasm", Format = "А4", Designation = "АБВГ.301182.010", Name = "Рукоятка", Quantity = 1 },

            // Детали (включая дубликат для суммирования кол-ва, деталь без чертежа БЧ, исключенный конверт)
            new() { FilePath = @"C:\CAD\fork2.sldprt", Format = "А4", Designation = "АБВГ.713141.002", Name = "Вилка внутренняя", Quantity = 1 },
            new() { FilePath = @"C:\CAD\fork1.sldprt", Format = "А4", Designation = "АБВГ.713141.001", Name = "Вилка наружная", Quantity = 1 },
            new() { FilePath = @"C:\CAD\axis.sldprt", Designation = "АБВГ.715112.003", Name = "Ось", HasDrawing = false, Quantity = 1 },
            new() { FilePath = @"C:\CAD\axis.sldprt", Designation = "АБВГ.715112.003", Name = "Ось", HasDrawing = false, Quantity = 1 },
            new() { FilePath = @"C:\CAD\envelope.sldprt", Designation = "АБВГ.999999.999", Name = "Конверт", IsEnvelope = true, Quantity = 1 },

            // Стандартные изделия
            new() { Name = "Шайба 8 ГОСТ 11371-78", Quantity = 4 },
            new() { Name = "Болт М8х25 ГОСТ 7805-70", Quantity = 2 },
            new() { Name = "Болт М8х25 ГОСТ 7805-70", Quantity = 2 },

            // Материал с единицей измерения
            new() { Name = "Сталь 45 ГОСТ 1050-88", Quantity = 1.2, Unit = "кг" }
        };

        var settings = new AppSettings();
        settings.Pagination.SetReservePositions(SectionType.AssemblyUnits, 0);
        settings.Pagination.SetReservePositions(SectionType.Parts, 0);
        settings.Pagination.SetReservePositions(SectionType.StandardProducts, 0);
        settings.Pagination.SetReservePositions(SectionType.Materials, 0);

        var builder = new SpecificationBuilderService(settings);
        var doc = builder.Build(components, new SpecificationBuildOptions
        {
            Language = "ru-RU",
            Stamp = new StampData
            {
                Designation = "АБВГ.301182.001",
                Name        = "Шарнир"
            }
        });

        // Проверяем порядок разделов: Документация, Сборочные единицы, Детали, Стандартные изделия, Материалы
        doc.GetOrderedNonEmptySections().Select(s => s.SectionType).Should().Equal(
            SectionType.Documentation,
            SectionType.AssemblyUnits,
            SectionType.Parts,
            SectionType.StandardProducts,
            SectionType.Materials);

        // Документация отсортирована (СБ перед РЭ) и не пронумерована
        var docRows = doc.Sections.Single(s => s.SectionType == SectionType.Documentation).Rows
            .Where(r => r.Kind == RowKind.Component)
            .ToList();
        docRows.Select(r => r.Designation).Should().Equal("АБВГ.301182.001СБ", "АБВГ.301182.001РЭ");
        docRows.Should().OnlyContain(r => r.PositionNumber == null);

        // Конверт исключен, Ось объединена (Кол = 2, Формат = БЧ), порядок по обозначению
        var partRows = doc.Sections.Single(s => s.SectionType == SectionType.Parts).Rows;
        partRows.Should().HaveCount(3);
        partRows.Select(r => r.Name).Should().Equal("Вилка наружная", "Вилка внутренняя", "Ось");
        partRows.Select(r => r.PositionNumber).Should().Equal(2, 3, 4);
        partRows[2].Format.Should().Be("БЧ");
        partRows[2].Quantity.Should().Be("2");

        // Болт объединен (2 + 2 = 4) и идет перед Шайбой
        var stdRows = doc.Sections.Single(s => s.SectionType == SectionType.StandardProducts).Rows;
        stdRows.Select(r => r.Name).Should().Equal("Болт М8х25 ГОСТ 7805-70", "Шайба 8 ГОСТ 11371-78");
        stdRows[0].Quantity.Should().Be("4");
        stdRows.Select(r => r.PositionNumber).Should().Equal(5, 6);

        // Материал: масса в графе Примечание ("1.2 кг"), Поз = 7
        var matRows = doc.Sections.Single(s => s.SectionType == SectionType.Materials).Rows;
        matRows.Should().HaveCount(1);
        matRows[0].PositionNumber.Should().Be(7);
        matRows[0].Quantity.Should().BeEmpty();
        matRows[0].Note.Should().Be("1.2 кг");

        // Листы сформированы и пронумерованы
        doc.Pages.Should().HaveCount(1);
        doc.Stamp.TotalSheets.Should().Be(1);
    }

    [Fact]
    public void Build_GroupVariantBPipeline_ShouldProduceNumberedMatrixAndSerializeCleanly()
    {
        var configs = new List<ConfigurationData>
        {
            new() { Name = "00", Suffix = "00", Designation = "АБВГ.301182.001", IsBase = true },
            new() { Name = "01", Suffix = "01", Designation = "АБВГ.301182.001-01", IsBase = false }
        };

        var components = new List<ComponentItem>
        {
            new()
            {
                Kind        = ComponentKind.Part,
                Format      = "А4",
                Designation = "АБВГ.713141.001",
                Name        = "Корпус",
                ConfigurationQuantities = new Dictionary<string, double> { ["00"] = 1, ["01"] = 1 }
            },
            new()
            {
                Kind = ComponentKind.StandardProduct,
                Name = "Винт М6х20 ГОСТ 17473-80",
                ConfigurationQuantities = new Dictionary<string, double> { ["00"] = 4, ["01"] = 6 }
            }
        };

        var builder = new SpecificationBuilderService();
        var doc = builder.Build(components, new SpecificationBuildOptions
        {
            FormType             = SpecificationFormType.GroupVariantB,
            Configurations       = configs,
            ApplySectionReserves = false,
            Stamp                = new StampData { Designation = "АБВГ.301182.001", Name = "Редуктор" }
        });

        doc.FormType.Should().Be(SpecificationFormType.GroupVariantB);
        doc.Configurations.Should().HaveCount(2);

        var screw = doc.Sections.Single(s => s.SectionType == SectionType.StandardProducts).Rows[0];
        screw.PositionNumber.Should().Be(2);
        screw.ConfigurationQuantities["00"].Should().Be("4");
        screw.ConfigurationQuantities["01"].Should().Be("6");

        // Проверяем сериализацию групповой спецификации в .swspec и обратное чтение
        var serializer = new SwSpecFileSerializer();
        var json = serializer.Serialize(doc);
        var restored = serializer.Deserialize(json);

        restored.FormType.Should().Be(SpecificationFormType.GroupVariantB);
        restored.Configurations.Should().HaveCount(2);
        restored.Sections.Single(s => s.SectionType == SectionType.StandardProducts).Rows[0]
            .ConfigurationQuantities["01"].Should().Be("6");
    }
}
