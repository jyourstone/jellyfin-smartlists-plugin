using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.SmartLists.Tests.Core;

public class AvailableAudioFormatTests
{
    private static MediaStream Audio(string codec, string? profile = null) =>
        new() { Type = MediaStreamType.Audio, Codec = codec, Profile = profile };

    private static Guid[] Filter(BaseItem movie, bool matchAlternateVersions, string field, string op, string value)
    {
        var list = new SmartList(new SmartCollectionDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Audio Showcase",
            MediaTypes = ["Movie"],
            MatchAlternateVersions = matchAlternateVersions,
            ExpressionSets = [new() { Expressions = [new Expression(field, op, value)] }],
        });

        return [.. list.FilterPlaylistItems([movie], BaseItem.LibraryManager, TestItems.User, new RefreshQueueService.RefreshCache())];
    }

    [Theory]
    [InlineData("AvailableAudioCodecs", "Equal", "truehd")]
    [InlineData("AvailableAudioProfiles", "Contains", "Atmos")]
    public void MatchesAudioFormatOnSecondTrack(string field, string op, string value)
    {
        var movie = TestItems.Mov("Two audio tracks");
        TestMediaSourceManager.Streams[movie.Id] = [Audio("aac", "LC"), Audio("truehd", "Dolby TrueHD + Dolby Atmos")];
        var stereo = TestItems.Mov("Stereo");
        TestMediaSourceManager.Streams[stereo.Id] = [Audio("aac", "LC")];

        Assert.Equal([movie.Id], Filter(movie, false, field, op, value));
        Assert.Empty(Filter(stereo, false, field, op, value));
    }

    [Theory]
    [InlineData("AudioCodec", "Equal", "truehd")]
    [InlineData("AudioProfile", "Contains", "Atmos")]
    [InlineData("AvailableAudioProfiles", "NotContains", "Atmos")]
    public void FirstTrackRulesKeepTheirBehaviorAndNegativeRulesCheckEveryTrack(string field, string op, string value)
    {
        var movie = TestItems.Mov("Two audio tracks");
        TestMediaSourceManager.Streams[movie.Id] = [Audio("aac", "LC"), Audio("truehd", "Dolby TrueHD + Dolby Atmos")];

        Assert.Empty(Filter(movie, false, field, op, value));
    }

    [Fact]
    public void ChecksTheAlternateVersionsOwnAudioTracks()
    {
        var primary = TestItems.Mov("Primary");
        var alternate = TestItems.Mov("Alternate");
        TestLibraryManager.Items[alternate.Id] = alternate;
        TestLibraryManager.LocalAlternateVersionIds[primary.Id] = [alternate.Id];
        TestMediaSourceManager.Streams[primary.Id] = [Audio("aac", "LC")];
        TestMediaSourceManager.Streams[alternate.Id] = [Audio("aac", "LC"), Audio("dts", "DTS-HD MA + DTS:X")];

        Assert.Empty(Filter(primary, false, "AvailableAudioProfiles", "Contains", "DTS:X"));
        Assert.Equal([primary.Id], Filter(primary, true, "AvailableAudioProfiles", "Contains", "DTS:X"));
    }
}
