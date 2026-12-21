using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Entities;

namespace Jellyfin.Plugin.SmartLists.Tests.Core.QueryEngine;

/// <summary>
/// Where the video and audio fields get their values: the item's media streams, read through
/// <c>BaseItem.GetMediaStreams</c> (served here by <see cref="TestMediaSourceManager"/>) and shared
/// between the stream groups through the refresh cache. Each stream fixture carries a trap - the
/// wanted stream is not first, a stream of the wrong type sits in front, values are missing.
/// </summary>
public class StreamExtractionTests
{
    private static MediaStream Video(string? codec = "hevc", int? height = 1080, float? frameRate = 23.976f, string? colorTransfer = null, int? dvProfile = null, string? profile = null)
        => new()
        {
            Type = MediaStreamType.Video,
            Codec = codec,
            Height = height,
            Width = height.HasValue ? height * 16 / 9 : null,
            RealFrameRate = frameRate,
            ColorTransfer = colorTransfer,
            ColorPrimaries = colorTransfer != null ? "bt2020" : null,
            DvProfile = dvProfile,
            DvBlSignalCompatibilityId = dvProfile.HasValue ? 0 : null,
            RpuPresentFlag = dvProfile.HasValue ? 1 : null,
            BlPresentFlag = dvProfile.HasValue ? 1 : null,
            DvVersionMajor = dvProfile.HasValue ? 1 : null,
            Profile = profile,
        };

    private static MediaStream Audio(string? language = null, bool isDefault = false, string? codec = null, int? bitRate = null, int? sampleRate = null, int? bitDepth = null, int? channels = null, string? profile = null)
        => new()
        {
            Type = MediaStreamType.Audio,
            Language = language,
            IsDefault = isDefault,
            Codec = codec,
            BitRate = bitRate,
            SampleRate = sampleRate,
            BitDepth = bitDepth,
            Channels = channels,
            Profile = profile,
        };

    private static MediaStream Subtitle(string? language) => new() { Type = MediaStreamType.Subtitle, Language = language, Codec = "subrip" };

    private static BaseItem MovieWith(params MediaStream[] streams)
    {
        var movie = TestItems.Mov("Streams " + Guid.NewGuid().ToString("N"));
        TestMediaSourceManager.Streams[movie.Id] = [.. streams];
        return movie;
    }

    // ---------------------------------------------------------------------------------------
    // Video quality: codec, profile, range, range type - from the FIRST video stream
    // ---------------------------------------------------------------------------------------

    [Fact]
    public void VideoQuality_ComesFromTheFirstVideoStream_NotAnAudioStreamInFront_NorALaterVideoStream()
    {
        var movie = MovieWith(
            Audio("eng", codec: "truehd"),
            Video("hevc", 2160, colorTransfer: "smpte2084", profile: "Main 10"),
            Video("h264", 1080, profile: "High"));

        var operand = Extraction.Extract(movie, ExtractionGroup.VideoQuality);

        Assert.Equal("HEVC", operand.VideoCodec);
        Assert.Equal("Main 10", operand.VideoProfile);
        Assert.Equal("HDR", operand.VideoRange);
        Assert.Equal("HDR10", operand.VideoRangeType);
    }

    /// <summary>
    /// Range and range type are Jellyfin's own classification of the stream, passed through as text -
    /// what users type into "Video Range Type equals DOVI".
    /// </summary>
    [Theory]
    [InlineData(null, null, "SDR", "SDR")]
    [InlineData("smpte2084", null, "HDR", "HDR10")]
    [InlineData("arib-std-b67", null, "HDR", "HLG")]
    [InlineData(null, 5, "HDR", "DOVI")]
    public void VideoRange_PassesJellyfinsHdrClassificationThrough(string? colorTransfer, int? dvProfile, string range, string rangeType)
    {
        var operand = Extraction.Extract(MovieWith(Video(colorTransfer: colorTransfer, dvProfile: dvProfile)), ExtractionGroup.VideoQuality);

        Assert.Equal(range, operand.VideoRange);
        Assert.Equal(rangeType, operand.VideoRangeType);
    }

