using Jellyfin.Data.Enums;
using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;

namespace Jellyfin.Plugin.SmartLists.Tests.Core.QueryEngine;

/// <summary>
/// Where the people fields get their values: OperandFactory asks the library manager for the item's
/// cast and crew (<c>GetPeople</c>) and sorts each person into the operand list for their kind. A wrong
/// arm in that sort empties a field for every rule that uses it, so every kind the registry offers is
/// checked against a real <see cref="PersonInfo"/>.
/// </summary>
public class PeopleExtractionTests
{
    /// <summary>
    /// Registry people field -> the Jellyfin person kind that should fill it.
    ///
    /// SoundEngineers and Pencilers are deliberately absent: the extraction switch (Factory.cs
    /// CategorizePeople) matches "SoundEngineer" and "Penciler", but Jellyfin's PersonKind names are
    /// Engineer and Penciller, so those two fields are always empty. That is reported as a bug rather
    /// than pinned here.
    /// </summary>
    private static readonly Dictionary<string, PersonKind> KindByField = new()
    {
        ["Actors"] = PersonKind.Actor,
        ["Directors"] = PersonKind.Director,
        ["Composers"] = PersonKind.Composer,
        ["Writers"] = PersonKind.Writer,
        ["GuestStars"] = PersonKind.GuestStar,
        ["Producers"] = PersonKind.Producer,
        ["Conductors"] = PersonKind.Conductor,
        ["Lyricists"] = PersonKind.Lyricist,
        ["Arrangers"] = PersonKind.Arranger,
        ["Mixers"] = PersonKind.Mixer,
        ["Remixers"] = PersonKind.Remixer,
        ["Creators"] = PersonKind.Creator,
        ["PersonArtists"] = PersonKind.Artist,
        ["PersonAlbumArtists"] = PersonKind.AlbumArtist,
        ["Authors"] = PersonKind.Author,
        ["Illustrators"] = PersonKind.Illustrator,
        ["Inkers"] = PersonKind.Inker,
        ["Colorists"] = PersonKind.Colorist,
        ["Letterers"] = PersonKind.Letterer,
        ["CoverArtists"] = PersonKind.CoverArtist,
        ["Editors"] = PersonKind.Editor,
        ["Translators"] = PersonKind.Translator,
    };

    private static readonly string[] KnownUnfilledFields = ["SoundEngineers", "Pencilers"];

    public static TheoryData<string> RoleFields() => [.. KindByField.Keys];

    private static PersonInfo P(string name, PersonKind kind, string? role = null) => new() { Name = name, Type = kind, Role = role };

    private static MediaBrowser.Controller.Entities.Movies.Movie WithPeople(params PersonInfo[] people)
    {
        var movie = TestItems.Mov("People " + Guid.NewGuid().ToString("N"));
        TestLibraryManager.People[movie.Id] = [.. people];
        return movie;
    }

    private static Operand ExtractPeople(BaseItem item, RefreshQueueService.RefreshCache? cache = null)
        => Extraction.Extract(item, ExtractionGroup.People, cache);

    private static IReadOnlyList<string> Field(Operand operand, string field)
        => (IReadOnlyList<string>)typeof(Operand).GetProperty(field)!.GetValue(operand)!;

    [Theory]
    [MemberData(nameof(RoleFields))]
    public void EachPersonKind_LandsInItsOwnList_AndInPeople(string field)
    {
        var name = "Pat " + field;
        var operand = ExtractPeople(WithPeople(P(name, KindByField[field])));

        Assert.Equal([name], Field(operand, field));
        Assert.Equal([name], operand.People);

        foreach (var other in KindByField.Keys.Where(f => f != field))
        {
            Assert.Empty(Field(operand, other));
        }
    }

