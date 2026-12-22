using System.IO.Compression;
using Jellyfin.Plugin.SmartLists.Core.Constants;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Services.Collections;
using Jellyfin.Plugin.SmartLists.Services.Playlists;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.Shared;

/// <summary>
/// The backup service over a temp data folder: what a backup zip contains, which file names the download and
/// delete endpoints accept, and which old backups retention deletes.
///
/// <c>Plugin.Instance</c> is null in tests, so <see cref="BackupService.GetBackupDirectory"/> always answers the
/// default {DataPath}/smartlists/backups; the configured custom backup path cannot be reached from here.
/// </summary>
public sealed class BackupServiceTests : IDisposable
{
    private readonly TempDataFolder _data = new();
    private readonly SmartListFileSystem _fileSystem;
    private readonly BackupService _backups;

    public BackupServiceTests()
    {
        _fileSystem = new SmartListFileSystem(_data.Paths);
        _backups = new BackupService(_fileSystem, NullLogger<BackupService>.Instance);
    }

    public void Dispose() => _data.Dispose();

    private string BackupDir => Path.Combine(_data.SmartListsPath, "backups");

    [Fact]
    public void BackupDirectory_WithoutPluginConfiguration_IsTheBackupsFolderNextToTheLists()
    {
        Assert.Equal(BackupDir, _backups.GetBackupDirectory());
    }

    /// <summary>
    /// Each list's config.json and its images go in under the list's id; half-written .tmp files do not, and
    /// nothing outside the list folders (the backups folder itself included) is picked up.
    /// </summary>
    [Fact]
    public async Task Backup_HoldsEachListsConfigAndImages_AndNothingElse()
    {
        var playlist = await new PlaylistStore(_fileSystem).SaveAsync(new SmartPlaylistDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Playlist",
            MediaTypes = [MediaTypes.Movie],
            UserPlaylists = [new SmartPlaylistDto.UserPlaylistMapping { UserId = Guid.NewGuid().ToString("N") }],
        });
        var collection = await new CollectionStore(_fileSystem).SaveAsync(new SmartCollectionDto
        {
            Id = Guid.NewGuid().ToString(),
            Name = "Collection",
            MediaTypes = [MediaTypes.Movie],
        });
        _data.Write("smartlists/" + playlist.Id + "/primary.png", "png-bytes");
        _data.Write("smartlists/" + playlist.Id + "/config.json.tmp", "half-written");
        _data.Write("smartlists/" + collection.Id + "/backdrop.jpg.TMP", "half-written");
        _data.Write("smartlists/backups/smartlists_backup_20200101_000000.zip", "an older backup");
        _data.Write("smartlists/.migration_v2_complete", "marker");

        var result = await _backups.CreateBackupAsync();

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(2, result.ListCount);
        Assert.Matches(@"^smartlists_backup_\d{8}_\d{6}\.zip$", result.Filename);
        Assert.Equal(Path.Combine(BackupDir, result.Filename!), result.FilePath);

