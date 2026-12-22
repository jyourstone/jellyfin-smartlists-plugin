using System.Text.RegularExpressions;
using Jellyfin.Plugin.SmartLists.Core.QueryEngine;

namespace Jellyfin.Plugin.SmartLists.Tests.Contracts;

/// <summary>
/// Pins the relationship between FieldRegistry (the single source of truth for rule fields) and the
/// hardcoded field arrays in config-core.js. CLAUDE.md "Adding New Rule Fields": the field dropdown
/// comes from the API, but SmartLists.FIELD_TYPES decides which value input config-rules.js renders
/// (numeric box, date picker, boolean/simple dropdown...). A registry field missing from those arrays
/// silently gets the default free-text input, so every registry field must either sit in the array
/// that matches its FieldType or be named in <see cref="FallThroughFields"/> on purpose.
///
/// How config-rules.js consumes the arrays (read off the code, not assumed):
///   * the value-input switch has no LIST_FIELDS or STRING_FIELDS branch - both get the text input;
///   * LIST_FIELDS only matters for the operator fallback (used when the API's FieldOperators map is
///     missing) and the 'list' vs 'string' value-compat category, which are interchangeable;
///   * STRING_FIELDS is declarative - nothing reads it;
///   * USER_DATA_FIELDS is not a type array but a flag that overlaps the others (shows the user picker);
///   * AUDIO_FIELD_NAMES / VIDEO_FIELD_NAMES gate field visibility by selected media types.
/// </summary>
public class FieldRegistryUiContractTests
{
    /// <summary>
    /// The FIELD_TYPES arrays that pick a value input. A field belongs in at most one of them.
    /// </summary>
    private static readonly string[] TypeArrays =
    [
        "LIST_FIELDS", "NUMERIC_FIELDS", "DATE_FIELDS", "BOOLEAN_FIELDS", "SIMPLE_FIELDS",
        "RESOLUTION_FIELDS", "ASPECT_RATIO_FIELDS", "STRING_FIELDS",
    ];

    /// <summary>
    /// Registry fields that are deliberately in no FIELD_TYPES type array and get config-rules.js's
    /// default handling (or a by-name special case). Adding a registry field means either adding it
    /// to the matching array in config-core.js or adding it here with a reason.
    /// </summary>
    private static readonly HashSet<string> FallThroughFields = new(StringComparer.Ordinal)
    {
        // FieldType.Simple, but config-rules.js special-cases it by name (own dropdown, own
        // 'extratype' value-compat category). In SIMPLE_FIELDS it would share ItemType's 'simple'
        // category, so switching a rule from ItemType to ExtraType would carry the value over.
        "ExtraType",

        // FieldType.List with Equal/NotEqual operators and its own options panel (config-rules.js).
        // In LIST_FIELDS the operator fallback would offer the whole string-list operator set.
        "ExternalList",

        // FieldType.Text. Missing from STRING_FIELDS, which nothing reads; it gets the same text
        // input either way. Listed rather than fixed: this guard does not change production code.
        "LibraryName",

        // FieldType.List. Default text input; LIST_FIELDS would only change the operator fallback.
        "Playlists",

        // People role fields (FieldType.List) beyond the six in LIST_FIELDS (People, Actors,
        // Directors, Writers, Producers, GuestStars). Same text input and API-provided operators;
        // only the operator fallback differs.
        "ActorRoles", "Composers", "Conductors", "Lyricists", "Arrangers", "SoundEngineers",
        "Mixers", "Remixers", "Creators", "PersonArtists", "PersonAlbumArtists", "Authors",
        "Illustrators", "Pencilers", "Inkers", "Colorists", "Letterers", "CoverArtists",
        "Editors", "Translators",
    };

    /// <summary>
    /// The FIELD_TYPES array a field of each FieldType belongs in. No default arm: a new FieldType
    /// throws here until someone decides how the UI renders it.
    /// </summary>
    private static string ExpectedTypeArray(FieldType type) => type switch
    {
        FieldType.Text => "STRING_FIELDS",
        // SimilarTo takes a free-text title.
        FieldType.Similarity => "STRING_FIELDS",
        // PlaybackStatus; config-rules.js gives it its own dropdown by name before any array lookup.
        FieldType.UserData => "STRING_FIELDS",
        FieldType.Numeric => "NUMERIC_FIELDS",
        // Framerate is a plain number in the UI; the separate FieldType only routes Engine's float? path.
        FieldType.Framerate => "NUMERIC_FIELDS",
        FieldType.Date => "DATE_FIELDS",
        FieldType.Boolean => "BOOLEAN_FIELDS",
        FieldType.Simple => "SIMPLE_FIELDS",
        FieldType.Resolution => "RESOLUTION_FIELDS",
        FieldType.AspectRatio => "ASPECT_RATIO_FIELDS",
        FieldType.List => "LIST_FIELDS",
        _ => throw new InvalidOperationException("No FIELD_TYPES array decided for FieldType." + type),
    };

    private static readonly Lazy<string> ConfigCoreJs = new(() => EmbeddedConfigFiles.Read("config-core.js"));

