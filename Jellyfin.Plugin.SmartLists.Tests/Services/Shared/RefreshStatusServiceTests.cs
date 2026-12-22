using Jellyfin.Plugin.SmartLists.Core.Enums;
using Jellyfin.Plugin.SmartLists.Services.Shared;
using Microsoft.Extensions.Logging.Abstractions;

namespace Jellyfin.Plugin.SmartLists.Tests.Services.Shared;

/// <summary>
/// The refresh status bookkeeping behind the status page: an operation per list while it runs, the last finished
/// refresh per list afterwards, and the statistics over those. Elapsed times come from a stopwatch, so the tests
/// assert on structure, ordering and arithmetic that holds whatever time passed, never on measured durations.
/// </summary>
public class RefreshStatusServiceTests
{
    private readonly RefreshStatusService _status = new(NullLogger<RefreshStatusService>.Instance);

    [Fact]
    public void Start_TracksTheOperation()
    {
        var before = DateTime.UtcNow;
        _status.StartOperation("list-1", "Rock", SmartListType.Playlist, RefreshTriggerType.Manual, totalItems: 40);

        var operation = Assert.Single(_status.GetOngoingOperations());
        Assert.Equal(("list-1", "Rock", SmartListType.Playlist, RefreshTriggerType.Manual, 40, 0),
            (operation.ListId, operation.ListName, operation.ListType, operation.TriggerType, operation.TotalItems, operation.ProcessedItems));
        Assert.InRange(operation.StartTime, before, DateTime.UtcNow);
        Assert.Null(operation.EstimatedTimeRemaining);
        Assert.True(_status.HasOngoingOperation("list-1"));
        Assert.NotNull(_status.GetElapsedTime("list-1"));
        Assert.False(_status.HasOngoingOperation("list-2"));
        Assert.Null(_status.GetElapsedTime("list-2"));
    }

    /// <summary>
    /// Starting a list that is already running replaces the old operation outright - its progress and its error do
    /// not carry over - and there is still only one operation for the list.
    /// </summary>
    [Fact]
    public void Start_AgainForTheSameList_ReplacesTheRunningOperation()
    {
        _status.StartOperation("list-1", "Old name", SmartListType.Playlist, RefreshTriggerType.Auto, totalItems: 10);
        _status.UpdateProgress("list-1", 7);
        _status.FailOperation("list-1", "first attempt failed");

        _status.StartOperation("list-1", "New name", SmartListType.Collection, RefreshTriggerType.Manual);

        var operation = Assert.Single(_status.GetOngoingOperations());
        Assert.Equal("New name", operation.ListName);
        Assert.Equal(SmartListType.Collection, operation.ListType);
        Assert.Equal(0, operation.ProcessedItems);
        Assert.Equal(0, operation.TotalItems);
        Assert.Null(operation.ErrorMessage);
    }

    [Fact]
    public void Progress_ZeroTotalKeepsTheKnownTotal_AndUnknownListsAreIgnored()
    {
        _status.StartOperation("list-1", "Rock", SmartListType.Playlist, RefreshTriggerType.Manual, totalItems: 50);

        _status.UpdateProgress("list-1", 10);
        Assert.Equal((10, 50), Progress("list-1"));

        _status.UpdateProgress("list-1", 20, totalItems: 80);
        Assert.Equal((20, 80), Progress("list-1"));

        _status.UpdateProgress("unknown", 5, 5);
        Assert.Single(_status.GetOngoingOperations());
    }

