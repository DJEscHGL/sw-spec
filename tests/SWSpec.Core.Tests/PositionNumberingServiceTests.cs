using FluentAssertions;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using Xunit;

namespace SWSpec.Core.Tests;

public sealed class PositionNumberingServiceTests
{
    private readonly PositionNumberingService _numbering = new();

    [Fact]
    public void NumberDocument_ShouldSkipDocumentationAndNumberSequentiallyWithReserves()
    {
        var doc = new SpecificationDocument();

        var docs = doc.GetOrCreateSection(SectionType.Documentation);
        docs.ReservePositions = 3; // Должен игнорироваться для Документации
        docs.Rows.Add(SpecificationRow.CreateComponent(SectionType.Documentation, designation: "АБВГ.001СБ", name: "Сборочный чертеж"));

        var asm = doc.GetOrCreateSection(SectionType.AssemblyUnits);
        asm.ReservePositions = 2;
        asm.Rows.Add(SpecificationRow.CreateComponent(SectionType.AssemblyUnits, designation: "АБВГ.010", name: "Рукоятка"));

        var parts = doc.GetOrCreateSection(SectionType.Parts);
        parts.ReservePositions = 3;
        parts.Rows.Add(SpecificationRow.CreateComponent(SectionType.Parts, designation: "АБВГ.001", name: "Вилка 1"));
        parts.Rows.Add(SpecificationRow.CreateComponent(SectionType.Parts, designation: "АБВГ.002", name: "Вилка 2"));

        var std = doc.GetOrCreateSection(SectionType.StandardProducts);
        std.ReservePositions = 0;
        std.Rows.Add(SpecificationRow.CreateComponent(SectionType.StandardProducts, name: "Болт М8х25 ГОСТ 7805-70"));

        var nextFree = _numbering.NumberDocument(doc);

        docs.Rows[0].PositionNumber.Should().BeNull();
        docs.Rows[0].Position.Should().BeEmpty();

        // Сборочная единица = 1, затем резерв 2 (2, 3) -> Детали начинаются с 4
        asm.Rows[0].PositionNumber.Should().Be(1);
        parts.Rows[0].PositionNumber.Should().Be(4);
        parts.Rows[1].PositionNumber.Should().Be(5);

        // Резерв 3 (6, 7, 8) -> Стандартные начинаются с 9
        std.Rows[0].PositionNumber.Should().Be(9);
        nextFree.Should().Be(10);
    }

    [Fact]
    public void NumberSection_ShouldSupportHashSkipAndPipeJumpDirectives()
    {
        var section = new SpecificationSection(SectionType.Parts);

        var row1 = SpecificationRow.CreateComponent(SectionType.Parts, name: "Деталь 1");
        var rowSkip = SpecificationRow.CreateComponent(SectionType.Parts, name: "Ссылочная деталь");
        rowSkip.PositionDirective = "#";

        var rowJump = SpecificationRow.CreateComponent(SectionType.Parts, name: "Деталь с перескоком");
        rowJump.PositionDirective = "|10";

        var rowAfterJump = SpecificationRow.CreateComponent(SectionType.Parts, name: "Деталь после перескока");

        section.Rows.AddRange(new[] { row1, rowSkip, rowJump, rowAfterJump });

        var next = _numbering.NumberSection(section, startPosition: 1);

        row1.PositionNumber.Should().Be(1);
        rowSkip.PositionNumber.Should().BeNull();
        rowSkip.Position.Should().BeEmpty();
        rowJump.PositionNumber.Should().Be(10);
        rowJump.Position.Should().Be("10");
        rowAfterJump.PositionNumber.Should().Be(11);
        next.Should().Be(12);
    }

    [Fact]
    public void NumberSection_ShouldRespectLockedPositionsAndSharedGroupKey()
    {
        var section = new SpecificationSection(SectionType.Parts);

        var row1 = SpecificationRow.CreateComponent(SectionType.Parts, name: "Ось");
        row1.GroupKey = "PART|AXIS";

        var lockedRow = SpecificationRow.CreateComponent(SectionType.Parts, position: "7", name: "Корпус");
        lockedRow.IsPositionLocked = true;

        var duplicateAxis = SpecificationRow.CreateComponent(SectionType.Parts, name: "Ось");
        duplicateAxis.GroupKey = "PART|AXIS";

        var rowAfter = SpecificationRow.CreateComponent(SectionType.Parts, name: "Крышка");

        section.Rows.AddRange(new[] { row1, lockedRow, duplicateAxis, rowAfter });

        _numbering.NumberSection(section, startPosition: 1);

        row1.PositionNumber.Should().Be(1);
        lockedRow.PositionNumber.Should().Be(7);
        duplicateAxis.PositionNumber.Should().Be(1); // Общий GroupKey -> та же позиция 1
        rowAfter.PositionNumber.Should().Be(8);      // Продолжается после locked 7
    }

    [Fact]
    public void NumberSection_ShouldRespectIsRowLockedAndSkipReservedLockedNumbers()
    {
        var section = new SpecificationSection(SectionType.Parts);

        var row1 = SpecificationRow.CreateComponent(SectionType.Parts, name: "Втулка");
        var row2 = SpecificationRow.CreateComponent(SectionType.Parts, name: "Шайба");
        var lockedAt2 = SpecificationRow.CreateComponent(SectionType.Parts, position: "2", name: "Корпус");
        lockedAt2.IsRowLocked = true;

        section.Rows.AddRange(new[] { row1, row2, lockedAt2 });

        _numbering.NumberSection(section, startPosition: 1);

        row1.PositionNumber.Should().Be(1);
        row2.PositionNumber.Should().Be(3);      // Пропустила занятую замком позицию 2
        lockedAt2.PositionNumber.Should().Be(2); // Осталась на 2
    }
}
