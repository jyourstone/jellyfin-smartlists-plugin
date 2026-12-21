using System.Text.Json;
using Jellyfin.Plugin.SmartLists.Core;
using Jellyfin.Plugin.SmartLists.Core.Constants;
using Jellyfin.Plugin.SmartLists.Core.Orders;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;

namespace Jellyfin.Plugin.SmartLists.Tests.Core.QueryEngine;

/// <summary>
/// Covers <see cref="FieldRegistry.GetAvailableFieldsForApi"/>: the JSON the config pages build their
/// field, operator, sort and similarity dropdowns from. Read as the pages read it - serialized - and
/// checked against what the backend will actually accept for each entry.
/// </summary>
public class FieldRegistryApiTests
{
    private static readonly string[] FieldArrays =
        ["ContentFields", "VideoFields", "AudioFields", "RatingsPlaybackFields", "FileFields", "LibraryFields", "PeopleSubFields", "CollectionFields"];

    private static JsonElement Api() => JsonSerializer.SerializeToElement(FieldRegistry.GetAvailableFieldsForApi());

    private static (string Value, string Label)[] Entries(JsonElement api, string array)
        => [.. api.GetProperty(array).EnumerateArray().Select(e => (e.GetProperty("Value").GetString()!, e.GetProperty("Label").GetString()!))];