    [Fact]
    public void NoStreams_LeavesEveryVideoFieldEmpty()
    {
        var operand = Extraction.Extract(MovieWith(), ExtractionGroup.VideoQuality);

        Assert.Equal(string.Empty, operand.VideoCodec);
        Assert.Equal(string.Empty, operand.VideoProfile);
        Assert.Equal(string.Empty, operand.VideoRange);
        Assert.Equal(string.Empty, operand.VideoRangeType);
        Assert.Equal(string.Empty, operand.Resolution);
        Assert.Null(operand.Framerate);
    }

    /// <summary>
    /// An audio track carries its cover art as a video stream. Video fields are cleared for every item
    /// type that cannot have real video, so a 1080p cover does not make a song match "Resolution 1080p".
    /// </summary>
    [Fact]
    public void AudioTrackWithEmbeddedCoverArt_GetsNoVideoFields()
    {
        var track = TestItems.Track("Album", 1, 1);
        TestMediaSourceManager.Streams[track.Id] = [Audio(codec: "flac"), Video("mjpeg", 1080, frameRate: 90000f)];

        var operand = Extraction.Extract(track, ExtractionGroup.VideoQuality);

        Assert.Equal(string.Empty, operand.Resolution);
        Assert.Equal(string.Empty, operand.VideoCodec);
        Assert.Null(operand.Framerate);
    }

    [Fact]
    public void WithoutTheVideoGroup_VideoFieldsStayEmpty()
    {
        var operand = Extraction.Extract(MovieWith(Video("hevc", 2160)), ExtractionGroup.AudioQuality);

        Assert.Equal(string.Empty, operand.VideoCodec);
        Assert.Equal(string.Empty, operand.Resolution);
        Assert.Null(operand.Framerate);
    }

    // ---------------------------------------------------------------------------------------
    // Resolution: bucketed from the TALLEST video stream
    // ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(480, "480p")]
    [InlineData(481, "720p")]
    [InlineData(720, "720p")]
    [InlineData(804, "1080p")] // a 2.39:1 1080p encode is only 804 lines tall
    [InlineData(1080, "1080p")]
    [InlineData(1440, "1440p")]
    [InlineData(1608, "4K")]
    [InlineData(2160, "4K")]
    [InlineData(4320, "8K")]
    [InlineData(8640, "8K")]
    public void Resolution_BucketsTheVideoHeight(int height, string expected)
    {
        Assert.Equal(expected, Extraction.Extract(MovieWith(Video(height: height)), ExtractionGroup.VideoQuality).Resolution);
    }

    [Fact]
    public void Resolution_UsesTheTallestVideoStream_AndIgnoresStreamsWithoutAHeight()
    {
        var movie = MovieWith(Video(height: 720), Video(height: null), Video(height: 2160), Audio("eng"));

        Assert.Equal("4K", Extraction.Extract(movie, ExtractionGroup.VideoQuality).Resolution);
    }

    // ---------------------------------------------------------------------------------------
    // Framerate: first video stream that has a positive frame rate
    // ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData(23.976f)]
    [InlineData(29.97f)]
    [InlineData(59.94f)]
    [InlineData(25f)]
    public void Framerate_IsTheStreamsRealFrameRate(float frameRate)
    {
        Assert.Equal(frameRate, Extraction.Extract(MovieWith(Video(frameRate: frameRate)), ExtractionGroup.VideoQuality).Framerate);
    }

    [Fact]
    public void Framerate_SkipsVideoStreamsWithAMissingOrZeroRate()
    {
        var movie = MovieWith(Audio("eng"), Video(frameRate: null), Video(frameRate: 0f), Video(frameRate: 50f), Video(frameRate: 24f));

        Assert.Equal(50f, Extraction.Extract(movie, ExtractionGroup.VideoQuality).Framerate);
    }

