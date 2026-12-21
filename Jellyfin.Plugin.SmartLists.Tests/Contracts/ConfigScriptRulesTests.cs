using System.Text.RegularExpressions;

namespace Jellyfin.Plugin.SmartLists.Tests.Contracts;

/// <summary>
/// Enforces the written rules in CLAUDE.md "Jellyfin UI (config-*.js)" over the embedded config
/// pages and scripts:
///   * no ES6 template literals in config-*.js;
///   * never is="emby-input" (causes htmlFor errors; use class="emby-input");
///   * showNotification() for user messages, not Dashboard.alert().
/// Files that already broke a rule when this guard was added are allow-listed per file with a
/// ceiling, so a new offender in a clean file fails, and an allow-listed file cannot grow more.
/// The template-literal scan covers the .js files only, not inline scripts in the two .html pages
/// (user-playlists.html has one today, in its inline fetch error).
/// </summary>
public class ConfigScriptRulesTests
{
    /// <summary>
    /// Template literals counted per file when this guard was written. The count may only go down;
    /// remove the entry once a file reaches zero.
    /// </summary>
    private static readonly Dictionary<string, int> TemplateLiteralCeiling = new(StringComparer.Ordinal)
    {
        // Two `Failed to load users: ${...}` errors and the multi-line CSS block injected as a <style>.
        ["config-init.js"] = 3,
        // The status page builds its tables and duration labels with template literals throughout.
        ["config-status.js"] = 16,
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
            var lines = TemplateLiteralLines(EmbeddedConfigFiles.Read(script));
            var ceiling = TemplateLiteralCeiling.GetValueOrDefault(script);
            if (lines.Count > ceiling)
            {
                problems.Add($"{script}: {lines.Count} template literal(s), allowed {ceiling}; lines {string.Join(", ", lines)}");
            }
            else if (ceiling > 0 && lines.Count == 0)
            {
                problems.Add($"{script} has no template literals left - remove it from TemplateLiteralCeiling.");
            }
        }

