using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.SmartLists.Tests.Contracts;

/// <summary>
/// Enforces the written rules in CLAUDE.md "Jellyfin UI (config-*.js)" over the embedded config
/// pages and scripts:
///   * no ES6 template literals in config-*.js;
///   * never is="emby-input" (causes htmlFor errors; use class="emby-input");
///   * showNotification() for user messages, not Dashboard.alert().
/// Template literals are guarded by a per-file ceiling on the raw number of backtick characters: a
/// clean file may hold none, and a file that already had backticks (template literals, or a backtick
/// in a comment or regex) cannot grow more. The scan covers the .js files only, not inline scripts in
/// the two .html pages (user-playlists.html has one today, in its inline fetch error).
/// </summary>
public class ConfigScriptRulesTests
{
    /// <summary>
    /// Backtick characters counted per file when this guard was written; every other file's ceiling is
    /// 0. The count may only go down: lower the ceiling with it, and remove the entry at zero.
    /// </summary>
    private static readonly Dictionary<string, int> BacktickCeiling = new(StringComparer.Ordinal)
    {
        // Not template literals: two doc comments mention ` and two .replace(/`/g, ...) escape it.
        ["config-core.js"] = 4,
        // Two `Failed to load users: ${...}` errors and the multi-line CSS block injected as a <style>.
        ["config-init.js"] = 6,
        // The status page builds its tables and duration labels with template literals throughout.
        ["config-status.js"] = 32,
    };

    private static IReadOnlyList<string> Scripts()
    {
        var scripts = EmbeddedConfigFiles.FileNamesWithExtension(".js");
        Assert.True(scripts.Count >= 15, "Found only " + scripts.Count + " embedded config scripts.");
        Assert.All(scripts, s => Assert.StartsWith("config-", s));
        return scripts;
    }

    private static IReadOnlyList<string> ScriptsAndPages()
    {
        var pages = EmbeddedConfigFiles.FileNamesWithExtension(".html");
        Assert.Contains("config.html", pages);
        Assert.Contains("user-playlists.html", pages);
        return Scripts().Concat(pages).ToList();
    }

    [Fact]
    public void ConfigScripts_HaveNoNewTemplateLiterals()
    {
        var problems = new List<string>();
        foreach (var script in Scripts())
        {
            var count = EmbeddedConfigFiles.Read(script).Count(c => c == '`');
            var ceiling = BacktickCeiling.GetValueOrDefault(script);
            if (count > ceiling)
            {
                problems.Add($"{script}: {count} backtick(s), ceiling {ceiling}. Template literals are not allowed in config scripts; "
                    + "a backtick legitimately added in a comment or regex needs the ceiling raised in BacktickCeiling.");
            }
            else if (count < ceiling)
            {
                problems.Add($"{script}: {count} backtick(s), ceiling {ceiling} - lower the ceiling in BacktickCeiling to {count}"
                    + (count == 0 ? " (remove the entry)." : "."));
            }
        }

        problems.AddRange(BacktickCeiling.Keys.Except(Scripts()).Select(k => k + " is in BacktickCeiling but is not an embedded script."));
        ContractAssert.None(problems);
    }

    [Fact]
    public void ConfigScriptsAndPages_NeverUseIsEmbyInput()
    {
        // Both the markup form (is="emby-input", also inside a JS string) and the DOM form
        // setAttribute('is', 'emby-input'). None exist today.
        var pattern = new Regex(@"\bis\s*=\s*\\?[""']emby-input\b|setAttribute\(\s*[""']is[""']\s*,\s*[""']emby-input[""']");
        Assert.Matches(pattern, "<input is=\"emby-input\">");
        Assert.Matches(pattern, "el.setAttribute('is', 'emby-input');");

        var offenders = ScriptsAndPages().Where(f => pattern.IsMatch(EmbeddedConfigFiles.Read(f)));

        ContractAssert.None(offenders.Select(f => f + " uses is=\"emby-input\"; use class=\"emby-input\" instead"));
    }

    [Fact]
    public void ConfigScriptsAndPages_NeverCallDashboardAlert()
    {
        var pattern = new Regex(@"\bDashboard\s*\.\s*alert\s*\(");
        Assert.Matches(pattern, "Dashboard.alert('x');");

        var offenders = ScriptsAndPages().Where(f => pattern.IsMatch(EmbeddedConfigFiles.Read(f)));

        ContractAssert.None(offenders.Select(f => f + " calls Dashboard.alert(); use SmartLists.showNotification() instead"));
    }
}
