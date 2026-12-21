using System.Text;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Model.Entities;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.Shared;

/// <summary>
/// Custom list images over a temp data folder: which uploads are accepted, where an image is stored and under which
/// name, what replacing and deleting one removes, the fallback to the pre-migration images folder, and the
/// deletions in a Jellyfin playlist's or collection's own folder.
/// </summary>
public sealed class SmartListImageServiceTests : IDisposable
{
    private readonly TempDataFolder _data = new();
    private readonly SmartListImageService _images;
    private readonly string _listId = Guid.NewGuid().ToString();

    public SmartListImageServiceTests()
    {
        _images = new SmartListImageService(_data.Paths, NullLogger<SmartListImageService>.Instance);
    }

    public void Dispose() => _data.Dispose();

    private string ListFolder => Path.Combine(_data.SmartListsPath, _listId);

    // ---- Upload validation -------------------------------------------------------------------------------

    [Theory]
    [InlineData("cover.png", "image/png")]
    [InlineData("COVER.JPEG", "IMAGE/JPEG")]
    [InlineData("cover.jpg", "image/jpg")]
    [InlineData("cover.svg", "image/svg+xml")]
    [InlineData("cover.ico", "image/x-icon")]
    [InlineData("cover.tif", "image/tiff")]
    [InlineData("archive.exe.webp", "image/webp")]
    [InlineData("cover.avif", null)]
    [InlineData("cover.gif", "")]
    public void Validate_AcceptsImageExtensions_WithAnImageContentTypeOrNone(string fileName, string? contentType)
    {
        Assert.Equal((true, (string?)null), SmartListImageService.ValidateImage(fileName, 1024, contentType));
    }

    [Theory]
    [InlineData("cover")]
    [InlineData("cover.")]
    [InlineData("cover.exe")]
    [InlineData("cover.png.exe")]
    [InlineData("cover.heic")]
    [InlineData(".png.txt")]
    public void Validate_RefusesOtherExtensions(string fileName)
    {
        var (isValid, error) = SmartListImageService.ValidateImage(fileName, 1024, "image/png");

        Assert.False(isValid);
        Assert.StartsWith("Invalid file type.", error);
    }

    [Theory]
    [InlineData("application/octet-stream")]
    [InlineData("text/html")]
    [InlineData("image/heic")]
    public void Validate_RefusesNonImageContentTypes(string contentType)
    {
        Assert.Equal((false, "Invalid content type: " + contentType), SmartListImageService.ValidateImage("cover.png", 1024, contentType));
    }

    [Fact]
    public void Validate_SizeLimitIsInclusive_AndEmptyFilesAreRefused()
    {
        Assert.True(SmartListImageService.ValidateImage("cover.png", SmartListImageService.MaxFileSizeBytes, "image/png").IsValid);

        var (tooBig, tooBigError) = SmartListImageService.ValidateImage("cover.png", SmartListImageService.MaxFileSizeBytes + 1, "image/png");
        Assert.False(tooBig);
        Assert.Contains("exceeds maximum allowed (20MB)", tooBigError);

        Assert.Equal((false, "File is empty"), SmartListImageService.ValidateImage("cover.png", 0, "image/png"));
    }

    /// <summary>The size is checked first, then the extension, then the content type; the first failure is reported.</summary>
    [Fact]
    public void Validate_ReportsTheFirstFailingCheck()
    {
        Assert.Contains("exceeds", SmartListImageService.ValidateImage("cover.exe", 30L * 1024 * 1024, "text/html").ErrorMessage);
        Assert.Equal("File is empty", SmartListImageService.ValidateImage("cover.exe", 0, "text/html").ErrorMessage);
        Assert.StartsWith("Invalid file type.", SmartListImageService.ValidateImage("cover.exe", 10, "text/html").ErrorMessage);
    }

    // ---- Saving, replacing, deleting ---------------------------------------------------------------------

    [Fact]
    public async Task Save_StoresTheImageAsItsTypeInTheListFolder()
    {
        var fileName = await Save(_listId, "Primary", "Holiday Cover.PNG", "png-bytes");

        Assert.Equal("primary.png", fileName);
        Assert.Equal("png-bytes", File.ReadAllText(Path.Combine(ListFolder, "primary.png")));
    }

