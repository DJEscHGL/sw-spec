using FluentAssertions;
using SWSpec.Core.Configuration;
using SWSpec.Core.Enums;
using SWSpec.Core.Models;
using SWSpec.Core.Services;
using Xunit;

namespace SWSpec.Core.Tests;

public sealed class TextWrappingServiceTests
{
    private readonly TextWrappingService _wrapping = new();

    [Fact]
    public void WrapText_ShortText_ShouldRemainSingleLine()
    {
        var lines = _wrapping.WrapText("Болт М8х25 ГОСТ 7805-70", columnWidthMm: 63.0);

        lines.Should().HaveCount(1);
        lines[0].Should().Be("Болт М8х25 ГОСТ 7805-70");
    }

    [Fact]
    public void WrapText_LongText_ShouldWrapWithoutBreakingWords()
    {
        const string longName = "Кронштейн крепления приводного редуктора усиленный с демпфером";

        var lines = _wrapping.WrapText(longName, columnWidthMm: 63.0, fontHeightMm: 3.5);

        lines.Count.Should().BeGreaterThanOrEqualTo(2);
        string.Join(" ", lines).Should().Be(longName);

        foreach (var line in lines)
        {
            _wrapping.MeasureTextWidthMm(line, 3.5).Should().BeLessThanOrEqualTo(61.5);
        }
    }

    [Fact]
    public void WrapText_ShouldRespectPipeForcedLineBreak()
    {
        var lines = _wrapping.WrapText("Втулка переходная|исп. 2", columnWidthMm: 63.0);

        lines.Should().Equal("Втулка переходная", "исп. 2");
    }

    [Fact]
    public void WrapText_ShouldKeepWordsGluedWithHashNonBreakingMarker()
    {
        // Ширина подобрана так, чтобы "Винт установочный" и "ГОСТ 1477-93" перенеслись целиком,
        // а "ГОСТ#1477-93" НЕ разорвалось между "ГОСТ" и "1477-93"
        var lines = _wrapping.WrapText("Винт установочный М6х16 ГОСТ#1477-93", columnWidthMm: 50.0, fontHeightMm: 3.5);

        lines.Count.Should().BeGreaterThanOrEqualTo(2);
        lines.Should().Contain(line => line.Contains("ГОСТ 1477-93", StringComparison.Ordinal));
        lines.Should().NotContain(line => line.Contains('#'));
    }

    [Fact]
    public void WrapText_DoubleHash_ShouldRenderLiteralHash()
    {
        var lines = _wrapping.WrapText("Покрытие ##12", columnWidthMm: 63.0);

        lines.Should().Equal("Покрытие #12");
    }

    [Fact]
    public void FormatAndParseWrapProperty_ShouldRoundTripSwrDollarSyntax()
    {
        var originalLines = new[]
        {
            "Кронштейн крепления",
            "приводного редуктора",
            "усиленный"
        };

        var encoded = _wrapping.FormatWrapProperty(originalLines);
        encoded.Should().Be("$1$Кронштейн крепления$2$приводного редуктора$3$усиленный");

        var decoded = _wrapping.ParseWrapProperty(encoded);
        decoded.Should().Equal(originalLines);
    }

    [Fact]
    public void ExpandWrappedRows_ShouldKeepPositionAndQuantityOnlyOnFirstRow()
    {
        var rows = new List<SpecificationRow>
        {
            SpecificationRow.CreateComponent(
                section: SectionType.Parts,
                format: "А4",
                position: "5",
                designation: "АБВГ.752311.005",
                name: "Кронштейн крепления приводного редуктора|усиленный с фланцем",
                quantity: "2",
                note: "См. ТТ")
        };

        var expanded = _wrapping.ExpandWrappedRows(rows, BlankDimensionsConfig.CreateDefault());

        expanded.Should().HaveCount(2);

        expanded[0].Kind.Should().Be(RowKind.Component);
        expanded[0].Format.Should().Be("А4");
        expanded[0].Position.Should().Be("5");
        expanded[0].Quantity.Should().Be("2");
        expanded[0].Name.Should().Be("Кронштейн крепления приводного редуктора");

        expanded[1].Kind.Should().Be(RowKind.WrappedContinuation);
        expanded[1].Format.Should().BeEmpty();
        expanded[1].Position.Should().BeEmpty();
        expanded[1].Quantity.Should().BeEmpty();
        expanded[1].Name.Should().Be("усиленный с фланцем");
    }
}