        problems.AddRange(TemplateLiteralCeiling.Keys.Except(Scripts()).Select(k => k + " is in TemplateLiteralCeiling but is not an embedded script."));
        ContractAssert.None(problems);
    }

    [Fact]
    public void ConfigScriptsAndPages_NeverUseIsEmbyInput()
    {
        // Both the markup form (is="emby-input", also inside a JS string) and the DOM form
        // setAttribute('is', 'emby-input'). None exist today.
        var pattern = new Regex(@"\bis\s*=\s*\\?[""']emby-input\b|setAttribute\(\s*[""']is[""']\s*,\s*[""']emby-input[""']");

        var offenders = ScriptsAndPages().Where(f => pattern.IsMatch(EmbeddedConfigFiles.Read(f)));

        ContractAssert.None(offenders.Select(f => f + " uses is=\"emby-input\"; use class=\"emby-input\" instead"));
    }

    [Fact]
    public void ConfigScriptsAndPages_NeverCallDashboardAlert()
    {
        var pattern = new Regex(@"\bDashboard\s*\.\s*alert\s*\(");

        var offenders = ScriptsAndPages().Where(f => pattern.IsMatch(EmbeddedConfigFiles.Read(f)));

        ContractAssert.None(offenders.Select(f => f + " calls Dashboard.alert(); use SmartLists.showNotification() instead"));
    }

    [Fact]
    public void TemplateLiteralScanner_IgnoresBackticksInCommentsStringsAndRegexLiterals()
    {
        // config-core.js has backticks only in a comment and a /`/g regex; it must count as clean.
        const string notTemplates =
            "// a ` in a line comment\n" +
            "/* and ` in a block */\n" +
            "var a = '`', b = \"`\";\n" +
            "s = s.replace(/`/g, '&#96;').replace(/[/`]/g, '');\n" +
            "var c = x / y / z;\n" +
            "if (ok) return /`/.test(s);\n";
        Assert.Empty(TemplateLiteralLines(notTemplates));

        const string templates =
            "var a = `one`;\n" +
            "var b = `two ${c ? `nested` : ''}\n" +
            "  still two`;\n" +
            "return `four`;\n";
        Assert.Equal([1, 2, 2, 4], TemplateLiteralLines(templates));
    }

    /// <summary>
    /// The line of every template literal opening in <paramref name="js"/>. A small lexer rather than
    /// a regex, because a backtick inside a comment, string or regex literal is not a template.
    /// Regex vs. division is decided the usual way: a '/' starts a regex unless it follows an operand
    /// (identifier, number, ')' or ']'), keywords like 'return' excepted.
    /// </summary>
    internal static List<int> TemplateLiteralLines(string js)
    {
        var found = new List<int>();
        var line = 1;
        var state = 'c'; // c=code, l=line comment, b=block comment, s/d=quoted, t=template, r=regex
        var regexInClass = false;
        var afterOperand = false;
        var word = string.Empty;
        var inWord = false;
        // One entry per open ${...}: how many unmatched '{' are inside it.
        var substitutions = new Stack<int>();

        for (var i = 0; i < js.Length; i++)
        {
            var ch = js[i];
            var next = i + 1 < js.Length ? js[i + 1] : '\0';
            if (ch == '\n')
            {
                line++;
            }

            switch (state)
            {
                case 'l':
                    if (ch == '\n') state = 'c';
                    continue;
                case 'b':
                    if (ch == '*' && next == '/') { state = 'c'; i++; }
                    continue;
                // Quoted strings and regex literals cannot contain a raw newline, so a misjudged one
                // (say, a division read as a regex) ends at the line break instead of hiding the
                // rest of the file.
                case 's' or 'd':
                    if (ch == '\\') { if (next == '\n') line++; i++; }
                    else if (ch == (state == 's' ? '\'' : '"') || ch == '\n') { state = 'c'; afterOperand = true; }
                    continue;
                case 'r':
                    if (ch == '\n') state = 'c';
                    else if (ch == '\\') i++;
                    else if (ch == '[') regexInClass = true;
                    else if (ch == ']') regexInClass = false;
                    else if (ch == '/' && !regexInClass) { state = 'c'; afterOperand = true; }
                    continue;
                case 't':
                    if (ch == '\\') { if (next == '\n') line++; i++; }
                    else if (ch == '`') { state = 'c'; afterOperand = true; }
                    else if (ch == '$' && next == '{') { substitutions.Push(0); state = 'c'; afterOperand = false; i++; }
                    continue;
            }

            // Code. 'word' is the last identifier seen; whitespace and comments do not clear it.
            if (char.IsLetterOrDigit(ch) || ch == '_' || ch == '$')
            {
                word = inWord ? word + ch : ch.ToString();
                inWord = true;
                afterOperand = true;
                continue;
            }

            inWord = false;
            if (char.IsWhiteSpace(ch))
            {
                continue;
            }

            var lastWord = word;
            word = string.Empty;
            switch (ch)
            {
                case '/' when next == '/':
                    state = 'l';
                    word = lastWord;
                    break;
                case '/' when next == '*':
                    state = 'b';
                    word = lastWord;
                    i++;
                    break;
                case '/':
                    var keyword = lastWord is "return" or "typeof" or "case" or "do" or "else" or "in" or "of"
                        or "new" or "delete" or "void" or "throw" or "yield" or "await";
                    if (!afterOperand || keyword)
                    {
                        state = 'r';
                        regexInClass = false;
                    }
                    else
                    {
                        afterOperand = false;
                    }

                    break;
                case '\'':
                    state = 's';
                    break;
                case '"':
                    state = 'd';
                    break;
                case '`':
                    found.Add(line);
                    state = 't';
                    break;
                case '{':
                    if (substitutions.Count > 0) substitutions.Push(substitutions.Pop() + 1);
                    afterOperand = false;
                    break;
                case '}':
                    if (substitutions.Count > 0 && substitutions.Peek() == 0)
                    {
                        substitutions.Pop();
                        state = 't';
                    }
                    else
                    {
                        if (substitutions.Count > 0) substitutions.Push(substitutions.Pop() - 1);
                        afterOperand = false;
                    }

                    break;
                default:
                    afterOperand = ch is ')' or ']';
                    break;
            }
        }

        // Ending inside a template, comment or substitution means the lexer lost track somewhere,
        // and the count above cannot be trusted.
        Assert.True((state is 'c' or 'l') && substitutions.Count == 0, $"Template-literal lexer ended in state '{state}' with {substitutions.Count} open ${{...}}.");
        return found;
    }
}
