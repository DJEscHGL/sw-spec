using FluentAssertions;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using Xunit;

namespace SWSpec.Core.Tests;

public sealed class PaginationEngineTests
{
    [Fact]
    public void Paginate_ShouldRespect26RowsOnSheet1And30RowsOnSubsequentSheets()
    {
        var doc = new SpecificationDocument
        {
            Stamp = new StampData
            {
                Designation = "АБВГ.301182.001",
                Name        = "Шарнир"
            }
        };

        var parts = doc.GetOrCreateSection(SectionType.Parts);
        parts.EmptyLinesAfterHeader = 1;
        parts.ReservePositions = 0;

        for (var i = 1; i <= 60; i++)
        {
            parts.Rows.Add(SpecificationRow.CreateComponent(
                SectionType.Parts,
                format: "А4",
                position: i.ToString(),
                designation: $"АБВГ.713141.{i:D3}",
                name: $"Деталь {i}",
                quantity: "1"));
        }

        var engine = new PaginationEngine(new PaginationSettings
        {
            MaxLinesFirstPage       = 26,
            MaxLinesSubsequentPages = 30
        });

        var pages = engine.Paginate(doc);

        // Заголовок (1) + пустая (1) + 60 деталей = 62 строки -> Лист 1 (26) + Лист 2 (30) + Лист 3 (6)
        pages.Should().HaveCount(3);
        pages[0].IsFirstSheet.Should().BeTrue();
        pages[0].MaxRows.Should().Be(26);
        pages[0].Rows.Should().HaveCount(26);
        pages[0].Stamp.SheetNumber.Should().Be(1);
        pages[0].Stamp.TotalSheets.Should().Be(3);

        pages[1].IsFirstSheet.Should().BeFalse();
        pages[1].MaxRows.Should().Be(30);
        pages[1].Rows.Should().HaveCount(30);
        pages[1].Stamp.SheetNumber.Should().Be(2);
        pages[1].Stamp.TotalSheets.Should().Be(3);

        pages[2].Rows.Should().HaveCount(6);
        pages[2].Stamp.SheetNumber.Should().Be(3);
        pages[2].Stamp.TotalSheets.Should().Be(3);
    }

    [Fact]
    public void Paginate_ShouldPreventOrphanSectionHeaderAtBottomOfSheet()
    {
        var doc = new SpecificationDocument();

        // Заполняем 24 строки на 1-м листе (1 заголовок + 1 пустая + 22 детали = 24 строки, осталось 2 свободные)
        var parts = doc.GetOrCreateSection(SectionType.Parts);
        parts.EmptyLinesAfterHeader = 1;
        parts.ReservePositions = 0;
        for (var i = 1; i <= 22; i++)
        {
            parts.Rows.Add(SpecificationRow.CreateComponent(SectionType.Parts, name: $"Деталь {i}", quantity: "1"));
        }

        // Следующий раздел требует 1 (пустая между) + 1 (заголовок) + 1 (пустая после) + 1 (строка) -> не поместится на Лист 1!
        var std = doc.GetOrCreateSection(SectionType.StandardProducts);
        std.EmptyLinesAfterHeader = 1;
        std.ReservePositions = 0;
        std.Rows.Add(SpecificationRow.CreateComponent(SectionType.StandardProducts, name: "Болт М8х25 ГОСТ 7805-70", quantity: "4"));

        var engine = new PaginationEngine(new PaginationSettings
        {
            MaxLinesFirstPage       = 26,
            MaxLinesSubsequentPages = 30,
            EmptyLinesBetweenSections = 1
        });

        var pages = engine.Paginate(doc);

        pages.Should().HaveCount(2);
        pages[0].Rows.Last().Kind.Should().NotBe(RowKind.SectionHeader);
        pages[1].Rows.First().Kind.Should().Be(RowKind.SectionHeader);
        pages[1].Rows.First().Section.Should().Be(SectionType.StandardProducts);
    }

    [Fact]
    public void Paginate_ShouldKeepWrappedComponentAndContinuationTogetherOnSameSheet()
    {
        var doc = new SpecificationDocument();
        var parts = doc.GetOrCreateSection(SectionType.Parts);
        parts.EmptyLinesAfterHeader = 1;
        parts.ReservePositions = 0;

        // 1 заголовок + 1 пустая + 23 одиночные детали = 25 строк (осталась 1 свободная строка на Листе 1)
        for (var i = 1; i <= 23; i++)
        {
            parts.Rows.Add(SpecificationRow.CreateComponent(SectionType.Parts, name: $"Деталь {i}", quantity: "1"));
        }

        // 24-я деталь занимает 2 строки (основная + перенос) -> обе должны переехать на Лист 2!
        parts.Rows.Add(SpecificationRow.CreateComponent(SectionType.Parts, name: "Кронштейн крепления", quantity: "1"));
        parts.Rows.Add(SpecificationRow.CreateContinuation(SectionType.Parts, name: "усиленный с фланцем"));

        var engine = new PaginationEngine(new PaginationSettings
        {
            MaxLinesFirstPage       = 26,
            MaxLinesSubsequentPages = 30
        });

        var pages = engine.Paginate(doc);

        pages.Should().HaveCount(2);
        pages[0].Rows.Should().HaveCount(25);
        pages[1].Rows.Should().HaveCount(2);
        pages[1].Rows[0].Kind.Should().Be(RowKind.Component);
        pages[1].Rows[0].Name.Should().Be("Кронштейн крепления");
        pages[1].Rows[1].Kind.Should().Be(RowKind.WrappedContinuation);
        pages[1].Rows[1].Name.Should().Be("усиленный с фланцем");
    }

    [Fact]
    public void Paginate_ShouldInsertReserveRowsAtEndOfSection()
    {
        var doc = new SpecificationDocument();
        var parts = doc.GetOrCreateSection(SectionType.Parts);
        parts.ReservePositions = 3;
        parts.Rows.Add(SpecificationRow.CreateComponent(SectionType.Parts, name: "Ось", quantity: "2"));

        var engine = new PaginationEngine();
        var pages = engine.Paginate(doc);

        pages.Should().HaveCount(1);
        pages[0].Rows.Count(r => r.Kind == RowKind.Reserve).Should().Be(3);
    }
}
