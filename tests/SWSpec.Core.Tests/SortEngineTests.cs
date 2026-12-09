using FluentAssertions;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using Xunit;

namespace SWSpec.Core.Tests;

public sealed class SortEngineTests
{
    private readonly SortEngine _sortEngine = new(
        GroupsConfig.CreateDefault(),
        new MaterialsDatabase());

    [Fact]
    public void CompareNatural_ShouldSortNumbersNumericallyNotLexicographically()
    {
        var list = new List<string>
        {
            "АБВГ.713141.010",
            "АБВГ.713141.002",
            "АБВГ.713141.001",
            "АБВГ.713141.100",
            "АБВГ.713141.020"
        };

        list.Sort(SortEngine.CompareNatural);

        list.Should().Equal(
            "АБВГ.713141.001",
            "АБВГ.713141.002",
            "АБВГ.713141.010",
            "АБВГ.713141.020",
            "АБВГ.713141.100");
    }

    [Fact]
    public void SortSectionRows_Documentation_ShouldFollowEskdDocumentCodeOrder()
    {
        var rows = new List<SpecificationRow>
        {
            SpecificationRow.CreateComponent(SectionType.Documentation, designation: "АБВГ.301182.001РЭ", name: "Руководство по эксплуатации"),
            SpecificationRow.CreateComponent(SectionType.Documentation, designation: "АБВГ.301182.001Э3", name: "Схема электрическая"),
            SpecificationRow.CreateComponent(SectionType.Documentation, designation: "АБВГ.301182.001СБ", name: "Сборочный чертеж"),
            SpecificationRow.CreateComponent(SectionType.Documentation, designation: "АБВГ.301182.001ВО", name: "Чертеж общего вида"),
            SpecificationRow.CreateComponent(SectionType.Documentation, designation: "АБВГ.301182.001ТУ", name: "Технические условия")
        };

        var sorted = _sortEngine.SortSectionRows(SectionType.Documentation, rows);

        sorted.Select(r => r.Designation).Should().Equal(
            "АБВГ.301182.001СБ",
            "АБВГ.301182.001ВО",
            "АБВГ.301182.001Э3",
            "АБВГ.301182.001ТУ",
            "АБВГ.301182.001РЭ");
    }

    [Fact]
    public void SortSectionRows_StandardProducts_ShouldSortByNameStandardAndNaturalSize()
    {
        var rows = new List<SpecificationRow>
        {
            SpecificationRow.CreateComponent(SectionType.StandardProducts, name: "Шайба 8 ГОСТ 11371-78"),
            SpecificationRow.CreateComponent(SectionType.StandardProducts, name: "Болт М10х30 ГОСТ 7805-70"),
            SpecificationRow.CreateComponent(SectionType.StandardProducts, name: "Болт М6х20 ГОСТ 7805-70"),
            SpecificationRow.CreateComponent(SectionType.StandardProducts, name: "Болт М8х25 ГОСТ 7798-70"),
            SpecificationRow.CreateComponent(SectionType.StandardProducts, name: "Болт М8х25 ГОСТ 7805-70"),
            SpecificationRow.CreateComponent(SectionType.StandardProducts, name: "Гайка М8 ГОСТ 5915-70")
        };

        var sorted = _sortEngine.SortSectionRows(SectionType.StandardProducts, rows);

        sorted.Select(r => r.Name).Should().Equal(
            "Болт М8х25 ГОСТ 7798-70",
            "Болт М6х20 ГОСТ 7805-70",
            "Болт М8х25 ГОСТ 7805-70",
            "Болт М10х30 ГОСТ 7805-70",
            "Гайка М8 ГОСТ 5915-70",
            "Шайба 8 ГОСТ 11371-78");
    }

    [Fact]
    public void SortSectionRows_OtherProducts_ShouldSortByGroupsJsonNumberThenName()
    {
        var rows = new List<SpecificationRow>
        {
            SpecificationRow.CreateComponent(SectionType.OtherProducts, name: "Неизвестный датчик давления"),
            SpecificationRow.CreateComponent(SectionType.OtherProducts, name: "Реле электромагнитное РЭС-49"),
            SpecificationRow.CreateComponent(SectionType.OtherProducts, name: "Стекло защитное СЗ-1"),
            SpecificationRow.CreateComponent(SectionType.OtherProducts, name: "Замок врезной ЗВ-2"),
            SpecificationRow.CreateComponent(SectionType.OtherProducts, name: "Разъем ШР20П4ЭГ8")
        };

        var sorted = _sortEngine.SortSectionRows(SectionType.OtherProducts, rows);

        // Группа 1: Стекла, Группа 2: Замки, Группа 3: Электро (Разъем < Реле), Группа 255: Прочие
        sorted.Select(r => r.Name).Should().Equal(
            "Стекло защитное СЗ-1",
            "Замок врезной ЗВ-2",
            "Разъем ШР20П4ЭГ8",
            "Реле электромагнитное РЭС-49",
            "Неизвестный датчик давления");
    }

    [Fact]
    public void SortSectionRows_Materials_ShouldFollowMaterialsDatabaseHierarchy()
    {
        var rows = new List<SpecificationRow>
        {
            SpecificationRow.CreateComponent(SectionType.Materials, name: "Эмаль ПФ-115 ГОСТ 6465-76"),
            SpecificationRow.CreateComponent(SectionType.Materials, name: "Полиамид ПА-6 ГОСТ 10589-87"),
            SpecificationRow.CreateComponent(SectionType.Materials, name: "АМг6 ГОСТ 4784-97"),
            SpecificationRow.CreateComponent(SectionType.Materials, name: "Сталь 45 ГОСТ 1050-88"),
            SpecificationRow.CreateComponent(SectionType.Materials, name: "Сталь 20 ГОСТ 1050-88")
        };

        var sorted = _sortEngine.SortSectionRows(SectionType.Materials, rows);

        sorted.Select(r => r.Name).Should().Equal(
            "Сталь 20 ГОСТ 1050-88",
            "Сталь 45 ГОСТ 1050-88",
            "АМг6 ГОСТ 4784-97",
            "Полиамид ПА-6 ГОСТ 10589-87",
            "Эмаль ПФ-115 ГОСТ 6465-76");
    }

    [Fact]
    public void SortSectionRows_ShouldKeepLockedRowsAtFixedPositionsAndSortUnlockedAroundThem()
    {
        var rowA = SpecificationRow.CreateComponent(SectionType.Parts, position: "1", designation: "АБВГ.003", name: "Деталь 3");
        var rowLocked = SpecificationRow.CreateComponent(SectionType.Parts, position: "2", designation: "АБВГ.999", name: "Фиксированная");
        rowLocked.IsRowLocked = true;
        var rowC = SpecificationRow.CreateComponent(SectionType.Parts, position: "3", designation: "АБВГ.001", name: "Деталь 1");
        var rowD = SpecificationRow.CreateComponent(SectionType.Parts, position: "4", designation: "АБВГ.002", name: "Деталь 2");

        var sorted = _sortEngine.SortSectionRows(SectionType.Parts, new[] { rowA, rowLocked, rowC, rowD });

        sorted.Select(r => r.Designation).Should().Equal(
            "АБВГ.001",
            "АБВГ.999",
            "АБВГ.002",
            "АБВГ.003");
        sorted[1].PositionNumber.Should().Be(2);
    }
}