        using var zip = ZipFile.OpenRead(result.FilePath!);
        Assert.Equal(
            new[] { collection.Id + "/config.json", playlist.Id + "/config.json", playlist.Id + "/primary.png" }.Order(StringComparer.Ordinal),
            zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal));
        Assert.Equal(
            File.ReadAllText(Path.Combine(_data.SmartListsPath, playlist.Id!, "config.json")),
            ReadEntry(zip, playlist.Id + "/config.json"));
        Assert.Equal("png-bytes", ReadEntry(zip, playlist.Id + "/primary.png"));
    }

    [Fact]
    public async Task Backup_WithNoLists_IsAnEmptyZip()
    {
        var result = await _backups.CreateBackupAsync();

        Assert.True(result.Success);
        Assert.Equal(0, result.ListCount);
        Assert.Equal(0, _backups.CountListsInBackup(result.FilePath!));
    }

    /// <summary>
    /// A backup that silently left out a list would be trusted on restore, so a list file that fails to load makes
    /// the backup fail, and no partial zip is left behind.
    /// </summary>
    [Fact]
    public async Task Backup_WhenAListFileFailsToLoad_FailsAndLeavesNoZip()
    {
        _data.Write("smartlists/" + Guid.NewGuid() + "/config.json", "{ not json");

        var result = await _backups.CreateBackupAsync();

        Assert.False(result.Success);
        Assert.Contains("1 smart list file(s) failed to load", result.ErrorMessage);
        Assert.Null(result.Filename);
        Assert.Empty(Directory.GetFiles(BackupDir));
    }

    [Fact]
    public async Task Backup_Cancelled_Throws()
    {
        _data.Write("smartlists/" + Guid.NewGuid() + "/config.json", "{ \"Type\": \"Playlist\", \"Name\": \"x\" }");
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _backups.CreateBackupAsync(cancelled.Token));
    }

    [Fact]
    public void BackupFiles_ListsOnlyBackupZips_NewestFirst_WithTheirListCounts()
    {
        WriteBackup("smartlists_backup_20240101_000000.zip", DateTime.UtcNow.AddDays(-3), "a/config.json");
        WriteBackup("smartlists_backup_20240301_000000.zip", DateTime.UtcNow.AddDays(-1), "a/config.json", "b/config.json", "b/primary.png");
        _data.Write("smartlists/backups/smartlists_backup_20240201_000000.zip", "not a zip");
        File.SetLastWriteTimeUtc(Path.Combine(BackupDir, "smartlists_backup_20240201_000000.zip"), DateTime.UtcNow.AddDays(-2));
        _data.Write("smartlists/backups/holiday-photos.zip", "unrelated");
        _data.Write("smartlists/backups/smartlists_backup_notes.txt", "unrelated");

        var files = _backups.GetBackupFiles();

        Assert.Equal(
            ["smartlists_backup_20240301_000000.zip", "smartlists_backup_20240201_000000.zip", "smartlists_backup_20240101_000000.zip"],
            files.Select(f => f.Filename));
        Assert.Equal([2, -1, 1], files.Select(f => f.ListCount));
        Assert.All(files, f => Assert.True(f.SizeBytes > 0));
    }

    [Fact]
    public void BackupFiles_WithoutABackupsFolder_IsEmpty()
    {
        Assert.Empty(_backups.GetBackupFiles());
    }

    [Fact]
    public void BackupFilePath_AcceptsAnExistingBackupName()
    {
        WriteBackup("smartlists_backup_20240101_000000.zip", DateTime.UtcNow);

        Assert.Equal(Path.Combine(BackupDir, "smartlists_backup_20240101_000000.zip"), _backups.GetBackupFilePath("smartlists_backup_20240101_000000.zip"));
        Assert.Null(_backups.GetBackupFilePath("smartlists_backup_20240102_000000.zip"));
    }

    /// <summary>
    /// The name comes from the request, so anything that could leave the backups folder, or name a file that is not
    /// a backup, is refused even when such a file exists.
    /// </summary>
    [Theory]
    [InlineData("../smartlists_backup_outside.zip")]
    [InlineData("smartlists_backup_../outside.zip")]
    [InlineData("smartlists_backup_..zip")]
    [InlineData("smartlists_backup_sub/inner.zip")]
    [InlineData("smartlists_backup_sub\\inner.zip")]
    [InlineData("other_backup.zip")]
    [InlineData("smartlists_backup_20240101_000000.zip.exe")]
    [InlineData("smartlists_backup_20240101_000000")]
    [InlineData("")]
    [InlineData("   ")]
    public void BackupFilePath_RefusesNamesThatAreNotPlainBackupNames(string name)
    {
        _data.Write("smartlists/smartlists_backup_outside.zip", "outside the backups folder");
        _data.Write("smartlists/backups/smartlists_backup_sub/inner.zip", "in a subfolder");
        _data.Write("smartlists/backups/smartlists_backup_..zip", "odd but inside");
        _data.Write("smartlists/backups/other_backup.zip", "not ours");

        Assert.Null(_backups.GetBackupFilePath(name));
        Assert.False(_backups.DeleteBackup(name));
        Assert.Equal(4, _data.Files().Count);
    }

    [Fact]
    public void DeleteBackup_DeletesThatBackupOnly()
    {
        WriteBackup("smartlists_backup_20240101_000000.zip", DateTime.UtcNow);
        WriteBackup("smartlists_backup_20240102_000000.zip", DateTime.UtcNow);

        Assert.True(_backups.DeleteBackup("smartlists_backup_20240101_000000.zip"));
        Assert.False(_backups.DeleteBackup("smartlists_backup_20240101_000000.zip"));

        Assert.Equal(["smartlists/backups/smartlists_backup_20240102_000000.zip"], _data.Files());
    }

    /// <summary>
    /// Retention keeps the newest backups by last-write time - not by the date in the name - and never touches a
    /// file that is not a backup zip.
    /// </summary>
    [Fact]
    public void Retention_DeletesTheOldestBackupsBeyondTheCount()
    {
        var now = DateTime.UtcNow;
        WriteBackup("smartlists_backup_20240105_000000.zip", now.AddDays(-5));
        WriteBackup("smartlists_backup_20240101_000000.zip", now.AddDays(-1));
        WriteBackup("smartlists_backup_20240103_000000.zip", now.AddDays(-3));
        WriteBackup("smartlists_backup_20240104_000000.zip", now.AddDays(-4));
        WriteBackup("smartlists_backup_20240102_000000.zip", now.AddDays(-2));
        _data.Write("smartlists/backups/holiday-photos.zip", "unrelated");
        File.SetLastWriteTimeUtc(Path.Combine(BackupDir, "holiday-photos.zip"), now.AddDays(-30));

        _backups.CleanupOldBackups(2);

        Assert.Equal(
            [
                "smartlists/backups/holiday-photos.zip",
                "smartlists/backups/smartlists_backup_20240101_000000.zip",
                "smartlists/backups/smartlists_backup_20240102_000000.zip",
            ],
            _data.Files());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(3)]
    [InlineData(10)]
    public void Retention_ZeroOrNegativeOrNotExceeded_DeletesNothing(int retention)
    {
        WriteBackup("smartlists_backup_20240101_000000.zip", DateTime.UtcNow.AddDays(-3));
        WriteBackup("smartlists_backup_20240102_000000.zip", DateTime.UtcNow.AddDays(-2));
        WriteBackup("smartlists_backup_20240103_000000.zip", DateTime.UtcNow.AddDays(-1));

        _backups.CleanupOldBackups(retention);

        Assert.Equal(3, _data.Files().Count);
    }

    [Fact]
    public void Retention_WithoutABackupsFolder_DoesNothing()
    {
        _backups.CleanupOldBackups(1);

        Assert.False(Directory.Exists(BackupDir));
    }

    /// <summary>
    /// Only entries named exactly config.json (at the root or as a file in a folder) are lists; images and
    /// look-alike names are not. The caller's stream is left open.
    /// </summary>
    [Fact]
    public void CountLists_CountsConfigJsonEntriesOnly()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var name in new[] { "a/config.json", "B/CONFIG.JSON", "config.json", "a/primary.png", "c/myconfig.json", "c/config.json.bak" })
            {
                zip.CreateEntry(name);
            }
        }

        stream.Position = 0;
        Assert.Equal(3, BackupService.CountListsInBackupStream(stream));
        Assert.True(stream.CanRead);
    }

    [Fact]
    public void CountLists_NotAZip_IsMinusOne()
    {
        Assert.Equal(-1, BackupService.CountListsInBackupStream(new MemoryStream([1, 2, 3])));
        Assert.Equal(-1, _backups.CountListsInBackup(_data.PathOf("missing.zip")));
    }

    /// <summary>
    /// The configured backup path is ignored with a warning when it is clearly written for the other OS family;
    /// these two checks decide that.
    /// </summary>
    [Theory]
    [InlineData(@"C:\Backups", true)]
    [InlineData("d:/backups", true)]
    [InlineData("C:", false)]
    [InlineData("C:backups", false)]
    [InlineData(@"1:\Backups", false)]
    [InlineData("/var/backups", false)]
    [InlineData("backups", false)]
    [InlineData("", false)]
    public void WindowsStylePath_IsADriveLetterColonAndSeparator(string path, bool expected)
    {
        Assert.Equal(expected, BackupService.IsWindowsStylePath(path));
    }

    [Theory]
    [InlineData("/var/backups", true)]
    [InlineData("/", true)]
    [InlineData("backups/old", false)]
    [InlineData(@"C:\Backups", false)]
    [InlineData(@"\\server\share", false)]
    [InlineData("", false)]
    public void UnixStyleAbsolutePath_StartsWithASlash(string path, bool expected)
    {
        Assert.Equal(expected, BackupService.IsUnixStyleAbsolutePath(path));
    }

    private void WriteBackup(string name, DateTime lastWriteUtc, params string[] entries)
    {
        Directory.CreateDirectory(BackupDir);
        var path = Path.Combine(BackupDir, name);
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            foreach (var entry in entries)
            {
                using var writer = new StreamWriter(zip.CreateEntry(entry).Open());
                writer.Write("{}");
            }
        }

        File.SetLastWriteTimeUtc(path, lastWriteUtc);
    }

    private static string ReadEntry(ZipArchive zip, string name)
    {
        using var reader = new StreamReader(zip.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }
}
