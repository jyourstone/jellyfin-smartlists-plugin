using Jellyfin.Plugin.SmartLists.Core.QueryEngine;

namespace Jellyfin.Plugin.SmartLists.Tests.Core.QueryEngine;

/// <summary>
/// Rules on per-user fields ("last played by user X in the last N days / on a weekday", play count,
/// playback status, next unwatched) and on list fields, compiled by <see cref="Engine.CompileRule{T}"/>.
/// Complements EngineOperatorTests, which covers the plain-field operator matrix.
///
/// The relative-date rules read the clock when they run, so their inputs are built relative to now
/// with margins of hours or days - nothing here depends on the time of day, a DST change or a slow
/// machine.
/// </summary>
public class EngineUserRuleTests
{
    private static readonly string Me = Guid.NewGuid().ToString("N");
    private static readonly string Other = Guid.NewGuid().ToString("N");

    private static Func<Operand, bool> Compile(string field, string op, string target, string? userId = null)
        => Engine.CompileRule<Operand>(new Expression(field, op, target) { UserId = userId }, Me);

    private static double Unix(DateTime utc) => new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeSeconds();

    private static Operand PlayedAt(double unixSeconds, string? user = null)
    {
        var operand = new Operand("item");
        operand.LastPlayedDateByUser[user ?? Me] = unixSeconds;
        return operand;
    }

    private static Operand PlayedAgo(TimeSpan ago, string? user = null) => PlayedAt(Unix(DateTime.UtcNow - ago), user);

    private static Operand NeverPlayed() => PlayedAt(-1);

    // ---------------------------------------------------------------------------------------
    // LastPlayedDate: relative dates (NewerThan / OlderThan) per user
    // ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("6:hours", 1, true)]
    [InlineData("6:hours", 12, false)]
    [InlineData("7:days", 24, true)]
    [InlineData("7:days", 30 * 24, false)]
    [InlineData("2:weeks", 3 * 24, true)]
    [InlineData("2:weeks", 30 * 24, false)]
    [InlineData("1:months", 3 * 24, true)]
    [InlineData("1:months", 90 * 24, false)]
    [InlineData("1:years", 30 * 24, true)]
    [InlineData("1:years", 800 * 24, false)]
    [InlineData("7:DAYS", 24, true)] // the unit is case-insensitive
    public void LastPlayedNewerThan_KeepsItemsPlayedInsideTheWindow(string window, int hoursAgo, bool expected)
    {
        Assert.Equal(expected, Compile("LastPlayedDate", "NewerThan", window)(PlayedAgo(TimeSpan.FromHours(hoursAgo))));
    }

    [Theory]
    [InlineData(30 * 24, true)]
    [InlineData(24, false)]
    public void LastPlayedOlderThan_KeepsItemsPlayedBeforeTheWindow(int hoursAgo, bool expected)
    {
        Assert.Equal(expected, Compile("LastPlayedDate", "OlderThan", "7:days")(PlayedAgo(TimeSpan.FromHours(hoursAgo))));
    }

    /// <summary>
    /// "Never played" is stored as -1, which is numerically older than any cutoff. The never-played
    /// guard must stop it from matching "played more than a week ago".
    /// </summary>
    [Theory]
    [InlineData("NewerThan")]
    [InlineData("OlderThan")]
    public void LastPlayedRelative_NeverMatchesANeverPlayedItem(string op)
    {
        Assert.False(Compile("LastPlayedDate", op, "7:days")(NeverPlayed()));
        Assert.False(Compile("LastPlayedDate", op, "7:days")(new Operand("no entry for this user")));
    }

    /// <summary>The rule's own user is read - another user's recent play does not count.</summary>
    [Fact]
    public void LastPlayedNewerThan_ReadsTheRulesUser()
    {
        var operand = PlayedAgo(TimeSpan.FromHours(2), user: Other);
        operand.LastPlayedDateByUser[Me] = Unix(DateTime.UtcNow.AddDays(-60));

        Assert.True(Compile("LastPlayedDate", "NewerThan", "7:days", userId: Other)(operand));
        Assert.False(Compile("LastPlayedDate", "NewerThan", "7:days")(operand));
    }