    // ---------------------------------------------------------------------------------------
    // Audio quality: from the first audio stream that carries any quality value
    // ---------------------------------------------------------------------------------------

    [Fact]
    public void AudioQuality_ComesFromTheFirstAudioStream_ConvertedAndNormalized()
    {
        var movie = MovieWith(
            Video("hevc"),
            Audio("eng", codec: "eac3", bitRate: 640_000, sampleRate: 48_000, bitDepth: 24, channels: 6, profile: "Dolby Digital Plus + Dolby Atmos"),
            Audio("deu", codec: "aac", bitRate: 128_000, sampleRate: 44_100, bitDepth: 16, channels: 2));

        var operand = Extraction.Extract(movie, ExtractionGroup.AudioQuality);

        Assert.Equal(640, operand.AudioBitrate); // bps -> kbps
        Assert.Equal(48_000, operand.AudioSampleRate);
        Assert.Equal(24, operand.AudioBitDepth);
        Assert.Equal("EAC3", operand.AudioCodec); // upper-cased
        Assert.Equal("Dolby Digital Plus + Dolby Atmos", operand.AudioProfile);
        Assert.Equal(6, operand.AudioChannels);
    }

    [Fact]
    public void AudioQuality_SkipsAnAudioStreamWithNoQualityValuesAtAll()
    {
        var movie = MovieWith(Audio("eng"), Audio("eng", codec: "flac", sampleRate: 96_000, bitDepth: 24, channels: 2));

        var operand = Extraction.Extract(movie, ExtractionGroup.AudioQuality);

        Assert.Equal("FLAC", operand.AudioCodec);
        Assert.Equal(96_000, operand.AudioSampleRate);
        Assert.Equal(0, operand.AudioBitrate); // the stream has no bitrate; zero, not the empty stream's
    }

    [Fact]
    public void AudioQuality_NoAudioStream_LeavesZeroesAndEmptyText()
    {
        var operand = Extraction.Extract(MovieWith(Video("hevc"), Subtitle("eng")), ExtractionGroup.AudioQuality);

        Assert.Equal(0, operand.AudioBitrate);
        Assert.Equal(0, operand.AudioSampleRate);
        Assert.Equal(0, operand.AudioBitDepth);
        Assert.Equal(0, operand.AudioChannels);
        Assert.Equal(string.Empty, operand.AudioCodec);
        Assert.Equal(string.Empty, operand.AudioProfile);
    }

    // ---------------------------------------------------------------------------------------
    // Audio and subtitle languages
    // ---------------------------------------------------------------------------------------

    [Fact]
    public void AudioLanguages_CollectEveryAudioTrackOnce_AndDefaultLanguagesSeparately()
    {
        var movie = MovieWith(
            Video("hevc"),
            Audio("eng", isDefault: false),
            Audio("jpn", isDefault: true),
            Audio("eng", isDefault: true), // second English track, this one default
            Audio(null),
            Audio(""),
            Subtitle("fre"));

        var operand = Extraction.Extract(movie, ExtractionGroup.AudioLanguages);

        Assert.Equal(["eng", "jpn"], operand.AudioLanguages);
        Assert.Equal(["jpn", "eng"], operand.DefaultAudioLanguages);
    }

    [Fact]
    public void SubtitleLanguages_ComeFromSubtitleStreamsOnly()
    {
        var movie = MovieWith(Audio("eng"), Subtitle("swe"), Subtitle("fin"), Subtitle("swe"), Subtitle(null));

        var operand = Extraction.Extract(movie, ExtractionGroup.AudioLanguages);

        Assert.Equal(["swe", "fin"], operand.SubtitleLanguages);
        Assert.Equal(["eng"], operand.AudioLanguages);
    }