    /// <summary>
    /// The estimate in a snapshot is the snapshot's own elapsed time scaled by remaining/processed items - here 25 of
    /// 100 done, so three times the elapsed time - and there is none once everything (or more) is processed.
    /// </summary>
    [Fact]
    public void Snapshot_EstimatesTheRemainingTimeFromTheRateSoFar()
    {
        _status.StartOperation("list-1", "Rock", SmartListType.Playlist, RefreshTriggerType.Manual, totalItems: 100);
        _status.UpdateProgress("list-1", 25);
        SpinUntilTimeHasPassed("list-1");

        var operation = Assert.Single(_status.GetOngoingOperations());
        Assert.NotNull(operation.EstimatedTimeRemaining);
        Assert.Equal(operation.ElapsedTime.TotalMilliseconds * 3, operation.EstimatedTimeRemaining!.Value.TotalMilliseconds, 0.01);

        _status.UpdateProgress("list-1", 100);
        Assert.Null(Assert.Single(_status.GetOngoingOperations()).EstimatedTimeRemaining);

        _status.UpdateProgress("list-1", 120);
        Assert.Null(Assert.Single(_status.GetOngoingOperations()).EstimatedTimeRemaining);
    }

    /// <summary>A snapshot is a copy: changing it does not change the tracked operation, and its elapsed time is frozen.</summary>
    [Fact]
    public void Snapshot_IsACopy_WithAFrozenElapsedTime()
    {
        _status.StartOperation("list-1", "Rock", SmartListType.Playlist, RefreshTriggerType.Manual, totalItems: 10);
        var snapshot = Assert.Single(_status.GetOngoingOperations());
        var frozen = snapshot.ElapsedTime;

        snapshot.ProcessedItems = 9;
        snapshot.ListName = "Changed";
        SpinUntilTimeHasPassed("list-1");

        Assert.Equal(frozen, snapshot.ElapsedTime);
        Assert.Equal((0, 10), Progress("list-1"));
        Assert.Equal("Rock", Assert.Single(_status.GetOngoingOperations()).ListName);
    }

    [Fact]
    public void Operation_UpdateProgress_EstimatesOnlyWhileItemsRemain()
    {
        var operation = new RefreshOperation();

        operation.UpdateProgress(0, 10);
        Assert.Null(operation.EstimatedTimeRemaining);

        Assert.True(SpinWait.SpinUntil(() => operation.ElapsedTime >= TimeSpan.FromMilliseconds(1), TimeSpan.FromSeconds(5)), "stopwatch did not advance");
        operation.UpdateProgress(5, 10);
        Assert.NotNull(operation.EstimatedTimeRemaining);
        Assert.True(operation.EstimatedTimeRemaining > TimeSpan.Zero);

        operation.UpdateProgress(10, 10);
        Assert.Null(operation.EstimatedTimeRemaining);
        Assert.Equal((10, 10), (operation.ProcessedItems, operation.TotalItems));
    }

    [Fact]
    public void Complete_MovesTheOperationToHistory_WithTheCallersDuration()
    {
        _status.StartOperation("list-1", "Rock", SmartListType.Collection, RefreshTriggerType.Scheduled);
        var started = Assert.Single(_status.GetOngoingOperations()).StartTime;

        _status.CompleteOperation("list-1", success: true, TimeSpan.FromSeconds(12));

        Assert.Empty(_status.GetOngoingOperations());
        var entry = Assert.Single(_status.GetRefreshHistory());
        Assert.Equal(("list-1", "Rock", SmartListType.Collection, RefreshTriggerType.Scheduled, true, TimeSpan.FromSeconds(12)),
            (entry.ListId, entry.ListName, entry.ListType, entry.TriggerType, entry.Success, entry.Duration));
        Assert.Equal(started, entry.StartTime);
        Assert.True(entry.EndTime >= entry.StartTime);
        Assert.Null(entry.ErrorMessage);
    }

    /// <summary>An error recorded while running survives into history unless the completion brings its own.</summary>
    [Fact]
    public void Complete_KeepsTheRecordedError_UnlessGivenOne()
    {
        _status.StartOperation("a", "A", SmartListType.Playlist, RefreshTriggerType.Manual);
        _status.FailOperation("a", "recorded while running");
        _status.CompleteOperation("a", success: false, TimeSpan.Zero);

        _status.StartOperation("b", "B", SmartListType.Playlist, RefreshTriggerType.Manual);
        _status.FailOperation("b", "recorded while running");
        _status.CompleteOperation("b", success: false, TimeSpan.Zero, "given on completion");

        Assert.Equal("recorded while running", _status.GetListHistory("a")!.ErrorMessage);
        Assert.Equal("given on completion", _status.GetListHistory("b")!.ErrorMessage);
    }

