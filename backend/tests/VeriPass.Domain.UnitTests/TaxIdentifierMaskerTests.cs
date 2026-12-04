using FluentAssertions;
using VeriPass.Domain.Common;

namespace VeriPass.Domain.UnitTests;

public class TaxIdentifierMaskerTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("   ", "   ")]
    public void MaskPan_NullOrWhitespace_ShouldBePreservedSafely(string? input, string? expected)
    {
        TaxIdentifierMasker.MaskPan(input).Should().Be(expected);
    }

    [Theory]
    [InlineData("A", "*")]
    [InlineData("AB", "**")]
    [InlineData("1234", "****")]
    [InlineData("12345", "1***5")]
    [InlineData("123456", "1****6")]
    [InlineData("AABCU9603R", "AA******3R")]
    [InlineData("  AABCU9603R  ", "AA******3R")]
    [InlineData("LONGMALFORMEDPAN123", "LO***************23")]
    public void MaskPan_VariousLengths_ShouldNeverExposeFullPan(string input, string expected)
    {
        var masked = TaxIdentifierMasker.MaskPan(input);
        masked.Should().Be(expected);
        masked.Should().NotBe(input.Trim());
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("   ", "   ")]
    [InlineData("1234", "****")]
    [InlineData("27AABCU9603R1ZM", "27A****ZM")]
    public void MaskGstin_VariousInputs_ShouldMaskSafely(string? input, string? expected)
    {
        TaxIdentifierMasker.MaskGstin(input).Should().Be(expected);
    }
}