    [Fact]
    public void AudioLanguages_NoStreams_AreEmpty()
    {
        var operand = Extraction.Extract(MovieWith(), ExtractionGroup.AudioLanguages);

        Assert.Empty(operand.AudioLanguages);
        Assert.Empty(operand.DefaultAudioLanguages);
        Assert.Empty(operand.SubtitleLanguages);
    }

    // ---------------------------------------------------------------------------------------
    // The shared stream cache
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// Every stream group reads through one per-refresh cache entry: once any group has read an item's
    /// streams, the others see that same read for the rest of the refresh.
    /// </summary>
    [Fact]
    public void StreamGroups_ShareOneReadPerItemPerRefresh()
    {
        var movie = MovieWith(Video("hevc", 2160), Audio("eng", codec: "truehd", channels: 8));
        var cache = new RefreshQueueService.RefreshCache();

        var languages = Extraction.Extract(movie, ExtractionGroup.AudioLanguages, cache);
        TestMediaSourceManager.Streams[movie.Id] = [Video("h264", 480), Audio("deu", codec: "aac", channels: 2)];
        var quality = Extraction.Extract(movie, ExtractionGroup.AudioQuality | ExtractionGroup.VideoQuality, cache);
        var nextRefresh = Extraction.Extract(movie, ExtractionGroup.AudioQuality | ExtractionGroup.VideoQuality);

        Assert.Equal(["eng"], languages.AudioLanguages);
        Assert.Equal("TRUEHD", quality.AudioCodec);
        Assert.Equal("4K", quality.Resolution);
        Assert.Equal("HEVC", quality.VideoCodec);
        Assert.Equal("AAC", nextRefresh.AudioCodec);
        Assert.Equal("480p", nextRefresh.Resolution);
    }

    [Fact]
    public void StreamsAlreadyInTheCache_AreUsedWithoutReadingTheItem()
    {
        var movie = TestItems.Mov("Never read");
        var cache = new RefreshQueueService.RefreshCache();
        cache.MediaStreamsCache[movie.Id] = [Audio("ita", isDefault: true, codec: "dts", channels: 6), Subtitle("ita")];

        var operand = Extraction.Extract(movie, ExtractionGroup.AudioLanguages | ExtractionGroup.AudioQuality, cache);

        Assert.Equal(["ita"], operand.AudioLanguages);
        Assert.Equal(["ita"], operand.DefaultAudioLanguages);
        Assert.Equal(["ita"], operand.SubtitleLanguages);
        Assert.Equal("DTS", operand.AudioCodec);
    }

    /// <summary>End to end: a stream rule picks the right item through the real filter.</summary>
    [Theory]
    [InlineData("VideoRangeType", "Equal", "hdr10")]
    [InlineData("Resolution", "GreaterThanOrEqual", "4K")]
    [InlineData("AudioLanguages", "Contains", "JPN")]
    [InlineData("AudioChannels", "GreaterThan", "2")]
    [InlineData("Framerate", "LessThan", "30")]
    public void StreamRule_MatchesThroughTheFilter(string field, string op, string value)
    {
        var uhd = MovieWith(Video("hevc", 2160, frameRate: 23.976f, colorTransfer: "smpte2084"), Audio("jpn", true, "truehd", channels: 8));
        var sd = MovieWith(Video("mpeg2video", 480, frameRate: 59.94f), Audio("eng", true, "ac3", channels: 2));

        var list = new Jellyfin.Plugin.SmartLists.Core.SmartList(new Jellyfin.Plugin.SmartLists.Core.Models.SmartPlaylistDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Stream rule",
            MediaTypes = ["Movie"],
            ExpressionSets = [new() { Expressions = [new Expression(field, op, value)] }],
        });

        var kept = list.FilterPlaylistItems([uhd, sd], BaseItem.LibraryManager, TestItems.User, new RefreshQueueService.RefreshCache());

        Assert.Equal([uhd.Id], kept);
    }
}
