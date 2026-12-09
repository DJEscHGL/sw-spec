using FluentAssertions;
using SWSpec.Core.Services;
using Xunit;

namespace SWSpec.Core.Tests;

public sealed class FileNamePropertyParserTests
{
    [Fact]
    public void Parse_ValidDesignationAndName_ShouldSplitOnFirstUnderscore()
    {
        var result = FileNamePropertyParser.Parse(@"D:\CAD\АБВГ.301182.001_Крышка_редуктора.SLDPRT");

        result.Should().NotBeNull();
        result!.BaseDesignation.Should().Be("АБВГ.301182.001");
        result.BaseName.Should().Be("Крышка_редуктора");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ДетальБезПодчеркивания.SLDPRT")]
    [InlineData("_ТолькоИмя.SLDPRT")]
    [InlineData("ТолькоОбозначение_.SLDPRT")]
    public void Parse_InvalidFileName_ShouldReturnNull(string? path)
    {
        FileNamePropertyParser.Parse(path).Should().BeNull();
    }

    [Theory]
    [InlineData("По умолчанию", "АБВГ.001")]
    [InlineData("Default", "АБВГ.001")]
    [InlineData("00", "АБВГ.001")]
    [InlineData("", "АБВГ.001")]
    [InlineData("-01", "АБВГ.001-01")]
    [InlineData("01", "АБВГ.001-01")]
    [InlineData("02", "АБВГ.001-02")]
    public void FormatDesignationForConfiguration_ShouldApplyExpectedRules(string configName, string expected)
    {
        var actual = FileNamePropertyParser.FormatDesignationForConfiguration("АБВГ.001", configName);

        actual.Should().Be(expected);
    }
}
