using Jellyfin.Plugin.SmartLists.Api.Controllers;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.SmartLists.Tests.Api.Controllers;

/// <summary>
/// SVG covers. An SVG can carry script, and both image routes are anonymous on purpose (the config pages load
/// covers as plain &lt;img&gt; URLs), so a stored SVG opened directly ran its script in the server's origin.
/// New SVG uploads are refused on the upload paths and by the save itself. A list saved before that can still
/// have an SVG cover on disk: both routes send it as image/svg+xml, so an &lt;img&gt; keeps showing it, but as a
/// download, unsniffable and under a sandboxing policy. Other types are served as before, and both routes take
/// their content type from one place.
/// </summary>
public sealed class SvgCoverTests : IDisposable
{
    private const string Guarded =
        "Content-Disposition: attachment | X-Content-Type-Options: nosniff | "
        + "Content-Security-Policy: default-src 'none'; style-src 'unsafe-inline'; sandbox";

    private const string Unguarded = "Content-Disposition:  | X-Content-Type-Options:  | Content-Security-Policy: ";

    private static readonly byte[] ScriptedSvg =
        "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(document.domain)</script></svg>"u8.ToArray();

    private readonly ControllerHarness _h = new();

    public void Dispose() => _h.Dispose();

    // ---- Refusing new SVG uploads -------------------------------------------------------------------------

