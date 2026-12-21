using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using MediaBrowser.Model.Plugins;

namespace Jellyfin.Plugin.SmartLists.Tests.Contracts;

/// <summary>
/// CLAUDE.md: "New JS files must be registered in TWO places: .csproj (as EmbeddedResource) AND
/// Plugin.cs (in GetPages() as PluginPageInfo)". Both pages load their modules through Jellyfin's
/// configurationpage?name=X endpoint, which only serves names registered in GetPages(), from the
/// embedded resource that entry points at. A module missing from either place fails to load
/// quietly (the loader's onerror just removes the element) and the page breaks, with no build
/// error. Pinned here:
///   * every GetPages() entry points at a resource that is really embedded;
///   * every module a page's loader list names, and every configurationpage?name= literal, is a
///     registered page;
///   * every embedded script and stylesheet is registered and actually loaded by something.
/// user-playlists.html is the one config file not in GetPages(): UserPagesController serves it.
/// </summary>
public class EmbeddedConfigPagesTests
{
    /// <summary>
    /// GetPages() without running the Plugin constructor: an uninitialized instance never sets the
    /// process-wide Plugin.Instance, which other test classes running in parallel rely on staying
    /// null. Safe because GetPages() reads only the constant Name and GetType(), and neither Plugin
    /// nor its BasePlugin bases declare a finalizer that could touch the missing state.
    /// </summary>
    private static IReadOnlyList<PluginPageInfo> RegisteredPages()
    {
        var plugin = (Plugin)RuntimeHelpers.GetUninitializedObject(typeof(Plugin));
        var pages = plugin.GetPages().ToList();
        Assert.True(pages.Count >= 15, "GetPages() returned only " + pages.Count + " entries.");
        return pages;
    }

    /// <summary>The 'var modules = [...]' list each page's inline loader injects, in order.</summary>
    private static IReadOnlyList<string> LoaderModules(string htmlPage)
    {
        var modules = EmbeddedConfigFiles.QuotedStringsInArray(EmbeddedConfigFiles.Read(htmlPage), "var modules");
        Assert.True(modules.Count >= 10, $"Parsed only {modules.Count} loader modules from {htmlPage}.");
        return modules;
    }

    /// <summary>
    /// Literal configurationpage?name=X references in any config file, such as the stylesheet link in
    /// user-playlists.html. The loaders build theirs by concatenation; see <see cref="LoaderModules"/>.
    /// </summary>
    private static IReadOnlyList<(string File, string Name)> ConfigurationPageReferences() =>
        EmbeddedConfigFiles.FileNames()
            .SelectMany(f => Regex.Matches(EmbeddedConfigFiles.Read(f), @"configurationpage\?name=([\w.-]+)")
                .Select(m => (File: f, Name: m.Groups[1].Value)))
            .ToList();

    /// <summary>A page does not load a module whose line is commented out, so the checks here must not count it.</summary>
    [Fact]
    public void QuotedStringsInArray_LeavesOutCommentedEntries()
    {
        const string source = "var modules = [\n    'config-core.js',\n    // 'config-images.js',\n    'config-lists.js' /* 'config-old.js' */\n];";

        Assert.Equal(["config-core.js", "config-lists.js"], EmbeddedConfigFiles.QuotedStringsInArray(source, "var modules"));
    }

    [Fact]
    public void EveryRegisteredPage_PointsAtAnEmbeddedResource()
    {
        var embedded = typeof(Plugin).Assembly.GetManifestResourceNames().ToHashSet(StringComparer.Ordinal);
        var pages = RegisteredPages();

        ContractAssert.None(pages.GroupBy(p => p.Name, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => "duplicate name " + g.Key));
        ContractAssert.None(pages.Where(p => !embedded.Contains(p.EmbeddedResourcePath)).Select(p => p.Name + " -> " + p.EmbeddedResourcePath));
    }

    [Theory]
    [InlineData("config.html")]
    [InlineData("user-playlists.html")]
    public void EveryModuleInAPageLoader_IsRegistered_WithCoreFirstAndInitLast(string htmlPage)
    {
        var registered = RegisteredPages().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var modules = LoaderModules(htmlPage);

        ContractAssert.None(modules.Where(m => !registered.Contains(m)).Select(m => htmlPage + " loads " + m + ", which GetPages() does not register"));
        // The loader comments say so: config-core.js defines the constants and helpers the others
        // use, and config-init.js wires the page up from all of them.
        Assert.Equal("config-core.js", modules[0]);
        Assert.Equal("config-init.js", modules[^1]);
    }

    [Fact]
    public void EveryConfigurationPageReference_IsARegisteredPage()
    {
        var registered = RegisteredPages().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var references = ConfigurationPageReferences();
        Assert.Contains(references, r => r.Name == "config-multi-select.css"); // anti-vacuity

        ContractAssert.None(references.Where(r => !registered.Contains(r.Name)).Select(r => r.File + " references " + r.Name + ", which GetPages() does not register"));
    }

    [Fact]
    public void EveryEmbeddedScriptAndStylesheet_IsRegisteredAndLoaded()
    {
        var registered = RegisteredPages().Select(p => p.EmbeddedResourcePath).ToHashSet(StringComparer.Ordinal);
        var loaded = LoaderModules("config.html").Concat(LoaderModules("user-playlists.html"))
            .Concat(ConfigurationPageReferences().Select(r => r.Name))
            .ToHashSet(StringComparer.Ordinal);

        var assets = EmbeddedConfigFiles.FileNamesWithExtension(".js").Concat(EmbeddedConfigFiles.FileNamesWithExtension(".css")).ToList();
        Assert.Contains("config-core.js", assets);

        ContractAssert.None(assets.Where(a => !registered.Contains(EmbeddedConfigFiles.ResourcePrefix + a)).Select(a => a + " is embedded but not in GetPages()"));
        ContractAssert.None(assets.Where(a => !loaded.Contains(a)).Select(a => a + " is never loaded by a page"));
    }

    [Fact]
    public void OnlyConfigHtml_IsRegisteredAsAPage_AndUserPlaylistsIsTheOtherHtml()
    {
        Assert.Equal(["config.html", "user-playlists.html"], EmbeddedConfigFiles.FileNamesWithExtension(".html"));

        var main = Assert.Single(RegisteredPages(), p => p.EmbeddedResourcePath.EndsWith(".html", StringComparison.Ordinal));
        Assert.Equal(EmbeddedConfigFiles.ResourcePrefix + "config.html", main.EmbeddedResourcePath);
        Assert.True(main.EnableInMainMenu);
    }
}
