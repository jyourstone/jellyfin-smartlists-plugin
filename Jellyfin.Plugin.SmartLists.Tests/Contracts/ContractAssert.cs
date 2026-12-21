namespace Jellyfin.Plugin.SmartLists.Tests.Contracts;

internal static class ContractAssert
{
    /// <summary>
    /// Assert.Empty for violation messages, printing each one in full: xunit truncates the items of a
    /// collection it formats, which cuts these messages before the part that says what to fix.
    /// </summary>
    public static void None(IEnumerable<string> violations)
    {
        var list = violations.ToList();
        Assert.True(list.Count == 0, list.Count + " violation(s):" + Environment.NewLine + string.Join(Environment.NewLine, list));
    }
}