    /// <summary>Whatever form the id comes in, the image lands in the list's canonical folder.</summary>
    [Fact]
    public async Task Save_UsesTheCanonicalFolderForAnyIdFormat()
    {
        var id = Guid.Parse(_listId);

        await Save(id.ToString("N"), "primary", "a.png", "1");
        await Save(id.ToString("B").ToUpperInvariant(), "BACKDROP", "b.jpg", "2");

        Assert.Equal([_listId + "/backdrop.jpg", _listId + "/primary.png"], ListFiles());
    }

    /// <summary>
    /// A new image of a type replaces the old one even when the extension differs, and touches nothing else -
    /// not config.json, and not BoxRear when saving Box.
    /// </summary>
    [Fact]
    public async Task Save_ReplacesOnlyTheSameType()
    {
        _data.Write("smartlists/" + _listId + "/config.json", "{}");
        await Save(_listId, "Primary", "old.jpg", "old");
        await Save(_listId, "BoxRear", "rear.png", "rear");
        await Save(_listId, "Box", "box.gif", "old box");

        await Save(_listId, "Primary", "new.webp", "new");
        await Save(_listId, "Box", "box.png", "new box");

        Assert.Equal(
            [_listId + "/box.png", _listId + "/boxrear.png", _listId + "/config.json", _listId + "/primary.webp"],
            ListFiles());
        Assert.Equal("new", File.ReadAllText(Path.Combine(ListFolder, "primary.webp")));
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("not-a-guid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task Save_RefusesAnIdThatIsNotAListGuid_WritingNothing(string id)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Save(id, "Primary", "cover.png", "x"));
        await Assert.ThrowsAsync<ArgumentException>(() => Save("", "Primary", "cover.png", "x"));

        Assert.Empty(_data.Files());
    }

    [Fact]
    public async Task Save_RefusesUnknownTypesAndExtensions_WritingNothing()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Save(_listId, "Poster", "cover.png", "x"));
        await Assert.ThrowsAsync<ArgumentException>(() => Save(_listId, "Primary", "cover.exe", "x"));
        await Assert.ThrowsAsync<ArgumentException>(() => Save(_listId, "Primary", "cover", "x"));

