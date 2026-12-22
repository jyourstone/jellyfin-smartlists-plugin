using Jellyfin.Plugin.SmartLists.Tests.Support;
using Jellyfin.Plugin.SmartLists.Utilities;

namespace Jellyfin.Plugin.SmartLists.Tests.Utilities;

/// <summary>
/// <see cref="FileSystemHelper.IsPathInsideFolder"/> decides whether an image belongs to a playlist's or
/// collection's own folder (and so is the user's upload, never regenerated or deleted from elsewhere). The delete
/// helpers back the stores' and the migration's cleanups and must never throw.
/// </summary>
public sealed class FileSystemHelperTests : IDisposable
{
    private readonly TempDataFolder _data = new();

    public void Dispose() => _data.Dispose();

    private static string Root => Path.Combine(Path.GetTempPath(), "fs-helper-paths");

    private static string P(params string[] segments) => Path.Combine([Root, .. segments]);

    [Fact]
    public void Inside_FilesBelowTheFolder_AtAnyDepth()
    {
        Assert.True(FileSystemHelper.IsPathInsideFolder(P("lists", "folder.jpg"), P("lists")));
        Assert.True(FileSystemHelper.IsPathInsideFolder(P("lists", "a", "b", "folder.jpg"), P("lists")));
    }

    /// <summary>"Rock [Smart]1" starts with "Rock [Smart]" but is a different folder.</summary>
    [Fact]
    public void NotInside_SiblingFolderThatSharesThePrefix()
    {
        Assert.False(FileSystemHelper.IsPathInsideFolder(P("lists-evil", "folder.jpg"), P("lists")));
        Assert.False(FileSystemHelper.IsPathInsideFolder(P("Rock [Smart]1", "folder.jpg"), P("Rock [Smart]")));
    }

    [Fact]
    public void DotDotSegments_AreResolvedBeforeComparing()
    {
        Assert.False(FileSystemHelper.IsPathInsideFolder(P("lists", "..", "secrets", "x.jpg"), P("lists")));
        Assert.False(FileSystemHelper.IsPathInsideFolder(P("lists", "..", "lists-evil", "x.jpg"), P("lists")));
        Assert.True(FileSystemHelper.IsPathInsideFolder(P("other", "..", "lists", "x.jpg"), P("lists")));
        Assert.True(FileSystemHelper.IsPathInsideFolder(P("lists", "x.jpg"), P("other", "..", "lists")));
    }

    [Fact]
    public void TrailingSeparatorOnTheFolder_MakesNoDifference()
    {
        var withSeparator = P("lists") + Path.DirectorySeparatorChar;

        Assert.True(FileSystemHelper.IsPathInsideFolder(P("lists", "folder.jpg"), withSeparator));
        Assert.False(FileSystemHelper.IsPathInsideFolder(P("lists-evil", "folder.jpg"), withSeparator));
    }

    /// <summary>The folder itself is not inside itself.</summary>
    [Fact]
    public void TheFolderItself_IsNotInside()
    {
        Assert.False(FileSystemHelper.IsPathInsideFolder(P("lists"), P("lists")));
        Assert.False(FileSystemHelper.IsPathInsideFolder(P("lists"), P("lists") + Path.DirectorySeparatorChar));
    }

    /// <summary>Relative paths are resolved against the working directory, the same for both arguments.</summary>
    [Fact]
    public void RelativePaths_AreResolvedAgainstTheWorkingDirectory()
    {
        Assert.True(FileSystemHelper.IsPathInsideFolder(Path.Combine("lists", "folder.jpg"), "lists"));
        Assert.False(FileSystemHelper.IsPathInsideFolder(Path.Combine("lists-evil", "folder.jpg"), "lists"));
        Assert.True(FileSystemHelper.IsPathInsideFolder(
            Path.Combine(Directory.GetCurrentDirectory(), "lists", "folder.jpg"), "lists"));
    }

