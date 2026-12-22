using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.Shared;

/// <summary>
/// The one-shot startup migration of the storage layouts older versions wrote - flat smartlists/{id}.json files,
/// the smartplaylists/ folder, and the smartlists/images/{id}/ folders - into one folder per list, run over a temp
/// data folder laid out the way those versions left it.
/// </summary>
public sealed class StorageMigrationHostedServiceTests : IDisposable
{
    private const string Marker = "smartlists/.migration_v2_complete";

    private readonly TempDataFolder _data = new();
    private readonly StorageMigrationHostedService _migration;

    public StorageMigrationHostedServiceTests()
    {
        _migration = new StorageMigrationHostedService(_data.Paths, NullLogger<StorageMigrationHostedService>.Instance);
    }

    public void Dispose() => _data.Dispose();

    [Fact]
    public async Task FlatConfigFiles_MoveIntoTheirListFolder()
    {
        var a = Guid.NewGuid().ToString();
        var b = Guid.NewGuid().ToString();
        _data.Write("smartlists/" + a + ".json", Config("A"));
        _data.Write("smartlists/" + b + ".json", Config("B"));
        _data.Write("smartlists/settings.json", "not a list");

        await _migration.StartAsync(CancellationToken.None);

        Assert.Equal(Config("A"), Read("smartlists/" + a + "/config.json"));
        Assert.Equal(Config("B"), Read("smartlists/" + b + "/config.json"));
        Assert.Equal(
            new[] { Marker, "smartlists/" + a + "/config.json", "smartlists/" + b + "/config.json", "smartlists/settings.json" }.Order(StringComparer.Ordinal),
            _data.Files());
        Assert.StartsWith("Migration completed at ", Read(Marker));
    }

    /// <summary>The smartplaylists/ folder of the oldest versions is emptied, and removed once only clutter is left.</summary>
    [Fact]
    public async Task LegacySmartPlaylistsFolder_IsMigratedAndRemoved()
    {
        var id = Guid.NewGuid().ToString();
        _data.Write("smartplaylists/" + id + ".json", Config("Legacy"));
        _data.Write("smartplaylists/.DS_Store", "");

        await _migration.StartAsync(CancellationToken.None);

        Assert.Equal(Config("Legacy"), Read("smartlists/" + id + "/config.json"));
        Assert.False(Directory.Exists(_data.PathOf("smartplaylists")));
    }