    [Fact]
    public void Complete_OrFail_ForAListThatIsNotRunning_RecordsNothing()
    {
        _status.FailOperation("ghost", "nothing to fail");
        _status.CompleteOperation("ghost", success: true, TimeSpan.FromSeconds(1));

        Assert.Empty(_status.GetRefreshHistory());
        Assert.Null(_status.GetListHistory("ghost"));
    }

    /// <summary>History keeps the last refresh of each list only, so it grows with the number of lists, not runs.</summary>
    [Fact]
    public void History_KeepsOnlyTheLastRefreshPerList()
    {
        Run("a", success: false, seconds: 1);
        Run("a", success: true, seconds: 2);
        Run("b", success: true, seconds: 3);

        Assert.Equal(["a", "b"], _status.GetRefreshHistory().Select(h => h.ListId).Order(StringComparer.Ordinal));
        Assert.True(_status.GetListHistory("a")!.Success);
        Assert.Equal(TimeSpan.FromSeconds(2), _status.GetListHistory("a")!.Duration);
    }

    [Fact]
    public void History_ReturnsCopies()
    {
        Run("a", success: true, seconds: 1);

        _status.GetRefreshHistory()[0].Success = false;

        Assert.True(_status.GetRefreshHistory()[0].Success);
    }

    [Fact]
    public void Statistics_SummariseTheLastRefreshOfEachList()
    {
        Run("a", success: true, seconds: 2);
        Run("b", success: false, seconds: 4);
        Run("c", success: true, seconds: 9);
        _status.StartOperation("d", "D", SmartListType.Playlist, RefreshTriggerType.Manual);

        var stats = _status.GetStatistics();

        Assert.Equal(3, stats.TotalLists);
        Assert.Equal(1, stats.OngoingOperationsCount);
        Assert.Equal(0, stats.QueuedOperationsCount);
        Assert.Equal((2, 1), (stats.SuccessfulRefreshes, stats.FailedRefreshes));
        Assert.Equal(TimeSpan.FromSeconds(5), stats.AverageRefreshDuration);
        Assert.Equal(_status.GetRefreshHistory().Max(h => h.EndTime), stats.LastRefreshTime);
    }

    [Fact]
    public void Statistics_WithNoHistory_HaveNoAverageOrLastRefresh()
    {
        var stats = _status.GetStatistics();

        Assert.Equal(0, stats.TotalLists);
        Assert.Null(stats.AverageRefreshDuration);
        Assert.Null(stats.LastRefreshTime);
        Assert.Equal(0, _status.GetQueuedCount());
    }

    private void Run(string id, bool success, int seconds)
    {
        _status.StartOperation(id, id.ToUpperInvariant(), SmartListType.Playlist, RefreshTriggerType.Manual);
        _status.CompleteOperation(id, success, TimeSpan.FromSeconds(seconds));
    }

    private (int Processed, int Total) Progress(string id)
    {
        var operation = _status.GetOngoingOperations().Single(o => o.ListId == id);
        return (operation.ProcessedItems, operation.TotalItems);
    }

    /// <summary>Waits until the operation's stopwatch has moved, so a rate can be computed; no particular duration is assumed.</summary>
    private void SpinUntilTimeHasPassed(string id)
    {
        var start = _status.GetElapsedTime(id);
        Assert.NotNull(start);
        Assert.True(SpinWait.SpinUntil(() => _status.GetElapsedTime(id) > start && _status.GetElapsedTime(id) > TimeSpan.Zero, TimeSpan.FromSeconds(5)), "stopwatch did not advance");
    }
}
