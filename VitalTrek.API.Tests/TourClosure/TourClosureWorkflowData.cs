using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using VitalTrek.API.CheckpointSync.Interfaces.ACL;
using VitalTrek.API.CheckpointSync.Interfaces.ACL.Resources;
using VitalTrek.API.ExpeditionSetup.Interfaces.ACL;
using VitalTrek.API.ExpeditionSetup.Interfaces.ACL.Resources;
using VitalTrek.API.FieldTracking.Interfaces.ACL;
using VitalTrek.API.FieldTracking.Interfaces.ACL.Resources;
using VitalTrek.API.IAM.Domain.Model.Aggregates;
using VitalTrek.API.IAM.Domain.Model.ValueObjects;
using VitalTrek.API.IAM.Interfaces.ACL;
using VitalTrek.API.IAM.Interfaces.ACL.Resources;
using VitalTrek.API.IncidentResponse.Interfaces.ACL;
using VitalTrek.API.IncidentResponse.Interfaces.ACL.Resources;
using VitalTrek.API.SafetyMonitoring.Interfaces.ACL;
using VitalTrek.API.Shared.Domain.Repositories;
using VitalTrek.API.Tests.Support;
using VitalTrek.API.TourClosure.Domain.Model.Aggregates;
using VitalTrek.API.TourClosure.Domain.Repositories;

namespace VitalTrek.API.Tests.TourClosure;

internal sealed class TourClosureWorkflowData
{
    public const int Admin = 1;
    public const int GuideA = 2;
    public const int GuideB = 3;
    public const int Tourist = 4;
    public const int OtherAgencyAdmin = 5;

    public const int Group101 = 101;
    public const int Group102 = 102;
    public const int Group201 = 201;

    public const int Session11 = 11;
    public const int Session12 = 12;
    public const int Session21 = 21;

    public readonly User[] Users =
    [
        WithId(new User(new Username("admin@vitaltrek.test"), "test-hash", "Administrator", Role.OperationsAdministrator, 1), Admin),
        WithId(new User(new Username("guide-a@vitaltrek.test"), "test-hash", "Guide A", Role.FieldGuide, 1, 10), GuideA),
        WithId(new User(new Username("guide-b@vitaltrek.test"), "test-hash", "Guide B", Role.FieldGuide, 1, 20), GuideB),
        WithId(new User(new Username("tourist@vitaltrek.test"), "test-hash", "Tourist", Role.AdventureTourist, 1, identityDocument: "70123456"), Tourist),
        WithId(new User(new Username("admin@other.test"), "test-hash", "Other agency", Role.OperationsAdministrator, 2), OtherAgencyAdmin)
    ];

    public InMemoryTourSummaryRepository Summaries { get; } = new();
    public InMemoryUnitOfWork UnitOfWork { get; } = new();

    public bool HasActiveAlerts { get; set; }
    public bool HasOpenIncidents { get; set; }
    public bool RejectReturns { get; set; }
    public int ExpeditionClosureStages { get; private set; }
    public int ParticipantCount { get; set; } = 4;
    public IReadOnlyList<ConfirmedCheckpointPassage> ConfirmedPassages { get; set; } =
    [
        new(1, 10, DateTimeOffset.UtcNow.AddMinutes(-50), DateTimeOffset.UtcNow.AddMinutes(-49)),
        new(1, 10, DateTimeOffset.UtcNow.AddMinutes(-45), DateTimeOffset.UtcNow.AddMinutes(-44)),
        new(2, 10, DateTimeOffset.UtcNow.AddMinutes(-20), DateTimeOffset.UtcNow.AddMinutes(-19))
    ];
    public int AlertsRaisedCount { get; set; } = 2;
    public int AcknowledgedAlertCount { get; set; }
    public int TotalIncidentsCount { get; set; } = 1;

    private readonly Dictionary<int, (int AgencyId, int GroupId, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, bool IsActive)> _sessions = new()
    {
        [Session11] = (1, Group101, DateTimeOffset.UtcNow.AddHours(-2), null, true),
        [Session12] = (1, Group102, DateTimeOffset.UtcNow.AddHours(-3), null, true),
        [Session21] = (2, Group201, DateTimeOffset.UtcNow.AddHours(-1), null, true)
    };