    [Fact]
    public void FieldArrays_OfferEveryRegistryFieldOnce_UnderItsLabel_ExceptItemType()
    {
        var api = Api();
        var offered = FieldArrays.SelectMany(array => Entries(api, array)).ToList();

        Assert.Equal(offered.Count, offered.Select(e => e.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(
            FieldRegistry.GetAllFieldNames().Where(f => f != "ItemType").Order(StringComparer.Ordinal),
            offered.Select(e => e.Value).Order(StringComparer.Ordinal));
        foreach (var (value, label) in offered)
        {
            Assert.Equal(FieldRegistry.GetField(value)!.DisplayLabel, label);
        }
    }

    [Theory]
    [InlineData("ContentFields", FieldCategory.Content)]
    [InlineData("VideoFields", FieldCategory.Video)]
    [InlineData("AudioFields", FieldCategory.Audio)]
    [InlineData("RatingsPlaybackFields", FieldCategory.RatingsPlayback)]
    [InlineData("FileFields", FieldCategory.File)]
    [InlineData("LibraryFields", FieldCategory.Library)]
    [InlineData("PeopleSubFields", FieldCategory.PeopleSubFields)]
    [InlineData("CollectionFields", FieldCategory.Collection)]
    public void EachFieldArray_HoldsItsCategory(string array, FieldCategory category)
    {
        Assert.All(Entries(Api(), array), e => Assert.Equal(category, FieldRegistry.GetField(e.Value)!.Category));
    }

    [Fact]
    public void PeopleFields_IsTheSinglePeopleEntry()
    {
        Assert.Equal([("People", "People")], Entries(Api(), "PeopleFields"));
    }

    [Fact]
    public void FieldOperators_GiveEachOfferedFieldItsAllowedOperators_AllOfThemKnownOperators()
    {
        var api = Api();
        var known = Entries(api, "Operators").Select(e => e.Value).ToHashSet(StringComparer.Ordinal);
        var fieldOperators = api.GetProperty("FieldOperators");

        Assert.Equal(Operators.AllOperators.Select(o => o.Value), known);
        foreach (var (field, _) in FieldArrays.SelectMany(array => Entries(api, array)))
        {
            var operators = fieldOperators.GetProperty(field).EnumerateArray().Select(o => o.GetString()!).ToArray();
            Assert.NotEmpty(operators);
            Assert.Equal(FieldRegistry.GetOperatorsForField(field), operators);
            Assert.All(operators, op => Assert.Contains(op, known));
        }
    }

    [Fact]
    public void VersionFields_AreTheRegistrysVersionFields_SortedOrdinally()
    {
        var versionFields = Api().GetProperty("VersionFields").EnumerateArray().Select(v => v.GetString()!).ToArray();

        Assert.Equal(FieldRegistry.VersionFields.Order(StringComparer.Ordinal), versionFields);
        Assert.All(versionFields, f => Assert.NotNull(FieldRegistry.GetField(f)));
    }

    // ---------------------------------------------------------------------------------------
    // Sort options
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// Every sort option the API offers must build a real order (an unknown name silently becomes
    /// NoOrder), and its direction must be the one its name promises - in the multi-sort pipeline too.
    /// </summary>
    [Fact]
    public void OrderOptions_EachBuildsARealOrder_InTheDirectionItsNameSays()
    {
        var options = Entries(Api(), "OrderOptions");

        Assert.NotEmpty(options);
        Assert.Equal(options.Length, options.Select(o => o.Value).Distinct(StringComparer.Ordinal).Count());
        foreach (var (value, label) in options)
        {
            Assert.False(string.IsNullOrWhiteSpace(label));
            var order = OrderFactory.CreateOrder(value);
            if (value == "NoOrder")
            {
                Assert.IsType<NoOrder>(order);
                continue;
            }

            Assert.IsNotType<NoOrder>(order);
            if (value.EndsWith(" Descending", StringComparison.Ordinal))
            {
                Assert.True(SmartList.IsDescendingOrder(order), value);
            }
            else
            {
                Assert.False(SmartList.IsDescendingOrder(order), value);
            }
        }
    }

    // ---------------------------------------------------------------------------------------
    // Similarity comparison fields
    // ---------------------------------------------------------------------------------------

    /// <summary>An operand and reference that share a value in every field the scorer knows.</summary>
    private static (Operand Operand, OperandFactory.ReferenceMetadata Reference) Twins()
    {
        static Dictionary<string, int> Freq(string value) => new(StringComparer.OrdinalIgnoreCase) { [value] = 1 };

        var operand = new Operand("Heat")
        {
            Genres = ["Crime"],
            Tags = ["heist"],
            Actors = ["Al Pacino"],
            ActorRoles = ["Vincent Hanna"],
            Writers = ["Michael Mann"],
            Producers = ["Art Linson"],
            Directors = ["Michael Mann"],
            Studios = ["Warner Bros."],
            AudioLanguages = ["eng"],
            ProductionYear = 1995,
            OfficialRating = "R",
        };
        var reference = new OperandFactory.ReferenceMetadata
        {
            GenreFreq = Freq("Crime"),
            TagFreq = Freq("heist"),
            ActorFreq = Freq("Al Pacino"),
            ActorRoleFreq = Freq("Vincent Hanna"),
            WriterFreq = Freq("Michael Mann"),
            ProducerFreq = Freq("Art Linson"),
            DirectorFreq = Freq("Michael Mann"),
            StudioFreq = Freq("Warner Bros."),
            AudioLangFreq = Freq("eng"),
            Names = ["Heat"],
            ProductionYears = [1996],
            ParentalRatings = ["R"],
        };
        return (operand, reference);
    }

    /// <summary>
    /// Each similarity field offered in the dropdown must be one the scorer actually compares: on its
    /// own it makes a matching pair similar and an unrelated item not. A value the scorer does not know
    /// would quietly never match.
    /// </summary>
    [Fact]
    public void SimilarityComparisonFields_AreEachUnderstoodByTheScorer()
    {
        var offered = Entries(Api(), "SimilarityComparisonFields");
        var (twin, reference) = Twins();

        Assert.NotEmpty(offered);
        Assert.Equal(offered.Length, offered.Select(o => o.Value).Distinct(StringComparer.OrdinalIgnoreCase).Count());
        foreach (var (value, label) in offered)
        {
            Assert.False(string.IsNullOrWhiteSpace(label));
            Assert.True(OperandFactory.CalculateSimilarityScore(twin, reference, [value], null), value);
            Assert.False(OperandFactory.CalculateSimilarityScore(new Operand("Unrelated"), reference, [value], null), value);
        }

        Assert.False(OperandFactory.CalculateSimilarityScore(twin, reference, ["Not A Field"], null));
    }
}
