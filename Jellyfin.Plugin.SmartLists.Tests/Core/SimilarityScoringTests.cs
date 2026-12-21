using Jellyfin.Data.Enums;
using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Model.Entities;
using Expression = Jellyfin.Plugin.SmartLists.Core.QueryEngine.Expression;
using MediaTypeConstants = Jellyfin.Plugin.SmartLists.Core.Constants.MediaTypes;
using Movie = MediaBrowser.Controller.Entities.Movies.Movie;

namespace Jellyfin.Plugin.SmartLists.Tests.Core;

/// <summary>
/// How Similar To scores an item against its references, and how the score ranks the list - the
/// per-rule-block plumbing is covered by <see cref="SimilarToGroupMappingTests"/>. Pinned here:
///
/// - Only the selected comparison fields count (default Genre + Tags). Every value an item shares with
///   the references adds the number of references holding it, so a value all references share weighs
///   more than one only a single reference has.
/// - The cut: one comparison field needs one match; two or more need two matches in total; and when
///   Genre is a comparison field, at least one of the matches must be a genre.
/// - Field-specific rules: Production Year matches within two years, Parental Rating exactly, Name
///   exactly or by containment (3+ characters), people through the library's person records.
/// - References resolve by Equal, Contains, Is In and regex on the name; a negative operator resolves
///   none (it would make most of the library a reference), so its block matches nothing.
/// - The Similarity sort ranks by score, ties broken by name, in either direction.
///
/// Candidates are named so that name order disagrees with score order. Assertions leave the reference
/// items themselves out: whether a reference belongs in its own "similar to" list is not decided here.
/// </summary>
public class SimilarityScoringTests
{
    private static SmartList SimilarList(
        string reference,
        string op = "Equal",
        List<string>? fields = null,
        string? orderName = null,
        ExpressionSet? extraSet = null)
        => new(new SmartPlaylistDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Similarity Test List",
            MediaTypes = [MediaTypeConstants.Movie],
            ExpressionSets =
            [
                new ExpressionSet { Expressions = [new Expression("SimilarTo", op, reference)] },
                .. extraSet == null ? Array.Empty<ExpressionSet>() : [extraSet],
            ],
            SimilarityComparisonFields = fields,
            Order = orderName == null ? null : new OrderDto { Name = orderName },
        });

    private static Guid[] Filter(SmartList list, params BaseItem[] pool)
        => [.. list.FilterPlaylistItems(pool, BaseItem.LibraryManager, TestItems.User, new RefreshQueueService.RefreshCache())];

    /// <summary>The result without the given reference items, in result order.</summary>
    private static Guid[] Without(Guid[] result, params BaseItem[] references)
        => [.. result.Where(id => references.All(r => r.Id != id))];

    private static Movie Film(string name, string[]? genres = null, string[]? tags = null, string[]? studios = null)
    {
        var movie = TestItems.Mov(name, genres: genres ?? [], studios: studios);
        movie.Tags = tags ?? [];
        return movie;
    }

    /// <summary>Registers the item's people with the library manager, the way both sides read them.</summary>
    private static void SetPeople(BaseItem item, PersonKind kind, params (string Name, string? Role)[] people)
        => TestLibraryManager.People[item.Id] = [.. people.Select(p => new PersonInfo { Name = p.Name, Role = p.Role, Type = kind, ItemId = item.Id })];

    // ---------------------------------------------------------------------------------------
    // Ranking and the cut, through the pipeline
    // ---------------------------------------------------------------------------------------

    [Fact]
    public void SharedGenresAndTags_RankByHowMuchIsShared()
    {
        // Default fields are Genre + Tags, so two matches are needed and one must be a genre.
        var reference = Film("Reference", genres: ["Action", "Sci-Fi"], tags: ["alien", "space"]);
        var strong = Film("Zulu Strong", genres: ["Action", "Sci-Fi"], tags: ["alien"]);   // 3 matches
        var medium = Film("Alpha Medium", genres: ["Action"], tags: ["alien"]);            // 2 matches
        var weak = Film("Weak", genres: ["Action"]);                                         // 1 match: below the cut
        var tagsOnly = Film("Tags Only", genres: ["Drama"], tags: ["alien", "space"]);     // 2 matches, no genre

        var result = Filter(SimilarList("Reference"), weak, tagsOnly, medium, strong, reference);

        Assert.Equal([strong.Id, medium.Id], Without(result, reference));
    }

    [Fact]
    public void SimilarityAscending_PutsTheLeastSimilarFirst()
    {
        var reference = Film("Reference", genres: ["Action", "Sci-Fi"], tags: ["alien", "space"]);
        var strong = Film("Alpha Strong", genres: ["Action", "Sci-Fi"], tags: ["alien"]);
        var medium = Film("Zulu Medium", genres: ["Action"], tags: ["alien"]);

        var result = Filter(SimilarList("Reference", orderName: "Similarity Ascending"), strong, reference, medium);

        Assert.Equal([medium.Id, strong.Id], Without(result, reference));
    }

    [Fact]
    public void ComparisonFields_DecideWhatCounts()
    {
        // Studios alone: the studio match passes on one match, the genre twin shares nothing that counts.
        var reference = Film("Reference", genres: ["Action"], studios: ["Carolco"]);
        var studioMatch = Film("Studio Match", genres: ["Drama"], studios: ["Carolco"]);
        var genreTwin = Film("Genre Twin", genres: ["Action"], studios: ["Fox"]);

        var result = Filter(SimilarList("Reference", fields: ["Studios"]), genreTwin, studioMatch, reference);

        Assert.Equal([studioMatch.Id], Without(result, reference));
    }

    [Fact]
    public void SeveralReferences_WeighAValueByHowManyReferencesHoldIt()
    {
        // Sci-Fi is on both references (weight 2), Action on one (weight 1). Zulu shares only Sci-Fi
        // and still outranks Alpha, which shares only Action.
        var predator = Film("Predator", genres: ["Action", "Sci-Fi"]);
        var alien = Film("Alien", genres: ["Horror", "Sci-Fi"]);
        var zulu = Film("Zulu", genres: ["Sci-Fi"]);
        var alpha = Film("Alpha", genres: ["Action"]);
        var mike = Film("Mike", genres: ["Drama"]);

        var result = Filter(SimilarList("Predator;Alien", op: "IsIn", fields: ["Genre"]), alpha, mike, zulu, predator, alien);

        Assert.Equal([zulu.Id, alpha.Id], Without(result, predator, alien));
    }

    [Fact]
    public void TwoComparisonFields_NeedTwoMatchesInTotal()
    {
        // Without Genre there is no genre requirement: two matches from one field are enough, one is not.
        var reference = Film("Reference", tags: ["alien", "space"], studios: ["Carolco"]);
        var oneTag = Film("One Tag", tags: ["alien"]);
        var tagAndStudio = Film("Tag And Studio", tags: ["alien"], studios: ["Carolco"]);
        var twoTags = Film("Two Tags", tags: ["alien", "space"]);

        var result = Filter(SimilarList("Reference", fields: ["Tags", "Studios"]), oneTag, tagAndStudio, twoTags, reference);

        Assert.Equal([tagAndStudio.Id, twoTags.Id], Without(result, reference));
    }

    // ---------------------------------------------------------------------------------------
    // Field-specific matching
    // ---------------------------------------------------------------------------------------

    [Fact]
    public void ProductionYear_MatchesWithinTwoYears()
    {
        var reference = Film("Reference");
        reference.ProductionYear = 1984;
        var films = new Dictionary<int, Movie>();
        foreach (var year in new[] { 1981, 1982, 1986, 1987 })
        {
            films[year] = Film("Film " + year);
            films[year].ProductionYear = year;
        }

        var undated = Film("Undated");

        var result = Filter(SimilarList("Reference", fields: ["Production Year"]), [.. films.Values, undated, reference]);

        Assert.Equal([films[1982].Id, films[1986].Id], Without(result, reference));
    }

    [Fact]
    public void ParentalRating_MatchesExactlyIgnoringCase()
    {
        var reference = Film("Reference");
        reference.OfficialRating = "R";
        var sameRating = Film("Same Rating");
        sameRating.OfficialRating = "r";
        var otherRating = Film("Other Rating");
        otherRating.OfficialRating = "PG-13";
        var unrated = Film("Unrated");

        var result = Filter(SimilarList("Reference", fields: ["Parental Rating"]), otherRating, unrated, sameRating, reference);

        Assert.Equal([sameRating.Id], Without(result, reference));
    }

    [Fact]
    public void Name_MatchesByContainmentEitherWay_FromThreeCharacters()
    {
        // "Predator 2" contains the reference name, the reference contains "Pred"; "Pr" is too short
        // to count as a partial match and "Rocky" shares nothing. Both partials score 1: name order.
        var reference = Film("Predator");
        var sequel = Film("Predator 2");
        var prefix = Film("Pred");
        var tooShort = Film("Pr");
        var unrelated = Film("Rocky");

        var result = Filter(SimilarList("Predator", fields: ["Name"]), unrelated, tooShort, sequel, prefix, reference);

        Assert.Equal([prefix.Id, sequel.Id], Without(result, reference));
    }

    [Theory]
    [InlineData("Actors", PersonKind.Actor)]
    [InlineData("Directors", PersonKind.Director)]
    [InlineData("Writers", PersonKind.Writer)]
    [InlineData("Producers", PersonKind.Producer)]
    public void People_ScoreByTheSharedPersonsOfThatRole(string field, PersonKind kind)
    {
        // The second person on "Alpha One" has the right name but the wrong role, so it must not count.
        var otherKind = kind == PersonKind.Actor ? PersonKind.Director : PersonKind.Actor;
        var reference = Film("Reference");
        var both = Film("Zulu Both");
        var one = Film("Alpha One");
        var none = Film("None");
        SetPeople(reference, kind, ("Arnold", null), ("Carl", null));
        SetPeople(both, kind, ("Arnold", null), ("Carl", null));
        TestLibraryManager.People[one.Id] =
        [
            new PersonInfo { Name = "Arnold", Type = kind, ItemId = one.Id },
            new PersonInfo { Name = "Carl", Type = otherKind, ItemId = one.Id },
        ];
        SetPeople(none, kind, ("Sly", null));

        var result = Filter(SimilarList("Reference", fields: [field]), none, one, both, reference);

        Assert.Equal([both.Id, one.Id], Without(result, reference));
    }

    [Fact]
    public void ActorRoles_MatchTheCharacterNotTheActor()
    {
        // A recast character still matches; the same actor in another role does not.
        var reference = Film("Reference");
        var recast = Film("Recast");
        var sameActor = Film("Same Actor");
        SetPeople(reference, PersonKind.Actor, ("Arnold", "Dutch"));
        SetPeople(recast, PersonKind.Actor, ("Someone Else", "Dutch"));
        SetPeople(sameActor, PersonKind.Actor, ("Arnold", "Harry"));

        var result = Filter(SimilarList("Reference", fields: ["ActorRoles"]), sameActor, recast, reference);

        Assert.Equal([recast.Id], Without(result, reference));
    }

    [Fact]
    public void AudioLanguages_MatchTheLanguagesOfTheAudioStreams()
    {
        // Read from the media streams on both sides; a subtitle track in the right language does not count.
        static MediaStream Stream(MediaStreamType type, string language) => new() { Type = type, Language = language };
        var reference = Film("Reference");
        var dubbed = Film("Dubbed");
        var subtitled = Film("Subtitled");
        TestMediaSourceManager.Streams[reference.Id] = [Stream(MediaStreamType.Audio, "eng"), Stream(MediaStreamType.Audio, "jpn")];
        TestMediaSourceManager.Streams[dubbed.Id] = [Stream(MediaStreamType.Audio, "jpn")];
        TestMediaSourceManager.Streams[subtitled.Id] = [Stream(MediaStreamType.Audio, "fre"), Stream(MediaStreamType.Subtitle, "eng")];

        var result = Filter(SimilarList("Reference", fields: ["Audio Languages"]), subtitled, dubbed, reference);

        Assert.Equal([dubbed.Id], Without(result, reference));
    }

    // ---------------------------------------------------------------------------------------
    // Resolving the references
    // ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Equal", "predator")]
    [InlineData("Contains", "EDAT")]
    [InlineData("IsIn", "Nothing Here; preda")]
    [InlineData("MatchRegex", "^Pred.*r$")]
    public void EveryPositiveOperator_ResolvesTheReference(string op, string value)
    {
        // Without a resolved reference the block matches nothing, so Commando's presence proves the
        // lookup found Predator.
        var predator = Film("Predator", genres: ["Action", "Sci-Fi"], tags: ["jungle"]);
        var commando = Film("Commando", genres: ["Action", "Sci-Fi"], tags: ["jungle"]);
        var notebook = Film("The Notebook", genres: ["Drama"], tags: ["rain"]);

        var result = Filter(SimilarList(value, op: op), notebook, commando, predator);

        Assert.Equal([commando.Id], Without(result, predator));
    }

    [Theory]
    [InlineData("NotEqual")]
    [InlineData("NotContains")]
    [InlineData("IsNotIn")]
    public void NegativeOperators_ResolveNoReference(string op)
    {
        // Resolved, "not Predator" would make every other film a reference and most of the library
        // similar. Instead that block matches nothing and the drama block alone decides.
        var predator = Film("Predator", genres: ["Action", "Sci-Fi"], tags: ["jungle"]);
        var commando = Film("Commando", genres: ["Action", "Sci-Fi"], tags: ["jungle"]);
        var notebook = Film("The Notebook", genres: ["Drama"], tags: ["rain"]);
        var dramaBlock = new ExpressionSet { Expressions = [new Expression("Genres", "Contains", "Drama")] };

        var result = Filter(SimilarList("Predator", op: op, extraSet: dramaBlock), commando, notebook, predator);

        Assert.Equal([notebook.Id], result);
    }

    // ---------------------------------------------------------------------------------------
    // The scoring functions directly
    // ---------------------------------------------------------------------------------------

    [Fact]
    public void ReferenceMetadata_CountsAValueOncePerReferenceHoldingIt_IgnoringCase()
    {
        var metadata = OperandFactory.BuildReferenceMetadataFromItems(
            [Film("One", genres: ["Action", "Sci-Fi"]), Film("Two", genres: ["sci-fi"])],
            ["Genre"],
            BaseItem.LibraryManager,
            null);

        Assert.Equal(2, metadata.GenreFreq["SCI-FI"]);
        Assert.Equal(1, metadata.GenreFreq["action"]);
    }

    [Fact]
    public void Score_IsTheSumOfTheMatchedValuesWeights()
    {
        var metadata = OperandFactory.BuildReferenceMetadataFromItems(
            [Film("One", genres: ["Action", "Sci-Fi"]), Film("Two", genres: ["Sci-Fi"])],
            ["Genre"],
            BaseItem.LibraryManager,
            null);
        var operand = new Operand("Candidate") { Genres = ["Sci-Fi", "Action", "Drama", "sci-fi"] };

        Assert.True(OperandFactory.CalculateSimilarityScore(operand, metadata, ["Genre"], null));

        // Sci-Fi 2 + Action 1; Drama is not on a reference and the repeated sci-fi counts once.
        Assert.Equal(3f, operand.SimilarityScore);
    }

    [Fact]
    public void ComparisonFieldNames_AreTrimmedAndDeduplicatedIgnoringCase()
    {
        // " genre " and "GENRE" are one field, so a single genre match clears the one-field cut. Read as
        // two fields it would need two matches.
        var metadata = OperandFactory.BuildReferenceMetadataFromItems(
            [Film("Reference", genres: ["Action"])], ["Genre"], BaseItem.LibraryManager, null);
        var operand = new Operand("Candidate") { Genres = ["Action"] };

        Assert.True(OperandFactory.CalculateSimilarityScore(operand, metadata, [" genre ", "GENRE"], null));
    }

    [Fact]
    public void NoReferenceItems_ScoreNothing()
    {
        var metadata = OperandFactory.BuildReferenceMetadataFromItems([], ["Genre"], BaseItem.LibraryManager, null);
        var operand = new Operand("Candidate") { Genres = ["Action"] };

        Assert.False(OperandFactory.CalculateSimilarityScore(operand, metadata, ["Genre"], null));
        Assert.Equal(0f, operand.SimilarityScore);
    }
}