    /// <summary>Every array inside SmartLists.FIELD_TYPES = { NAME: [...], ... }, by name.</summary>
    private static Dictionary<string, IReadOnlyList<string>> FieldTypesArrays()
    {
        var block = Regex.Match(ConfigCoreJs.Value, @"SmartLists\.FIELD_TYPES\s*=\s*\{(.*?)\};", RegexOptions.Singleline);
        Assert.True(block.Success, "Could not locate SmartLists.FIELD_TYPES in config-core.js.");

        var arrays = Regex.Matches(EmbeddedConfigFiles.StripJsComments(block.Groups[1].Value), @"(\w+)\s*:\s*\[(.*?)\]", RegexOptions.Singleline)
            .ToDictionary(
                m => m.Groups[1].Value,
                m => (IReadOnlyList<string>)Regex.Matches(m.Groups[2].Value, @"'([^']+)'").Select(v => v.Groups[1].Value).ToList());

        // Anti-vacuity: a broken parse must not turn every check below green.
        Assert.Equal(TypeArrays.Append("USER_DATA_FIELDS").Order(), arrays.Keys.Order());
        Assert.Contains("Genres", arrays["LIST_FIELDS"]);
        Assert.Contains("ProductionYear", arrays["NUMERIC_FIELDS"]);
        return arrays;
    }

    private static IReadOnlyList<string> TopLevelArray(string name) =>
        EmbeddedConfigFiles.QuotedStringsInArray(ConfigCoreJs.Value, "SmartLists." + name);

    private static IReadOnlyList<FieldMetadata> RegistryFields() =>
        FieldRegistry.GetAllFieldNames().Select(n => FieldRegistry.GetField(n)!).ToList();

    [Fact]
    public void EveryFieldNamedInAUiFieldArray_ExistsInTheRegistryWithTheSameCasing()
    {
        // config-rules.js matches with indexOf, so the casing must be exact even though the
        // registry's own lookup is case-insensitive.
        var registry = RegistryFields().Select(f => f.Name).ToHashSet(StringComparer.Ordinal);

        var named = FieldTypesArrays().SelectMany(a => a.Value.Select(f => (Array: a.Key, Field: f)))
            .Concat(new[] { "AUDIO_FIELD_NAMES", "VIDEO_FIELD_NAMES", "UNKNOWN_DATE_FIELDS", "CONTAINER_METADATA_FIELDS" }
                .SelectMany(array => TopLevelArray(array).Select(f => (Array: array, Field: f))));

        // Anti-vacuity: these two are checked only here, so an empty parse must fail.
        Assert.All(new[] { "UNKNOWN_DATE_FIELDS", "CONTAINER_METADATA_FIELDS" }, array => Assert.NotEmpty(TopLevelArray(array)));
        ContractAssert.None(named.Where(x => !registry.Contains(x.Field)).Select(x => x.Array + ": " + x.Field));
    }

    [Fact]
    public void NoFieldSitsInTwoUiTypeArrays()
    {
        var arrays = FieldTypesArrays();

        var duplicated = TypeArrays
            .SelectMany(array => arrays[array].Select(field => (Array: array, Field: field)))
            .GroupBy(x => x.Field, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key + " in " + string.Join(" + ", g.Select(x => x.Array)));

        ContractAssert.None(duplicated);
    }

    [Fact]
    public void EachUiTypeArray_AgreesWithTheRegistryFieldType()
    {
        var arrays = FieldTypesArrays();

        var mismatched = TypeArrays
            .SelectMany(array => arrays[array].Select(field => (Array: array, Field: FieldRegistry.GetField(field))))
            .Where(x => x.Field is not null && ExpectedTypeArray(x.Field.Type) != x.Array)
            .Select(x => $"{x.Field!.Name} is FieldType.{x.Field.Type} but sits in {x.Array} (expected {ExpectedTypeArray(x.Field.Type)})");

        ContractAssert.None(mismatched);
    }

    [Fact]
    public void EveryRegistryField_IsInItsUiTypeArray_OrIsAListedFallThrough()
    {
        var arrays = FieldTypesArrays();
        var problems = new List<string>();

        foreach (var field in RegistryFields())
        {
            var inArrays = TypeArrays.Where(a => arrays[a].Contains(field.Name, StringComparer.Ordinal)).ToList();

            if (FallThroughFields.Contains(field.Name))
            {
                if (inArrays.Count > 0)
                {
                    problems.Add($"{field.Name} is listed as a fall-through but sits in {string.Join(", ", inArrays)} - remove it from FallThroughFields.");
                }
            }
            else if (inArrays.Count == 0)
            {
                problems.Add($"{field.Name} (FieldType.{field.Type}) is in no FIELD_TYPES array - add it to {ExpectedTypeArray(field.Type)} in config-core.js, or to FallThroughFields with a reason.");
            }
        }

        // A fall-through entry for a field that no longer exists is dead weight.
        problems.AddRange(FallThroughFields.Where(n => FieldRegistry.GetField(n) is null).Select(n => n + " is listed as a fall-through but is not a registry field."));

        ContractAssert.None(problems);
    }

    [Fact]
    public void UiUserDataFields_AreExactlyTheRegistryUserSpecificFields()
    {
        var registry = RegistryFields().Where(f => f.IsUserSpecific).Select(f => f.Name).Order(StringComparer.Ordinal);

        Assert.Equal(registry, FieldTypesArrays()["USER_DATA_FIELDS"].Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("AUDIO_FIELD_NAMES", FieldCategory.Audio)]
    [InlineData("VIDEO_FIELD_NAMES", FieldCategory.Video)]
    public void UiMediaGatedFieldNames_AreExactlyTheRegistryCategory(string jsArray, FieldCategory category)
    {
        var registry = FieldRegistry.GetFieldsByCategory(category).Select(f => f.Name).Order(StringComparer.Ordinal).ToList();
        Assert.NotEmpty(registry);

        Assert.Equal(registry, TopLevelArray(jsArray).Order(StringComparer.Ordinal));
    }
}
