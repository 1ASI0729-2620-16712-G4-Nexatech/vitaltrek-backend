using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MySql.Data.MySqlClient;
using VitalTrek.API.ExpeditionSetup.Application.ACL;
using VitalTrek.API.ExpeditionSetup.Application.Services;
using VitalTrek.API.ExpeditionSetup.Domain.Model.Aggregates;
using VitalTrek.API.ExpeditionSetup.Domain.Model.ValueObjects;
using VitalTrek.API.ExpeditionSetup.Infrastructure.Persistence.EntityFrameworkCore.Repositories;
using VitalTrek.API.FieldTracking.Application.ACL;
using VitalTrek.API.FieldTracking.Application.Services;
using VitalTrek.API.FieldTracking.Domain.Model.Aggregates;
using VitalTrek.API.FieldTracking.Domain.Model.Commands;
using VitalTrek.API.FieldTracking.Infrastructure.Persistence.EntityFrameworkCore.Repositories;
using VitalTrek.API.IncidentResponse.Domain.Model.Aggregates;
using VitalTrek.API.Shared.Domain.Repositories;
using VitalTrek.API.Shared.Infrastructure.Persistence.EntityFrameworkCore.Configuration;
using VitalTrek.API.Shared.Infrastructure.Persistence.EntityFrameworkCore.Repositories;
using VitalTrek.API.Tests.FieldTracking;
using VitalTrek.API.Tests.Support;
using VitalTrek.API.TourClosure.Application.Internal.CommandServices;
using VitalTrek.API.TourClosure.Application.Model;
using VitalTrek.API.TourClosure.Domain.Model.Aggregates;
using VitalTrek.API.TourClosure.Domain.Model.Commands;
using VitalTrek.API.TourClosure.Infrastructure.Persistence.EntityFrameworkCore.Repositories;
using Xunit;

namespace VitalTrek.API.Tests.TourClosure;

public sealed class TourClosureMySqlTests
{
    private static CloseTourCommand CloseWith(string secondCondition = "maintenance") =>
        new(new TrackingStartData().Actor, 101, "", [new(70, "good"), new(71, secondCondition)], 0, false, false);

    [LocalMySqlFact]
    public async Task MigrationPreservesLegacySummariesAndDoesNotPartiallyUpgradeDuplicates()
    {
        await using var database = await LocalTrackingDatabase.CreateAsync(
            migration: "20261127171821_IncidentWorkflowIntegration");
        await using (var old = database.Open())
        {
            await old.Database.ExecuteSqlRawAsync("""
                INSERT INTO tour_summaries
                    (Id, AgencyId, ExpeditionGroupId, StartedAt, ClosedAt, TotalParticipants,
                     CheckpointsReached, AlertsRaised, IncidentsReported, Notes, Status)
                VALUES (80, 1, 101, UTC_TIMESTAMP(), UTC_TIMESTAMP(), 2, 1, 0, 0, 'Legacy summary', 'Published'),
                       (81, 1, 101, UTC_TIMESTAMP(), UTC_TIMESTAMP(), 2, 1, 0, 0, 'Legacy duplicate', 'Draft');
                INSERT INTO tracking_sessions (agency_id, expedition_group_id, started_at, status)
                VALUES (1, 101, UTC_TIMESTAMP(), 'completed');
                INSERT INTO incidents (session_id, agency_id, expedition_group_id, reported_at, incident_type,
                    severity, description, status)
                VALUES (LAST_INSERT_ID(), 1, 101, UTC_TIMESTAMP(), 'medical', 'high', 'Legacy incident', 'confirmed');
                INSERT INTO incident_notifications (incident_id, agency_id, recipient_type, requested_at,
                    channel, status, notification_id, attempt_count, last_error_code)
                VALUES (LAST_INSERT_ID(), 1, 'agency_staff', UTC_TIMESTAMP(), 'email', 'pending', UUID(), 1,
                        'provider_not_configured'),
                       (LAST_INSERT_ID(), 1, 'agency_staff', UTC_TIMESTAMP(), 'email', 'pending', UUID(), 1,
                        'provider_timeout');
                """);
            var error = await Assert.ThrowsAsync<MySqlException>(() => old.Database.MigrateAsync());
            Assert.Equal(1062, error.Number);
        }

        await using (var connection = new MySqlConnection(database.ConnectionString))
        {
            await connection.OpenAsync();
            await using var count = new MySqlCommand("SELECT COUNT(*) FROM tour_summaries;", connection);
            Assert.Equal(2L, Convert.ToInt64(await count.ExecuteScalarAsync()));
            await using var columns = new MySqlCommand("""
                SELECT COUNT(*) FROM information_schema.columns
                WHERE table_schema = DATABASE() AND table_name = 'tour_summaries' AND column_name = 'ClosedByUserId';
                """, connection);
            Assert.Equal(0L, Convert.ToInt64(await columns.ExecuteScalarAsync()));
        }

        await using var upgraded = database.Open();
        // This row belongs exclusively to the test fixture and simulates a manually reconciled duplicate.
        await upgraded.Database.ExecuteSqlRawAsync("DELETE FROM tour_summaries WHERE Id = 81;");
        await upgraded.Database.MigrateAsync();
        Assert.False(upgraded.Database.HasPendingModelChanges());
        var summary = Assert.Single(await upgraded.Set<TourSummary>().ToListAsync());
        Assert.Equal(80, summary.Id);
        Assert.Equal("Legacy summary", summary.Notes);
        Assert.Equal(1, summary.CheckpointsReached);
        Assert.Null(summary.ClosedByUserId);
        Assert.Empty(summary.GetConfirmedCheckpointIds());
        var notifications = await upgraded.Set<IncidentNotification>().ToDictionaryAsync(item => item.LastErrorCode!);
        Assert.Null(notifications["provider_not_configured"].FirstAttemptStartedAt);
        Assert.Equal(notifications["provider_timeout"].RequestedAt, notifications["provider_timeout"].FirstAttemptStartedAt);
    }

