using Cero.Core.Playback;

namespace Cero.Core.Tests;

public sealed class IsoLanguageValidatorTests
{
    [Fact]
    public void ValidateList_AcceptsEmptyAndValidTwoOrThreeLetterCodes()
    {
        Assert.True(IsoLanguageValidator.ValidateList("").IsValid);
        Assert.True(IsoLanguageValidator.ValidateList("   ").IsValid);

        IsoLanguageValidationResult result = IsoLanguageValidator.ValidateList(" JPN, eng, fre, ko, und ");
        Assert.True(result.IsValid);
        Assert.Equal("jpn,eng,fre,ko,und", result.NormalizedValue);
        Assert.Empty(result.InvalidTokens);
    }

    [Fact]
    public void ValidateList_ReportsInvalidOrMalformedCodes()
    {
        IsoLanguageValidationResult result = IsoLanguageValidator.ValidateList("jpn, xyz, 12, english");
        Assert.False(result.IsValid);
        Assert.Equal("jpn", result.NormalizedValue);
        Assert.Equal(["xyz", "12", "english"], result.InvalidTokens);
    }
}