    [Theory]
    [InlineData(null, "/folder")]
    [InlineData("", "/folder")]
    [InlineData("/folder/file.jpg", null)]
    [InlineData("/folder/file.jpg", "")]
    public void MissingPath_IsNeverInside(string? file, string? folder)
    {
        Assert.False(FileSystemHelper.IsPathInsideFolder(file, folder));
    }

    [Fact]
    public void EffectivelyEmpty_IgnoresOnlySystemClutter()
    {
        var dir = Directory.CreateDirectory(_data.PathOf("clutter")).FullName;
        Assert.True(FileSystemHelper.IsDirectoryEffectivelyEmpty(dir));

        File.WriteAllText(Path.Combine(dir, ".DS_Store"), "");
        File.WriteAllText(Path.Combine(dir, "THUMBS.DB"), "");
        File.WriteAllText(Path.Combine(dir, "desktop.ini"), "");
        Assert.True(FileSystemHelper.IsDirectoryEffectivelyEmpty(dir));

        File.WriteAllText(Path.Combine(dir, "primary.png"), "image");
        Assert.False(FileSystemHelper.IsDirectoryEffectivelyEmpty(dir));
    }

    /// <summary>An empty subfolder still counts as content.</summary>
    [Fact]
    public void EffectivelyEmpty_AnySubfolderIsContent()
    {
        var dir = Directory.CreateDirectory(_data.PathOf("parent/child")).Parent!.FullName;

        Assert.False(FileSystemHelper.IsDirectoryEffectivelyEmpty(dir));
    }

    [Fact]
    public void EffectivelyEmpty_MissingDirectory_IsEmpty()
    {
        Assert.True(FileSystemHelper.IsDirectoryEffectivelyEmpty(_data.PathOf("missing")));
    }

    [Fact]
    public void TryDeleteEmptyDirectory_DeletesClutterOnlyFolders_AndKeepsTheRest()
    {
        _data.Write("clutter/.DS_Store", "");
        _data.Write("content/primary.png", "image");
        Directory.CreateDirectory(_data.PathOf("nested/child"));

        FileSystemHelper.TryDeleteEmptyDirectory(_data.PathOf("clutter"));
        FileSystemHelper.TryDeleteEmptyDirectory(_data.PathOf("content"));
        FileSystemHelper.TryDeleteEmptyDirectory(_data.PathOf("nested"));
        FileSystemHelper.TryDeleteEmptyDirectory(_data.PathOf("missing"));

        Assert.False(Directory.Exists(_data.PathOf("clutter")));
        Assert.True(File.Exists(_data.PathOf("content/primary.png")));
        Assert.True(Directory.Exists(_data.PathOf("nested/child")));
    }

    /// <summary>A missing file, or a folder's path, is left alone rather than thrown on.</summary>
    [Fact]
    public void SafeDeleteFile_DeletesTheFile_AndIgnoresWhatIsNotThere()
    {
        var file = _data.Write("lists/config.json", "{}");

        FileSystemHelper.SafeDeleteFile(file);
        FileSystemHelper.SafeDeleteFile(file);
        FileSystemHelper.SafeDeleteFile(_data.PathOf("lists"));

        Assert.False(File.Exists(file));
        Assert.True(Directory.Exists(_data.PathOf("lists")));
    }

    /// <summary>Deletes the folder with everything in it; a missing folder, or a file's path, is left alone.</summary>
    [Fact]
    public void SafeDeleteDirectory_DeletesRecursively_AndIgnoresWhatIsNotAFolder()
    {
        _data.Write("old/images/primary.png", "image");
        _data.Write("old/config.json", "{}");
        var kept = _data.Write("keep.txt", "keep");

        FileSystemHelper.SafeDeleteDirectory(_data.PathOf("old"));
        FileSystemHelper.SafeDeleteDirectory(_data.PathOf("old"));
        FileSystemHelper.SafeDeleteDirectory(kept);

        Assert.False(Directory.Exists(_data.PathOf("old")));
        Assert.True(File.Exists(kept));
    }
}