    [Theory]
    [InlineData("7")]
    [InlineData("seven:days")]
    [InlineData("-1:days")]
    [InlineData("7:fortnights")]
    [InlineData("")]
    public void LastPlayedRelative_RejectsAMalformedWindow(string window)
    {
        Assert.Throws<ArgumentException>(() => Compile("LastPlayedDate", "NewerThan", window));
    }

    // ---------------------------------------------------------------------------------------
    // LastPlayedDate: weekday per user
    // ---------------------------------------------------------------------------------------

    /// <summary>2024-01-16 is a Tuesday (2). The weekday is the UTC one - 23:30 UTC is still Tuesday.</summary>
    [Theory]
    [InlineData(12, "2", true)]
    [InlineData(23, "2", true)]
    [InlineData(23, "3", false)]
    [InlineData(0, "1", false)]
    public void LastPlayedWeekday_IsTheUtcDayOfWeek(int hour, string weekday, bool expected)
    {
        var operand = PlayedAt(Unix(new DateTime(2024, 1, 16, hour, 30, 0, DateTimeKind.Utc)));

        Assert.Equal(expected, Compile("LastPlayedDate", "Weekday", weekday)(operand));
    }

    /// <summary>-1 would read as Wednesday 1969-12-31; never played must match no weekday at all.</summary>
    [Theory]
    [InlineData("0")]
    [InlineData("3")]
    [InlineData("6")]
    public void LastPlayedWeekday_NeverMatchesANeverPlayedItem(string weekday)
    {
        Assert.False(Compile("LastPlayedDate", "Weekday", weekday)(NeverPlayed()));
    }

    [Theory]
    [InlineData("7")]
    [InlineData("-1")]
    [InlineData("Tuesday")]
    [InlineData("")]
    public void LastPlayedWeekday_RejectsAnythingButZeroToSix(string weekday)
    {
        Assert.Throws<ArgumentException>(() => Compile("LastPlayedDate", "Weekday", weekday));
    }

    // ---------------------------------------------------------------------------------------
    // LastPlayedDate: absolute dates and the legacy comparison operators
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// The pre-date-picker operators still compile, comparing against midnight UTC of the target day.
    /// </summary>
    [Theory]
    [InlineData("GreaterThan", 2024, 1, 15, 12, true)]
    [InlineData("GreaterThan", 2024, 1, 14, 23, false)]
    [InlineData("LessThan", 2024, 1, 14, 23, true)]
    [InlineData("LessThanOrEqual", 2024, 1, 15, 0, true)]
    [InlineData("GreaterThanOrEqual", 2024, 1, 15, 0, true)]
    public void LastPlayedLegacyOperators_CompareWithMidnightOfTheTargetDay(string op, int year, int month, int day, int hour, bool expected)
    {
        var operand = PlayedAt(Unix(new DateTime(year, month, day, hour, 0, 0, DateTimeKind.Utc)));

        Assert.Equal(expected, Compile("LastPlayedDate", op, "2024-01-15")(operand));
    }

    [Theory]
    [InlineData("After", "")]
    [InlineData("After", "15/01/2024")]
    [InlineData("Before", "yesterday")]
    [InlineData("Contains", "2024-01-15")]
    public void LastPlayedAbsolute_RejectsABadDateOrOperator(string op, string target)
    {
        Assert.Throws<ArgumentException>(() => Compile("LastPlayedDate", op, target));
    }

    // ---------------------------------------------------------------------------------------
    // Other per-user fields: what they accept and reject
    // ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Equal", "true", true, true)]
    [InlineData("Equal", "true", false, false)]
    [InlineData("NotEqual", "true", false, true)]
    [InlineData("Equal", "false", false, true)]
    public void NextUnwatched_IsAPerUserBoolean(string op, string target, bool stored, bool expected)
    {
        var operand = new Operand("episode");
        operand.NextUnwatchedByUser[Me] = stored;
        operand.NextUnwatchedByUser[Other] = !stored;

        Assert.Equal(expected, Compile("NextUnwatched", op, target)(operand));
    }