        Assert.Empty(_data.Files());
    }

    /// <summary>
    /// Deleting removes every file of that type, whatever its extension, and leaves the folder in place even when it
    /// is empty: the folder marks a list that has had managed images.
    /// </summary>
    [Fact]
    public async Task Delete_RemovesEveryFileOfThatType_AndKeepsTheFolder()
    {
        _data.Write("smartlists/" + _listId + "/primary.png", "1");
        _data.Write("smartlists/" + _listId + "/primary.jpg", "2");
        _data.Write("smartlists/" + _listId + "/primarycover.png", "3");
        _data.Write("smartlists/" + _listId + "/backdrop.png", "4");

        await _images.DeleteImageAsync(_listId, "PRIMARY");

        Assert.Equal([_listId + "/backdrop.png", _listId + "/primarycover.png"], ListFiles());

        await _images.DeleteImageAsync(_listId, "Backdrop");
        File.Delete(Path.Combine(ListFolder, "primarycover.png"));
        Assert.True(Directory.Exists(ListFolder));
    }

    [Fact]
    public async Task Delete_NothingStored_IsANoOp_ButATraversalIdIsRefused()
    {
        await _images.DeleteImageAsync(_listId, "Primary");
        await _images.DeleteImageAsync("", "Primary");

        await Assert.ThrowsAsync<ArgumentException>(() => _images.DeleteImageAsync("../" + _listId, "Primary"));
        Assert.Empty(_data.Files());
    }

    // ---- Reading back, with the pre-migration images folder as fallback -----------------------------------

    [Fact]
    public void ImagePath_PrefersTheListFolder_ThenFallsBackToTheLegacyImagesFolder()
    {
        var legacy = _data.Write("smartlists/images/" + _listId + "/primary.jpg", "legacy");
        _data.Write("smartlists/images/" + _listId + "/backdrop.jpg", "legacy backdrop");
        var current = _data.Write("smartlists/" + _listId + "/primary.png", "current");

        Assert.Equal(current, _images.GetImagePath(_listId, "Primary"));
        Assert.Equal(Path.Combine(_data.SmartListsPath, "images", _listId, "backdrop.jpg"), _images.GetImagePath(_listId, "backdrop"));

        File.Delete(current);
        Assert.Equal(legacy, _images.GetImagePath(_listId, "Primary"));
        Assert.Null(_images.GetImagePath(_listId, "Logo"));
        Assert.Null(_images.GetImagePath(_listId, ""));
        Assert.Null(_images.GetImagePath("", "Primary"));
    }

    [Fact]
    public void HasImageFolder_EitherLocationCounts()
    {
        Assert.False(_images.HasImageFolder(_listId));
        Assert.False(_images.HasImageFolder(""));

        Directory.CreateDirectory(Path.Combine(_data.SmartListsPath, "images", _listId));
        Assert.True(_images.HasImageFolder(_listId));

        Directory.Delete(Path.Combine(_data.SmartListsPath, "images", _listId));
        Directory.CreateDirectory(ListFolder);
        Assert.True(_images.HasImageFolder(_listId));
    }

    /// <summary>
    /// Files map back to image types by name: config.json and files that are not named after a type are skipped,
    /// the list folder wins over the legacy folder for a type both have, and the legacy folder fills the gaps.
    /// </summary>
    [Fact]
    public void ImagesForList_MapsFileNamesToTypes()
    {
        _data.Write("smartlists/" + _listId + "/config.json", "{}");
        _data.Write("smartlists/" + _listId + "/Primary.PNG", "1");
        _data.Write("smartlists/" + _listId + "/boxrear.jpg", "2");
        _data.Write("smartlists/" + _listId + "/folder.jpg", "not a type");
        _data.Write("smartlists/images/" + _listId + "/primary.jpg", "legacy primary");
        _data.Write("smartlists/images/" + _listId + "/logo.png", "legacy logo");

        var images = _images.GetImagesForSmartList(_listId);

        Assert.Equal(
            new Dictionary<string, string> { ["Primary"] = "Primary.PNG", ["BoxRear"] = "boxrear.jpg", ["Logo"] = "logo.png" },
            images);
        Assert.Equal("Primary.PNG", images["primary"]);
        Assert.Empty(_images.GetImagesForSmartList(""));
    }

    /// <summary>
    /// The lists that have images: list folders holding anything besides config.json, plus every list folder in the
    /// legacy images folder, each id once. Folders that are not list ids are ignored.
    /// </summary>
    [Fact]
    public void IdsWithImages_FindsListFoldersWithImageFiles_InBothLocations()
    {
        var withImage = Guid.NewGuid().ToString();
        var configOnly = Guid.NewGuid().ToString();
        var legacyOnly = Guid.NewGuid().ToString();
        _data.Write("smartlists/" + withImage + "/primary.png", "1");
        _data.Write("smartlists/" + withImage + "/config.json", "{}");
        _data.Write("smartlists/" + configOnly + "/config.json", "{}");
        _data.Write("smartlists/images/" + withImage + "/primary.png", "1");
        Directory.CreateDirectory(Path.Combine(_data.SmartListsPath, "images", legacyOnly));
        _data.Write("smartlists/backups/primary.png", "not a list");

        Assert.Equal(
            new[] { withImage, legacyOnly }.Order(StringComparer.Ordinal),
            _images.GetAllSmartListIdsWithImages().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void IdsWithImages_NoSmartListsFolder_IsEmpty()
    {
        Assert.Empty(_images.GetAllSmartListIdsWithImages());
    }

    // ---- Images in the Jellyfin item's own folder ---------------------------------------------------------

    [Theory]
    [InlineData(ImageType.Primary, ".jpeg", "folder.jpg")]
    [InlineData(ImageType.Primary, ".png", "folder.png")]
    [InlineData(ImageType.Art, ".png", "clearart.png")]
    [InlineData(ImageType.Backdrop, ".JPEG", "backdrop.jpg")]
    [InlineData(ImageType.BoxRear, ".webp", "boxrear.webp")]
    [InlineData(ImageType.Screenshot, ".jpg", "screenshot.jpg")]
    public void JellyfinImageFileName_FollowsJellyfinsNaming(ImageType type, string extension, string expected)
    {
        Assert.Equal(expected, SmartListImageService.GetJellyfinImageFileName(type, extension));
    }

    [Fact]
    public void DeleteJellyfinFiles_RemovesThatTypeInEveryExtension_ExceptTheOneToKeep()
    {
        var item = Directory.CreateDirectory(_data.PathOf("jellyfin/Rock [Smart]")).FullName;
        foreach (var name in new[] { "folder.jpg", "folder.png", "folder.webp", "backdrop.jpg", "poster.jpg" })
        {
            File.WriteAllText(Path.Combine(item, name), name);
        }

        var keep = Path.Combine(item, "folder.png");

        Assert.True(_images.DeleteJellyfinImageFilesForType(item, ImageType.Primary, keep));
        Assert.Equal(["backdrop.jpg", "folder.png", "poster.jpg"], FilesIn(item));
        Assert.False(_images.DeleteJellyfinImageFilesForType(item, ImageType.Logo));
        Assert.False(_images.DeleteJellyfinImageFilesForType(_data.PathOf("jellyfin/missing"), ImageType.Primary));
        Assert.False(_images.DeleteJellyfinImageFilesForType("", ImageType.Primary));
    }

    [Fact]
    public async Task DeleteFromJellyfinItem_WithoutARecordedImage_RemovesTheConventionalFiles()
    {
        var item = JellyfinCollection("No recorded image");
        File.WriteAllText(Path.Combine(item.Path, "folder.jpg"), "1");
        File.WriteAllText(Path.Combine(item.Path, "folder.png"), "2");
        File.WriteAllText(Path.Combine(item.Path, "backdrop.png"), "3");

        await _images.DeleteImageFromJellyfinItemAsync(item, "primary");

        Assert.Equal(["backdrop.png"], FilesIn(item.Path));
    }

    /// <summary>
    /// A smart list's cover can point straight at a library item's poster. Deleting the list's image must never
    /// delete that poster: only a recorded image inside the item's own folder is deleted.
    /// </summary>
    [Fact]
    public async Task DeleteFromJellyfinItem_NeverDeletesARecordedImageOutsideTheItemFolder()
    {
        var item = JellyfinCollection("Points at a poster");
        var poster = _data.Write("library/Movie (2020)/poster.jpg", "library artwork");
        item.ImageInfos = [new ItemImageInfo { Path = poster, Type = ImageType.Primary }];

        await _images.DeleteImageFromJellyfinItemAsync(item, "Primary");

        Assert.Equal("library artwork", File.ReadAllText(poster));
    }

    [Fact]
    public async Task DeleteFromJellyfinItem_DeletesARecordedImageInsideTheItemFolder()
    {
        var item = JellyfinCollection("Own image");
        var own = Path.Combine(item.Path, "custom-cover.png");
        File.WriteAllText(own, "uploaded");
        item.ImageInfos = [new ItemImageInfo { Path = own, Type = ImageType.Primary }];

        await _images.DeleteImageFromJellyfinItemAsync(item, "Primary");

        Assert.False(File.Exists(own));
    }

    [Fact]
    public async Task DeleteFromJellyfinItem_UnknownTypeOrNoItem_DeletesNothing()
    {
        var item = JellyfinCollection("Unknown type");
        File.WriteAllText(Path.Combine(item.Path, "folder.jpg"), "1");

        await _images.DeleteImageFromJellyfinItemAsync(item, "Poster");
        await _images.DeleteImageFromJellyfinItemAsync(null!, "Primary");

        Assert.Equal(["folder.jpg"], FilesIn(item.Path));
    }

    private async Task<string> Save(string id, string type, string originalName, string content)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
        return await _images.SaveImageAsync(id, type, stream, originalName);
    }

    /// <summary>Files under the smartlists folder, relative to it.</summary>
    private List<string> ListFiles()
        => [.. _data.Files().Select(f => f["smartlists/".Length..])];

    private static List<string> FilesIn(string folder)
        => [.. Directory.GetFiles(folder).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];

    /// <summary>A Jellyfin collection whose own folder (its Path) is a fresh folder under the temp data folder.</summary>
    private BoxSet JellyfinCollection(string name)
    {
        var folder = Directory.CreateDirectory(_data.PathOf("collections/" + name + " [Smart]")).FullName;
        return new BoxSet { Id = Guid.NewGuid(), Name = name, Path = folder };
    }
}