    /// <summary>
    /// A new people field in the registry must get a row in <see cref="KindByField"/> (or a reason to
    /// be left out), otherwise the theory above silently stops covering it.
    /// </summary>
    [Fact]
    public void EveryRegistryPeopleField_IsCoveredByTheKindTable()
    {
        var covered = KindByField.Keys.Concat(KnownUnfilledFields).Concat(["People", "ActorRoles"]);

        Assert.Equal(
            FieldRegistry.GetPeopleRoleFields().Order(StringComparer.Ordinal),
            covered.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void SamePersonInTwoRoles_IsListedUnderBoth_ButOnceInPeople()
    {
        var operand = ExtractPeople(WithPeople(
            P("Clint Eastwood", PersonKind.Actor, "William Munny"),
            P("Clint Eastwood", PersonKind.Director),
            P("Clint Eastwood", PersonKind.Producer)));

        Assert.Equal(["Clint Eastwood"], operand.Actors);
        Assert.Equal(["Clint Eastwood"], operand.Directors);
        Assert.Equal(["Clint Eastwood"], operand.Producers);
        Assert.Equal(["Clint Eastwood"], operand.People);
    }

    [Fact]
    public void SameActorListedTwice_IsKeptOnce()
    {
        var operand = ExtractPeople(WithPeople(
            P("Keanu Reeves", PersonKind.Actor, "Neo"),
            P("Keanu Reeves", PersonKind.Actor, "Thomas Anderson")));

        Assert.Equal(["Keanu Reeves"], operand.Actors);
        Assert.Equal(["Neo", "Thomas Anderson"], operand.ActorRoles.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Character names come from actors AND guest stars, trimmed, blank ones dropped, deduplicated
    /// regardless of case. A director's Role is not a character and must not leak in.
    /// </summary>
    [Fact]
    public void ActorRoles_TakeTrimmedCharacterNamesFromActorsAndGuestStarsOnly()
    {
        var operand = ExtractPeople(WithPeople(
            P("Keanu Reeves", PersonKind.Actor, "  Neo "),
            P("Somebody Else", PersonKind.Actor, "NEO"),
            P("Gloria Foster", PersonKind.GuestStar, "The Oracle"),
            P("Extra", PersonKind.Actor, "   "),
            P("Lana Wachowski", PersonKind.Director, "Second Unit")));

        Assert.Equal(2, operand.ActorRoles.Count);
        Assert.Contains("Neo", operand.ActorRoles);
        Assert.Contains("The Oracle", operand.ActorRoles);
        Assert.DoesNotContain("Second Unit", operand.ActorRoles);
        Assert.Equal(["Gloria Foster"], operand.GuestStars);
    }

    [Fact]
    public void PeopleWithoutAName_AreSkipped_AndUncategorizedKindsOnlyReachPeople()
    {
        var operand = ExtractPeople(WithPeople(
            P("", PersonKind.Actor),
            P(null!, PersonKind.Director),
            P("Morgan Freeman", PersonKind.Narrator),
            P("Mystery Credit", PersonKind.Unknown)));

        Assert.Equal(["Morgan Freeman", "Mystery Credit"], operand.People.Order(StringComparer.Ordinal));
        Assert.Empty(operand.Actors);
        Assert.Empty(operand.Directors);
        foreach (var field in KindByField.Keys)
        {
            Assert.Empty(Field(operand, field));
        }
    }

    [Fact]
    public void ItemWithNoPeople_HasEveryPeopleListEmpty()
    {
        var operand = ExtractPeople(TestItems.Mov("Nobody credited"));

        Assert.Empty(operand.People);
        Assert.Empty(operand.ActorRoles);
        foreach (var field in KindByField.Keys.Concat(KnownUnfilledFields))
        {
            Assert.Empty(Field(operand, field));
        }
    }

    [Fact]
    public void WithoutThePeopleGroup_NothingIsExtracted()
    {
        var movie = WithPeople(P("Keanu Reeves", PersonKind.Actor, "Neo"));

        var operand = Extraction.Extract(movie, ExtractionGroup.ItemLists);

        Assert.Empty(operand.People);
        Assert.Empty(operand.Actors);
        Assert.Empty(operand.ActorRoles);
    }

    /// <summary>
    /// The first extraction stores the categorized cast in the refresh cache; later extractions in the
    /// same refresh read that copy instead of querying again (a change made meanwhile is not seen), and a
    /// new refresh queries afresh.
    /// </summary>
    [Fact]
    public void SecondExtraction_InTheSameRefresh_ReadsTheCachedCast()
    {
        var movie = WithPeople(P("Keanu Reeves", PersonKind.Actor, "Neo"));
        var cache = new RefreshQueueService.RefreshCache();

        var first = ExtractPeople(movie, cache);
        TestLibraryManager.People[movie.Id] = [P("Hugo Weaving", PersonKind.Actor, "Agent Smith")];
        var second = ExtractPeople(movie, cache);
        var nextRefresh = ExtractPeople(movie);

        Assert.Equal(["Keanu Reeves"], first.Actors);
        Assert.Equal(["Keanu Reeves"], second.Actors);
        Assert.Equal(["Neo"], second.ActorRoles);
        Assert.Equal(["Hugo Weaving"], nextRefresh.Actors);

        // The cached copy is not the operand's own list: a rule pipeline mutating one operand must not
        // change what the next item reads from the cache.
        second.Actors.Add("Mutated");
        Assert.Equal(["Keanu Reeves"], ExtractPeople(movie, cache).Actors);
    }

    [Fact]
    public void PreloadPeopleCache_CategorizesEveryItem_AndKeepsEntriesAlreadyCached()
    {
        var matrix = WithPeople(P("Keanu Reeves", PersonKind.Actor, "Neo"), P("Lana Wachowski", PersonKind.Director));
        var heat = WithPeople(P("Michael Mann", PersonKind.Director));
        var seeded = WithPeople(P("From The Library", PersonKind.Actor));
        var cache = new RefreshQueueService.RefreshCache();
        cache.ItemPeople[seeded.Id] = new RefreshQueueService.CategorizedPeople { AllPeople = ["Seeded"], Actors = ["Seeded"] };

        OperandFactory.PreloadPeopleCache(BaseItem.LibraryManager, [matrix, heat, seeded], cache, null);

        Assert.Equal(["Keanu Reeves"], cache.ItemPeople[matrix.Id].Actors);
        Assert.Equal(["Lana Wachowski"], cache.ItemPeople[matrix.Id].Directors);
        Assert.Equal(["Neo"], cache.ItemPeople[matrix.Id].ActorRoles);
        Assert.Equal(["Michael Mann"], cache.ItemPeople[heat.Id].Directors);
        Assert.Equal(["Seeded"], cache.ItemPeople[seeded.Id].Actors);

        // Extraction afterwards serves the preloaded entry
        Assert.Equal(["Seeded"], ExtractPeople(seeded, cache).Actors);
    }

    /// <summary>End to end: a people rule picks the right film through the real filter.</summary>
    [Theory]
    [InlineData("Directors", "Equal", "lana wachowski")]
    [InlineData("Actors", "Contains", "REEVES")]
    [InlineData("ActorRoles", "Equal", "neo")]
    [InlineData("People", "IsIn", "Nobody;Wachowski")]
    public void PeopleRule_MatchesThroughTheFilter(string field, string op, string value)
    {
        var matrix = WithPeople(P("Keanu Reeves", PersonKind.Actor, "Neo"), P("Lana Wachowski", PersonKind.Director));
        var heat = WithPeople(P("Al Pacino", PersonKind.Actor, "Vincent Hanna"), P("Michael Mann", PersonKind.Director));

        var list = new SmartList(new SmartPlaylistDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "People rule",
            MediaTypes = ["Movie"],
            ExpressionSets = [new() { Expressions = [new Expression(field, op, value)] }],
        });

        var kept = list.FilterPlaylistItems([matrix, heat], BaseItem.LibraryManager, TestItems.User, new RefreshQueueService.RefreshCache());

        Assert.Equal([matrix.Id], kept);
    }
}