    [Fact]
    public void NextUnwatched_DefaultsToFalseForAUserWithoutAnEntry()
    {
        Assert.False(Compile("NextUnwatched", "Equal", "true")(new Operand("movie")));
        Assert.True(Compile("NextUnwatched", "Equal", "false")(new Operand("movie")));
    }

    [Theory]
    [InlineData("PlayCount", "GreaterThan", "")]
    [InlineData("PlayCount", "GreaterThan", "1.5")]
    [InlineData("PlayCount", "Contains", "1")]
    [InlineData("PlaybackStatus", "Contains", "Played")]
    [InlineData("PlaybackStatus", "Equal", " ")]
    [InlineData("Rating", "Contains", "5")]
    [InlineData("NextUnwatched", "GreaterThan", "true")]
    [InlineData("NextUnwatched", "Equal", "yes")]
    public void PerUserField_RejectsATargetOrOperatorItCannotCompare(string field, string op, string target)
    {
        Assert.Throws<ArgumentException>(() => Compile(field, op, target));
    }

    [Fact]
    public void PlaybackStatus_TrimsTheTarget()
    {
        var operand = new Operand("item");
        operand.PlaybackStatusByUser[Me] = "InProgress";

        Assert.True(Compile("PlaybackStatus", "Equal", "  inprogress ")(operand));
        Assert.False(Compile("PlaybackStatus", "NotEqual", "InProgress")(operand));
    }

    // ---------------------------------------------------------------------------------------
    // Plain date fields: legacy operators and rejected input
    // ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("GreaterThan", 12, true)]
    [InlineData("LessThan", 12, false)]
    public void DateField_LegacyOperators_CompareExactTimestamps(string op, int hour, bool expected)
    {
        var operand = new Operand("item") { DateCreated = Unix(new DateTime(2024, 1, 15, hour, 0, 0, DateTimeKind.Utc)) };

        Assert.Equal(expected, Compile("DateCreated", op, "2024-01-15")(operand));
    }

    [Theory]
    [InlineData("Contains", "2024-01-15")]
    [InlineData("After", "")]
    [InlineData("Weekday", "")]
    public void DateField_RejectsAnOperatorOrEmptyTarget(string op, string target)
    {
        Assert.Throws<ArgumentException>(() => Compile("DateCreated", op, target));
    }

    // ---------------------------------------------------------------------------------------
    // List fields
    // ---------------------------------------------------------------------------------------

    /// <summary>Playlists, like Collections, match the base name of a suffixed smart list.</summary>
    [Fact]
    public void PlaylistsEqual_MatchesTheBaseNameOfASuffixedPlaylist()
    {
        var operand = new Operand("track") { Playlists = ["Road Trip [Smart]", "Gym"] };

        Assert.True(Compile("Playlists", "Equal", "road trip")(operand));
        Assert.False(Compile("Playlists", "NotEqual", "Road Trip")(operand));
        Assert.True(Compile("Playlists", "NotEqual", "Sleep")(operand));
    }

    [Fact]
    public void CollectionsNotEqual_IsTrueOnlyWhenNoCollectionMatches()
    {
        var operand = new Operand("movie") { Collections = ["Marvel [Smart]"] };

        Assert.False(Compile("Collections", "NotEqual", "Marvel")(operand));
        Assert.True(Compile("Collections", "NotEqual", "DC")(operand));
        Assert.True(Compile("Collections", "NotEqual", "DC")(new Operand("in none")));
    }

    [Theory]
    [InlineData(new string[0], false)]
    [InlineData(new[] { " " }, false)]
    [InlineData(new[] { "Drama" }, true)]
    public void ListIsNotEmpty_NeedsAtLeastOneRealValue(string[] genres, bool expected)
    {
        Assert.Equal(expected, Compile("Genres", "IsNotEmpty", "")(new Operand("item") { Genres = [.. genres] }));
    }

    [Theory]
    [InlineData("Genres", "GreaterThan")]
    [InlineData("Playlists", "Before")]
    [InlineData("AudioLanguages", "Weekday")]
    public void ListField_RejectsAnOrderingOperator(string field, string op)
    {
        Assert.Throws<ArgumentException>(() => Compile(field, op, "x"));
    }
}