    [LocalMySqlFact]
    public async Task RejectsHistoricalSessionAndInvalidDevicesAndRollsBackEveryWriteOnCommitFailure()
    {
        await using var database = await LocalTrackingDatabase.CreateAsync();
        var historicalSessionId = await StartExpedition(database);
        var command = CloseWith();

        await using (var invalid = database.Open())
        {
            var service = Service(invalid);
            Assert.Equal(CloseTourStatus.TrackingSessionNotFound,
                (await service.CloseAsync(command with { TrackingSessionId = historicalSessionId })).Status);
            Assert.Equal(CloseTourStatus.InvalidReturns,
                (await service.CloseAsync(command with { Returns = [new(70, "good"), new(999, "lost")] })).Status);
            Assert.Equal(CloseTourStatus.InvalidReturns,
                (await service.CloseAsync(command with { Returns = [new(70, "good"), new(70, "lost")] })).Status);
        }

        var fault = new FailCommit();
        await using (var failing = database.Open(fault))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(failing).CloseAsync(command));
            Assert.True(fault.Reached);
            Assert.Empty(failing.ChangeTracker.Entries());
        }

        await using (var persisted = database.Open())
        {
            Assert.Equal(ExpeditionGroupStatus.Active, (await persisted.Set<ExpeditionGroup>().SingleAsync()).Status);
            Assert.Single(await persisted.Set<TrackingSession>().ToListAsync(), session => session.IsActive);
            Assert.All(await persisted.Set<WearableDevice>().ToListAsync(),
                device => Assert.Equal(WearableDeviceStatus.Assigned, device.Status));
            Assert.All(await persisted.Set<ParticipantPreparation>().ToListAsync(),
                preparation => Assert.Null(preparation.ReturnedAt));
            Assert.Empty(await persisted.Set<TourSummary>().ToListAsync());
        }

        await using var retry = database.Open();
        Assert.Equal(CloseTourStatus.Closed, (await Service(retry).CloseAsync(command)).Status);
        await VerifyClosed(database, WearableDeviceStatus.Maintenance);
    }

    [LocalMySqlFact]
    public async Task ConcurrentClosesReturnOneSummaryAndKeepLostEquipmentOutOfAvailableInventory()
    {
        await using var database = await LocalTrackingDatabase.CreateAsync();
        await StartExpedition(database);
        var command = CloseWith("lost");
        var barrier = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var arrivals = 0;
        async Task BeforeSave()
        {
            if (Interlocked.Increment(ref arrivals) == 2) barrier.TrySetResult();
            await barrier.Task.WaitAsync(TimeSpan.FromSeconds(20));
        }

        await using var first = database.Open();
        await using var second = database.Open();
        var results = await Task.WhenAll(
            Service(first, new CoordinatedSave(new UnitOfWork(first), BeforeSave)).CloseAsync(command),
            Service(second, new CoordinatedSave(new UnitOfWork(second), BeforeSave)).CloseAsync(command));
        Assert.Single(results, result => result.Status == CloseTourStatus.Closed);
        Assert.Single(results, result => result.Status == CloseTourStatus.AlreadyClosed);
        Assert.Equal(results[0].Summary!.Id, results[1].Summary!.Id);
        await VerifyClosed(database, WearableDeviceStatus.Lost);
    }

    private static async Task<int> StartExpedition(LocalTrackingDatabase database)
    {
        await using var context = database.Open();
        var startedAt = DateTimeOffset.UtcNow.AddHours(-1);
        var group = await context.Set<ExpeditionGroup>().SingleAsync();
        group.Start(startedAt);
        var oldSession = new TrackingSession(new StartTrackingSessionCommand(1, 101), startedAt.AddDays(-1));
        oldSession.End(startedAt.AddHours(-1));
        context.Add(oldSession);
        context.Add(new TrackingSession(new StartTrackingSessionCommand(1, 101), startedAt));
        await context.SaveChangesAsync();
        return oldSession.Id;
    }

    private static async Task VerifyClosed(LocalTrackingDatabase database, WearableDeviceStatus secondCondition)
    {
        await using var persisted = database.Open();
        var group = await persisted.Set<ExpeditionGroup>().SingleAsync();
        var summary = await persisted.Set<TourSummary>().SingleAsync();
        var sessions = await persisted.Set<TrackingSession>().OrderBy(session => session.StartedAt).ToListAsync();
        Assert.Equal(ExpeditionGroupStatus.Finished, group.Status);
        Assert.All(sessions, session => Assert.False(session.IsActive));
        Assert.Equal(group.FinishedAt, sessions[1].EndedAt);
        Assert.Equal(group.FinishedAt, summary.ClosedAt);
        Assert.Equal(2, summary.TotalParticipants);
        var devices = await persisted.Set<WearableDevice>().OrderBy(device => device.Id).ToListAsync();
        var preparations = await persisted.Set<ParticipantPreparation>().OrderBy(preparation => preparation.Id).ToListAsync();
        Assert.Equal(WearableDeviceStatus.Available, devices[0].Status);
        Assert.Equal(secondCondition, devices[1].Status);
        Assert.Equal(WearableDeviceStatus.Available, preparations[0].ReturnCondition);
        Assert.Equal(secondCondition, preparations[1].ReturnCondition);
        Assert.All(preparations, preparation =>
        {
            Assert.False(preparation.Activated);
            Assert.Equal(group.FinishedAt, preparation.ReturnedAt);
        });
    }

    private static TourSummaryCommandService Service(AppDbContext context, IUnitOfWork? unitOfWork = null)
    {
        var setup = new ExpeditionSetupContextFacade(new FieldGuideRepository(context),
            new ManifestEntryRepository(context), new ExpeditionGroupRepository(context),
            new CheckpointRepository(context), new ExpectedTimeWindowRepository(context),
            InterfaceStub<IExpeditionStartService>.Create((method, _) => throw new InvalidOperationException(method.Name)),
            new ParticipantPreparationRepository(context), new WearableDeviceRepository(context));
        var tracking = new FieldTrackingContextFacade(new TrackingSessionRepository(context), setup,
            InterfaceStub<ITelemetryRecordCommandService>.Create((method, _) => throw new InvalidOperationException(method.Name)));
        var dependencies = new TourClosureWorkflowData { TotalIncidentsCount = 0 };
        return new TourSummaryCommandService(new TourSummaryRepository(context), tracking, setup,
            dependencies.CheckpointSync(), dependencies.SafetyMonitoring(), dependencies.IncidentResponse(),
            unitOfWork ?? new UnitOfWork(context));
    }

    private sealed class CoordinatedSave(IUnitOfWork inner, Func<Task> beforeSave) : IUnitOfWork
    {
        public async Task CompleteAsync(CancellationToken cancellationToken = default)
        {
            await beforeSave();
            await inner.CompleteAsync(cancellationToken);
        }
        public void DiscardChanges() => inner.DiscardChanges();
    }

    private sealed class FailCommit : DbTransactionInterceptor
    {
        public bool Reached { get; private set; }
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            Reached = true;
            throw new InvalidOperationException("Injected failure before commit.");
        }
    }
}