    public IIamContextFacade Iam() => InterfaceStub<IIamContextFacade>.Create((method, args) => method.Name switch
    {
        nameof(IIamContextFacade.FetchAgencyIdByUserId) => Task.FromResult(
            Users.FirstOrDefault(u => u.Id == (int)args[0]!)?.AgencyId ?? 0),
        nameof(IIamContextFacade.FetchFieldGuideIdByUserId) => Task.FromResult(
            Users.FirstOrDefault(u => u.Id == (int)args[0]!)?.FieldGuideId),
        nameof(IIamContextFacade.FetchIdentityDocumentByUserId) => Task.FromResult(
            Users.FirstOrDefault(u => u.Id == (int)args[0]!)?.IdentityDocument),
        nameof(IIamContextFacade.IsAgencyStaffEmail) => Task.FromResult(
            Users.Any(u => u.AgencyId == (int)args[0]! &&
                u.Username.Value.Equals((string)args[1]!, StringComparison.OrdinalIgnoreCase) &&
                u.Role != Role.AdventureTourist)),
        _ => throw new InvalidOperationException($"Unexpected call to IIamContextFacade.{method.Name}")
    });

    public IExpeditionSetupContextFacade ExpeditionSetup() => InterfaceStub<IExpeditionSetupContextFacade>.Create((method, args) => method.Name switch
    {
        nameof(IExpeditionSetupContextFacade.CanAccessExpeditionGroup) => Task.FromResult(
            CanAccessGroup((AuthenticatedActor)args[0]!, (int)args[1]!)),
        nameof(IExpeditionSetupContextFacade.FindAccessibleExpeditionGroupIds) => Task.FromResult<IReadOnlyCollection<int>>(
            GetAccessibleGroups((AuthenticatedActor)args[0]!)),
        nameof(IExpeditionSetupContextFacade.FindTrackingProgressContext) => Task.FromResult(
            CanAccessGroup((AuthenticatedActor)args[0]!, (int)args[1]!)
                ? new TrackingProgressContext(1, 10,
                    [new(1, 1, "First"), new(2, 2, "Second"), new(3, 3, "Third")],
                    Enumerable.Range(1, ParticipantCount).ToArray())
                : null),
        nameof(IExpeditionSetupContextFacade.StageExpeditionClosureAsync) => Task.FromResult(StageExpeditionClosure()),
        _ => throw new InvalidOperationException($"Unexpected call to IExpeditionSetupContextFacade.{method.Name}")
    });

    public IFieldTrackingContextFacade FieldTracking() => InterfaceStub<IFieldTrackingContextFacade>.Create((method, args) => method.Name switch
    {
        nameof(IFieldTrackingContextFacade.FindSessionForGroupAsync) => Task.FromResult(
            FindSessionSnapshot((int)args[0]!, (int)args[1]!, (int?)args[2])),
        nameof(IFieldTrackingContextFacade.StageSessionEndAsync) => Task.FromResult(
            StageSessionEnd((int)args[1]!, (DateTimeOffset)args[2]!)),
        _ => throw new InvalidOperationException($"Unexpected call to IFieldTrackingContextFacade.{method.Name}")
    });

    public ICheckpointSyncContextFacade CheckpointSync() => InterfaceStub<ICheckpointSyncContextFacade>.Create((method, args) => method.Name switch
    {
        nameof(ICheckpointSyncContextFacade.FindConfirmedPassagesAsync) => Task.FromResult(ConfirmedPassages),
        _ => throw new InvalidOperationException($"Unexpected call to ICheckpointSyncContextFacade.{method.Name}")
    });

    public ISafetyMonitoringContextFacade SafetyMonitoring() => InterfaceStub<ISafetyMonitoringContextFacade>.Create((method, args) => method.Name switch
    {
        nameof(ISafetyMonitoringContextFacade.HasActiveAlertsForSessionAsync) => Task.FromResult(HasActiveAlerts),
        nameof(ISafetyMonitoringContextFacade.GetSessionClosureAlertsAsync) =>
            Task.FromResult((AlertsRaisedCount, HasActiveAlerts ? 1 : 0, AcknowledgedAlertCount)),
        _ => throw new InvalidOperationException($"Unexpected call to ISafetyMonitoringContextFacade.{method.Name}")
    });

    public IIncidentResponseContextFacade IncidentResponse() => InterfaceStub<IIncidentResponseContextFacade>.Create((method, args) => method.Name switch
    {
        nameof(IIncidentResponseContextFacade.HasOpenIncidentsForSessionAsync) => Task.FromResult(HasOpenIncidents),
        nameof(IIncidentResponseContextFacade.GetSessionIncidentOverviewAsync) => Task.FromResult(
            new SessionIncidentOverview(
                TotalIncidents: TotalIncidentsCount,
                OpenIncidents: HasOpenIncidents ? Math.Max(1, TotalIncidentsCount) : 0,
                EmergencyIncidents: 0,
                DismissedIncidents: 0,
                EvacuationActions: 0,
                OpenIncidentIds: HasOpenIncidents ? [901] : [])),
        _ => throw new InvalidOperationException($"Unexpected call to IIncidentResponseContextFacade.{method.Name}")
    });