    [Theory]
    [InlineData("cover.svg", "image/svg+xml")]
    [InlineData("cover.svg", null)]
    [InlineData("cover.svg", "image/png")]
    [InlineData("cover.SVG", "image/svg+xml")]
    [InlineData("Cover.Svg", "")]
    public void Validate_RefusesAnSvgFileName(string fileName, string? contentType)
    {
        var (isValid, error) = SmartListImageService.ValidateImage(fileName, 1024, contentType);

        Assert.False(isValid);
        Assert.StartsWith("Invalid file type. Allowed: ", error);
        Assert.DoesNotContain("svg", error, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("cover.png", "image/svg+xml")]
    [InlineData("cover.jpg", "IMAGE/SVG+XML")]
    public void Validate_RefusesTheSvgContentType_WhateverTheFileName(string fileName, string contentType)
    {
        Assert.Equal((false, "Invalid content type: " + contentType), SmartListImageService.ValidateImage(fileName, 1024, contentType));
    }

    [Theory]
    [InlineData("cover.jpg", "image/jpeg")]
    [InlineData("cover.jpeg", "image/jpeg")]
    [InlineData("cover.jpg", "image/jpg")]
    [InlineData("cover.png", "image/png")]
    [InlineData("cover.webp", "image/webp")]
    [InlineData("cover.gif", "image/gif")]
    [InlineData("cover.bmp", "image/bmp")]
    [InlineData("cover.avif", "image/avif")]
    [InlineData("cover.tiff", "image/tiff")]
    [InlineData("cover.tif", "image/tiff")]
    [InlineData("cover.apng", "image/apng")]
    [InlineData("cover.ico", "image/x-icon")]
    [InlineData("COVER.PNG", "IMAGE/PNG")]
    [InlineData("cover.webp", null)]
    public void Validate_StillAcceptsEveryOtherImageType(string fileName, string? contentType)
    {
        Assert.Equal((true, (string?)null), SmartListImageService.ValidateImage(fileName, 1024, contentType));
    }

    /// <summary>The save checks the extension itself, so a caller that skips the validation stores no SVG either.</summary>
    [Fact]
    public async Task Save_RefusesAnSvgFileName_EvenWhenCalledDirectly_AndKeepsTheCurrentImage()
    {
        var listId = (await _h.SeedPlaylistAsync(_h.AddUser("owner"))).Id!;
        await _h.SeedImageAsync(listId, "Primary");
        var before = _h.FolderSnapshot(listId);

        using var svg = new MemoryStream(ScriptedSvg);
        var error = await Assert.ThrowsAsync<ArgumentException>(() => _h.Images.SaveImageAsync(listId, "Primary", svg, "cover.SVG"));

        Assert.StartsWith("Invalid file extension: .svg. Allowed: ", error.Message);
        Assert.Equal(before, _h.FolderSnapshot(listId));
    }

    [Theory]
    [InlineData("user", "cover.svg", "image/svg+xml", "Invalid file type. Allowed: ")]
    [InlineData("user", "cover.svg", "image/png", "Invalid file type. Allowed: ")]
    [InlineData("user", "cover.png", "image/svg+xml", "Invalid content type: image/svg+xml")]
    [InlineData("admin", "cover.svg", "image/svg+xml", "Invalid file type. Allowed: ")]
    [InlineData("admin", "cover.svg", "image/png", "Invalid file type. Allowed: ")]
    [InlineData("admin", "cover.png", "image/svg+xml", "Invalid content type: image/svg+xml")]
    public async Task UploadImage_RefusesAnSvg_With400_AndStoresNothing(string route, string fileName, string contentType, string expectedMessage)
    {
        var owner = _h.AddUser("owner", isAdmin: route == "admin");
        var listId = (await _h.SeedPlaylistAsync(owner)).Id!;
        await _h.SeedImageAsync(listId, "Primary");
        var before = _h.FolderSnapshot(listId);
        using var content = new MemoryStream(ScriptedSvg);
        var file = new FormFile(content, 0, content.Length, "file", fileName) { Headers = new HeaderDictionary(), ContentType = contentType };

        var result = route == "admin"
            ? (await _h.AdminController(owner).UploadImage(listId, file, "Primary")).Result
            : (await _h.UserController(owner).UploadImage(listId, file, "Primary")).Result;

        Assert.StartsWith("400 " + expectedMessage, UserSmartListControllerAuthorizationTests.Describe(result!));
        Assert.Equal(before, _h.FolderSnapshot(listId));
        Assert.Empty(_h.QueuedRefreshes());
    }

    // ---- Serving stored covers ----------------------------------------------------------------------------

    [Theory]
    [InlineData("primary.svg", "image/svg+xml", Guarded)]
    [InlineData("primary.SVG", "image/svg+xml", Guarded)]
    [InlineData("primary.png", "image/png", Unguarded)]
    [InlineData("primary.jpeg", "image/jpeg", Unguarded)]
    [InlineData("primary.ico", "image/x-icon", Unguarded)]
    [InlineData("primary.xyz", "application/octet-stream", Unguarded)]
    public void PrepareImageResponse_GivesTheContentType_AndGuardsOnlySvg(string fileName, string contentType, string guards)
    {
        var headers = new HeaderDictionary();

        Assert.Equal(contentType, SmartListImageService.PrepareImageResponse(Path.Combine("covers", fileName), headers));
        Assert.Equal(guards, Guards(headers));
    }

    /// <summary>
    /// The cover is written into the list's folder directly, as a version that still accepted SVG left it. The
    /// user route used to know only four types and sent the rest, SVG included, as application/octet-stream.
    /// </summary>
    [Theory]
    [InlineData("user", "primary.svg", "image/svg+xml", Guarded)]
    [InlineData("user", "primary.png", "image/png", Unguarded)]
    [InlineData("user", "primary.ico", "image/x-icon", Unguarded)]
    [InlineData("user", "primary.xyz", "application/octet-stream", Unguarded)]
    [InlineData("admin", "primary.svg", "image/svg+xml", Guarded)]
    [InlineData("admin", "primary.png", "image/png", Unguarded)]
    [InlineData("admin", "primary.ico", "image/x-icon", Unguarded)]
    [InlineData("admin", "primary.xyz", "application/octet-stream", Unguarded)]
    public async Task GetImageFile_ServesAStoredCover_AlikeOnBothRoutes(string route, string fileName, string contentType, string guards)
    {
        var listId = await ListWithStoredCoverAsync(fileName);
        var caller = _h.AddUser("viewer");
        ControllerBase controller = route == "admin" ? _h.AdminController(caller) : _h.UserController(caller);

        var result = controller is SmartListController admin
            ? admin.GetImageFile(listId, "Primary")
            : ((UserSmartListController)controller).GetImageFile(listId, "Primary");

        var file = Assert.IsType<PhysicalFileResult>(result);
        Assert.Equal(Path.Combine(_h.FileSystem.GetSmartListFolderPath(listId), fileName), file.FileName);
        Assert.Equal(contentType, file.ContentType);
        Assert.Equal(guards, Guards(controller.Response.Headers));
    }

    private async Task<string> ListWithStoredCoverAsync(string fileName)
    {
        var listId = (await _h.SeedPlaylistAsync(_h.AddUser("owner"))).Id!;
        var folder = _h.FileSystem.GetSmartListFolderPath(listId);
        Directory.CreateDirectory(folder);
        await File.WriteAllBytesAsync(Path.Combine(folder, fileName), ScriptedSvg);
        Assert.NotNull(await _h.Playlists.UpdateAsync(Guid.Parse(listId), latest => latest.SetCustomImage("Primary", fileName)));
        return listId;
    }

    private static string Guards(IHeaderDictionary headers)
        => string.Join(" | ", new[] { "Content-Disposition", "X-Content-Type-Options", "Content-Security-Policy" }
            .Select(name => name + ": " + headers[name]));
}
