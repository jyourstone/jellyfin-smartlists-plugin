using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.SmartLists.Tests.Contracts;

/// <summary>
/// Reads the config-page files (Configuration/*.html, *.js, *.css) out of the built plugin assembly's
/// embedded resources, so the contract tests see exactly what ships rather than whatever is on disk.
/// </summary>
internal static class EmbeddedConfigFiles
{
    public const string ResourcePrefix = "Jellyfin.Plugin.SmartLists.Configuration.";

    /// <summary>File names (e.g. "config-core.js") of every embedded Configuration resource.</summary>
    public static IReadOnlyList<string> FileNames() =>
        typeof(Plugin).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            .Select(n => n[ResourcePrefix.Length..])
            .Order(StringComparer.Ordinal)
            .ToList();

    public static IReadOnlyList<string> FileNamesWithExtension(string extension) =>
        FileNames().Where(n => n.EndsWith(extension, StringComparison.Ordinal)).ToList();

    public static string Read(string fileName)
    {
        using var stream = typeof(Plugin).Assembly.GetManifestResourceStream(ResourcePrefix + fileName);
        Assert.True(stream is not null, $"Embedded resource '{ResourcePrefix + fileName}' not found in the plugin assembly.");
        using var reader = new StreamReader(stream!);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// The single-quoted strings inside the array literal assigned to <paramref name="jsName"/>. An entry that is
    /// commented out is left out: the page does not load or read it either.
    /// </summary>
    public static IReadOnlyList<string> QuotedStringsInArray(string source, string jsName)
    {
        var block = Regex.Match(source, Regex.Escape(jsName) + @"\s*=\s*\[(.*?)\]", RegexOptions.Singleline);
        Assert.True(block.Success, $"Could not locate the array literal '{jsName} = [...]'.");
        return Regex.Matches(StripJsComments(block.Groups[1].Value), @"'([^']+)'").Select(m => m.Groups[1].Value).ToList();
    }

    /// <summary>
    /// JavaScript with its block and line comments removed. Good for the name lists read here, which hold no
    /// string with <c>//</c> in it; not a general parser.
    /// </summary>
    public static string StripJsComments(string js)
        => Regex.Replace(js, @"/\*.*?\*/|//[^\n]*", string.Empty, RegexOptions.Singleline);
}
