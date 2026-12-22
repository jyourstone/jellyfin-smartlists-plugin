using Jellyfin.Plugin.SmartLists.Utilities;

namespace Jellyfin.Plugin.SmartLists.Tests.Utilities;

/// <summary>
/// The Jellyfin name of a list is its name with the configured prefix and suffix; rules that name a collection or
/// playlist match on the name with those stripped again. The settings are passed in here; the configuration-reading
/// overloads fall back to no prefix and the "[Smart]" suffix, since <c>Plugin.Instance</c> is null in tests.
/// </summary>
public class NameFormatterTests
{
    [Theory]
    [InlineData("Rock", "", "[Smart]", "Rock [Smart]")]
    [InlineData("Rock", "My", "", "My Rock")]
    [InlineData("Rock", "My", "[Smart]", "My Rock [Smart]")]
    [InlineData("Rock", "", "", "Rock")]
    [InlineData("Rock", null, null, "Rock")]
    [InlineData("", "", "[Smart]", "[Smart]")]
    [InlineData(null, "", "[Smart]", "[Smart]")]
    [InlineData("  Rock  ", "", "", "Rock")]
    public void Format_AddsPrefixAndSuffixWithSpaces_AndTrims(string? name, string? prefix, string? suffix, string expected)
    {
        Assert.Equal(expected, NameFormatter.FormatPlaylistNameWithSettings(name!, prefix!, suffix!));
    }

    [Fact]
    public void Format_WithoutConfiguration_UsesTheDefaultSuffix()
    {
        Assert.Equal("Rock [Smart]", NameFormatter.FormatPlaylistName("Rock"));
    }

    [Theory]
    [InlineData("My Rock [Smart]", "Rock")]
    [InlineData("my rock [SMART]", "rock")]
    [InlineData("My Rock[Smart]", "Rock")]
    [InlineData("Rock [Smart]", "Rock")]
    [InlineData("My Rock", "Rock")]
    [InlineData("Rock", "Rock")]
    public void Strip_RemovesPrefixAndSuffix_IgnoringCase(string formatted, string expected)
    {
        Assert.Equal(expected, NameFormatter.StripPrefixAndSuffixWithSettings(formatted, "My", "[Smart]"));
    }

    /// <summary>Only one suffix and one prefix come off, so a name that itself ends in the suffix survives a round trip.</summary>
    [Fact]
    public void Strip_RemovesOneOccurrenceOnly()
    {
        var formatted = NameFormatter.FormatPlaylistNameWithSettings("Best of [Smart]", "My", "[Smart]");

        Assert.Equal("My Best of [Smart] [Smart]", formatted);
        Assert.Equal("Best of [Smart]", NameFormatter.StripPrefixAndSuffixWithSettings(formatted, "My", "[Smart]"));
    }

    [Theory]
    [InlineData("Rock")]
    [InlineData("Mystery Movies")]
    [InlineData("80s [Live]")]
    [InlineData("")]
    public void Strip_UndoesFormat(string name)
    {
        var formatted = NameFormatter.FormatPlaylistNameWithSettings(name, "My", "[Smart]");

        Assert.Equal(name, NameFormatter.StripPrefixAndSuffixWithSettings(formatted, "My", "[Smart]"));
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    public void Strip_NoName_IsEmpty(string? formatted, string expected)
    {
        Assert.Equal(expected, NameFormatter.StripPrefixAndSuffixWithSettings(formatted!, "My", "[Smart]"));
    }

    [Fact]
    public void Strip_WithoutPrefixOrSuffix_OnlyTrims()
    {
        Assert.Equal("Rock [Smart]", NameFormatter.StripPrefixAndSuffixWithSettings(" Rock [Smart] ", "", ""));
        Assert.Equal("Rock [Smart]", NameFormatter.StripPrefixAndSuffixWithSettings("Rock [Smart]", null!, null!));
    }

    [Fact]
    public void Strip_WithoutConfiguration_RemovesTheDefaultSuffix()
    {
        Assert.Equal("Rock", NameFormatter.StripPrefixAndSuffix("Rock [Smart]"));
        Assert.Equal("Rock", NameFormatter.StripPrefixAndSuffix("Rock"));
    }
}