    [Fact]
    public async Task LegacySmartPlaylistsFolder_WithOtherFiles_IsKept()
    {
        var id = Guid.NewGuid().ToString();
        _data.Write("smartplaylists/" + id + ".json", Config("Legacy"));
        _data.Write("smartplaylists/readme.txt", "the user's own file");

        await _migration.StartAsync(CancellationToken.None);

        Assert.Equal(["smartplaylists/readme.txt"], _data.Files().Where(f => f.StartsWith("smartplaylists/", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task LegacyImageFolders_MoveIntoTheListFolder()
    {
        var id = Guid.NewGuid().ToString();
        _data.Write("smartlists/" + id + "/config.json", Config("Has images"));
        _data.Write("smartlists/images/" + id + "/primary.png", "primary");
        _data.Write("smartlists/images/" + id + "/backdrop.jpg", "backdrop");

        await _migration.StartAsync(CancellationToken.None);

        Assert.Equal("primary", Read("smartlists/" + id + "/primary.png"));
        Assert.Equal("backdrop", Read("smartlists/" + id + "/backdrop.jpg"));
        Assert.False(Directory.Exists(_data.PathOf("smartlists/images")));
    }

    [Fact]
    public async Task LegacyImagesFolder_WithAFolderThatIsNotAList_IsLeftAlone()
    {
        _data.Write("smartlists/images/thumbnails/primary.png", "not a list's");

        await _migration.StartAsync(CancellationToken.None);

        Assert.Equal("not a list's", Read("smartlists/images/thumbnails/primary.png"));
    }

    /// <summary>
    /// When a list already has its new-layout copy, that copy wins: the old file is dropped rather than written over
    /// it, for configs and images alike.
    /// </summary>
    [Fact]
    public async Task AlreadyMigratedList_KeepsItsNewCopy_AndDropsTheOldOne()
    {
        var id = Guid.NewGuid().ToString();
        _data.Write("smartlists/" + id + "/config.json", Config("Current"));
        _data.Write("smartlists/" + id + "/primary.png", "current image");
        _data.Write("smartlists/" + id + ".json", Config("Stale flat copy"));
        _data.Write("smartplaylists/" + id + ".json", Config("Stale legacy copy"));
        _data.Write("smartlists/images/" + id + "/primary.png", "stale image");

        await _migration.StartAsync(CancellationToken.None);

        Assert.Equal(
            new[] { Marker, "smartlists/" + id + "/config.json", "smartlists/" + id + "/primary.png" }.Order(StringComparer.Ordinal),
            _data.Files());
        Assert.Equal(Config("Current"), Read("smartlists/" + id + "/config.json"));
        Assert.Equal("current image", Read("smartlists/" + id + "/primary.png"));
    }

    /// <summary>The marker makes it one-shot: once written, files in an old layout are no longer touched.</summary>
    [Fact]
    public async Task Marker_MakesLaterStartsDoNothing()
    {
        await _migration.StartAsync(CancellationToken.None);
        var flat = _data.Write("smartlists/" + Guid.NewGuid() + ".json", Config("After"));

        await _migration.StartAsync(CancellationToken.None);

        Assert.True(File.Exists(flat));
    }

    [Fact]
    public async Task SecondRun_WithoutTheMarker_ChangesNothingMore()
    {
        var id = Guid.NewGuid().ToString();
        _data.Write("smartlists/" + id + ".json", Config("Once"));
        _data.Write("smartlists/images/" + id + "/logo.png", "logo");
        await _migration.StartAsync(CancellationToken.None);
        var afterFirst = Snapshot();
        File.Delete(_data.PathOf(Marker));

        await _migration.StartAsync(CancellationToken.None);

        Assert.Equal(
            afterFirst.Where(f => !f.Key.StartsWith(Marker, StringComparison.Ordinal)),
            Snapshot().Where(f => !f.Key.StartsWith(Marker, StringComparison.Ordinal)));
    }

    [Fact]
    public async Task NoSmartListsFolderYet_IsCreatedWithTheMarker()
    {
        await _migration.StartAsync(CancellationToken.None);

        Assert.Equal([Marker], _data.Files());
    }

    /// <summary>
    /// A list whose folder cannot be created (here a stray file already has the folder's name) is skipped, not lost:
    /// its old file stays where the stores still read it, and the other lists are migrated.
    /// </summary>
    [Fact]
    public async Task OneListFailing_KeepsItsOldFile_AndMigratesTheRest()
    {
        var blocked = Guid.NewGuid().ToString();
        var fine = Guid.NewGuid().ToString();
        _data.Write("smartlists/" + blocked, "a stray file where the list folder should go");
        _data.Write("smartlists/" + blocked + ".json", Config("Blocked"));
        _data.Write("smartlists/" + fine + ".json", Config("Fine"));

        await _migration.StartAsync(CancellationToken.None);

        Assert.Equal(Config("Blocked"), Read("smartlists/" + blocked + ".json"));
        Assert.Equal(Config("Fine"), Read("smartlists/" + fine + "/config.json"));
    }

    [Fact]
    public async Task Cancelled_Throws_AndWritesNoMarker()
    {
        _data.Write("smartlists/" + Guid.NewGuid() + ".json", Config("Pending"));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _migration.StartAsync(cancelled.Token));

        Assert.False(File.Exists(_data.PathOf(Marker)));
    }

    [Fact]
    public async Task Stop_IsANoOp()
    {
        await _migration.StopAsync(CancellationToken.None);

        Assert.Empty(_data.Files());
    }

    private static string Config(string name) => "{ \"Type\": \"Playlist\", \"Name\": \"" + name + "\" }";

    private string Read(string relativePath) => File.ReadAllText(_data.PathOf(relativePath));

    private Dictionary<string, string> Snapshot()
        => _data.Files().ToDictionary(f => f, Read);
}