    private TrackingSessionSnapshot? FindSessionSnapshot(int agencyId, int groupId, int? sessionId)
    {
        if (sessionId.HasValue)
        {
            if (_sessions.TryGetValue(sessionId.Value, out var s) && s.AgencyId == agencyId && s.GroupId == groupId)
                return new TrackingSessionSnapshot(sessionId.Value, s.AgencyId, s.GroupId, s.StartedAt, s.EndedAt, s.IsActive);
            return null;
        }

        var match = _sessions.FirstOrDefault(kv => kv.Value.AgencyId == agencyId && kv.Value.GroupId == groupId);
        return match.Key == 0
            ? null
            : new TrackingSessionSnapshot(match.Key, match.Value.AgencyId, match.Value.GroupId, match.Value.StartedAt, match.Value.EndedAt, match.Value.IsActive);
    }

    private bool StageSessionEnd(int sessionId, DateTimeOffset endedAt)
    {
        if (!_sessions.TryGetValue(sessionId, out var s)) return false;
        _sessions[sessionId] = (s.AgencyId, s.GroupId, s.StartedAt, endedAt, false);
        return true;
    }

    private ExpeditionClosureStatus StageExpeditionClosure()
    {
        if (RejectReturns) return ExpeditionClosureStatus.InvalidReturns;
        ExpeditionClosureStages++;
        return ExpeditionClosureStatus.Staged;
    }

    private static bool CanAccessGroup(AuthenticatedActor actor, int groupId)
    {
        if (actor.RoleCode == Role.OperationsAdministrator.ToCode())
            return actor.AgencyId == 1 ? groupId is Group101 or Group102 : groupId == Group201;
        if (actor.RoleCode == Role.FieldGuide.ToCode())
            return actor.FieldGuideId == 10 ? groupId == Group101 : actor.FieldGuideId == 20 && groupId == Group102;
        if (actor.RoleCode == Role.AdventureTourist.ToCode())
            return actor.AgencyId == 1 && actor.IdentityDocument == "70123456" && groupId == Group101;
        return false;
    }

    private static IReadOnlyList<int> GetAccessibleGroups(AuthenticatedActor actor)
    {
        if (actor.RoleCode == Role.OperationsAdministrator.ToCode())
            return actor.AgencyId == 1 ? [Group101, Group102] : [Group201];
        if (actor.RoleCode == Role.FieldGuide.ToCode())
            return actor.FieldGuideId == 10 ? [Group101] : actor.FieldGuideId == 20 ? [Group102] : [];
        return [];
    }

    private static User WithId(User user, int id)
    {
        var prop = typeof(User).GetProperty("Id", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        prop!.SetValue(user, id);
        return user;
    }
}

internal sealed class InMemoryTourSummaryRepository : ITourSummaryRepository
{
    private readonly ConcurrentDictionary<int, TourSummary> _items = new();
    private int _seq;

    public Task<TourSummary?> FindByIdAsync(int id, CancellationToken cancellationToken = default) =>
        Task.FromResult(_items.TryGetValue(id, out var s) ? s : null);

    public Task<IEnumerable<TourSummary>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IEnumerable<TourSummary>>(_items.Values.OrderBy(x => x.Id).ToArray());

    public void Update(TourSummary entity) => _items[entity.Id] = entity;

    public void Remove(TourSummary entity) => _items.TryRemove(entity.Id, out _);

    public Task AddAsync(TourSummary entity, CancellationToken cancellationToken = default)
    {
        var id = Interlocked.Increment(ref _seq);
        var prop = typeof(TourSummary).GetProperty("Id", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        prop!.SetValue(entity, id);
        _items[id] = entity;
        return Task.CompletedTask;
    }

    public Task<TourSummary?> FindByExpeditionGroupIdAsync(int agencyId, int expeditionGroupId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(_items.Values.FirstOrDefault(x => x.AgencyId == agencyId && x.ExpeditionGroupId == expeditionGroupId));

    public Task<IEnumerable<TourSummary>> FindByAgencyIdAsync(int agencyId) =>
        Task.FromResult<IEnumerable<TourSummary>>(_items.Values.Where(x => x.AgencyId == agencyId).OrderBy(x => x.Id).ToArray());
}

internal sealed class InMemoryUnitOfWork : IUnitOfWork
{
    public int CompleteCallCount { get; private set; }
    public int DiscardCallCount { get; private set; }

    public Task CompleteAsync(CancellationToken cancellationToken = default)
    {
        CompleteCallCount++;
        return Task.CompletedTask;
    }

    public void DiscardChanges()
    {
        DiscardCallCount++;
    }
}
