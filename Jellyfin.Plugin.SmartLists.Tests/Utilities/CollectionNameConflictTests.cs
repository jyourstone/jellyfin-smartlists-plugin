using Jellyfin.Plugin.SmartLists.Core.Constants;
using Jellyfin.Plugin.SmartLists.Core.Models;
using Jellyfin.Plugin.SmartLists.Services.Collections;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Jellyfin.Plugin.SmartLists.Tests.Support;
using Jellyfin.Plugin.SmartLists.Utilities;

namespace Jellyfin.Plugin.SmartLists.Tests.Utilities;

/// <summary>
/// Two collections whose Jellyfin names land on the same folder would share it, so create, rename and conversion all
/// refuse a name that collides with another collection - but never with the collection being saved itself.
/// Collections are formatted with the default " [Smart]" suffix, as <c>Plugin.Instance</c> is null here.
/// </summary>
public sealed class CollectionNameConflictTests : IDisposable
{
    private readonly TempDataFolder _data = new();
    private readonly CollectionStore _store;

    public CollectionNameConflictTests()
    {
        _store = new CollectionStore(new SmartListFileSystem(_data.Paths));
    }

    public void Dispose() => _data.Dispose();

    [Theory]
    [InlineData("Kids [Smart]")]
    [InlineData("KIDS [smart]")]
    public async Task SameFormattedName_IgnoringCase_Conflicts(string candidate)
    {
        var kids = await Save("Kids");
        await Save("Kids Classics");

        Assert.Equal(kids.Id, (await CollectionNameConflict.FindAsync(_store, candidate, null))?.Id);
    }

    /// <summary>Jellyfin replaces characters a folder name cannot hold, so "Rock: Live" and "Rock? Live" share a folder.</summary>
    [Fact]
    public async Task NamesThatOnlyDifferInCharactersJellyfinReplaces_Conflict()
    {
        var existing = await Save("Rock: Live");

        Assert.Equal(existing.Id, (await CollectionNameConflict.FindAsync(_store, "Rock? Live [Smart]", null))?.Id);
    }

    [Fact]
    public async Task DifferentName_DoesNotConflict()
    {
        await Save("Kids");

        Assert.Null(await CollectionNameConflict.FindAsync(_store, "Kids Classics [Smart]", null));
        Assert.Null(await CollectionNameConflict.FindAsync(_store, "Kids", null));
    }

    /// <summary>The list being saved is excluded by id, whichever GUID format the caller passes it in.</summary>
    [Theory]
    [InlineData("D")]
    [InlineData("N")]
    [InlineData("B")]
    public async Task TheListItself_NeverConflicts_WhateverItsIdFormat(string format)
    {
        var self = await Save("Rock: Live");

        Assert.Null(await CollectionNameConflict.FindAsync(_store, "Rock? Live [Smart]", Guid.Parse(self.Id!).ToString(format).ToUpperInvariant()));
    }

    /// <summary>An id that is not a GUID excludes nothing, so a malformed id cannot hide a real conflict.</summary>
    [Fact]
    public async Task UnparsableSelfId_ExcludesNothing()
    {
        var existing = await Save("Kids");

        Assert.Equal(existing.Id, (await CollectionNameConflict.FindAsync(_store, "Kids [Smart]", "not-a-guid"))?.Id);
        Assert.Equal(existing.Id, (await CollectionNameConflict.FindAsync(_store, "Kids [Smart]", ""))?.Id);
    }

    [Fact]
    public async Task EmptyStore_NoConflict_AndAStoreIsRequired()
    {
        Assert.Null(await CollectionNameConflict.FindAsync(_store, "Kids [Smart]", null));
        await Assert.ThrowsAsync<ArgumentNullException>(() => CollectionNameConflict.FindAsync(null!, "Kids [Smart]", null));
    }

    private Task<SmartCollectionDto> Save(string name)
        => _store.SaveAsync(new SmartCollectionDto { Id = Guid.NewGuid().ToString(), Name = name, MediaTypes = [MediaTypes.Movie] });
}
