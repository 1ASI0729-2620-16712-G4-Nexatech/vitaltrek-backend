using VitalTrek.API.FieldTracking.Domain.Repositories;
using VitalTrek.API.FieldTracking.Interfaces.ACL;
using VitalTrek.API.ExpeditionSetup.Interfaces.ACL;
using VitalTrek.API.FieldTracking.Application.Internal;
using VitalTrek.API.IAM.Interfaces.ACL.Resources;
using VitalTrek.API.FieldTracking.Domain.Model.ValueObjects;
using VitalTrek.API.FieldTracking.Application.Services;
using VitalTrek.API.FieldTracking.Application.Model;
using VitalTrek.API.FieldTracking.Application.Errors;
using VitalTrek.API.FieldTracking.Domain.Model.Commands;
using VitalTrek.API.FieldTracking.Interfaces.ACL.Resources;
using VitalTrek.API.Shared.Application.Patterns;
using VitalTrek.API.Shared.Domain.Repositories;

namespace VitalTrek.API.FieldTracking.Application.ACL;

public class FieldTrackingContextFacade(ITrackingSessionRepository trackingSessionRepository,
    IExpeditionSetupContextFacade expeditionSetupContextFacade,
    ITelemetryRecordCommandService telemetryRecordCommandService,
    ITelemetryRecordRepository? telemetryRecordRepository = null,
    IUnitOfWork? unitOfWork = null)
    : IFieldTrackingContextFacade
{
    public async Task<bool> CanReadSessionProgressAsync(AuthenticatedActor actor, int sessionId,
        CancellationToken cancellationToken = default)
    {
        if (!FieldTrackingAuthorization.CanReadProgress(actor, actor.AgencyId)) return false;
        var session = await trackingSessionRepository.FindByIdAndAgencyIdAsync(sessionId, actor.AgencyId, cancellationToken);
        return session is not null && await expeditionSetupContextFacade.CanAccessExpeditionGroup(actor,
            session.ExpeditionGroupId, cancellationToken);
    }

    public async Task<TelemetryReadingStageResult> StageTelemetryReadingAsync(AuthenticatedActor actor, int sessionId,
        TelemetryReadingInput reading, CancellationToken cancellationToken = default)
    {
        var entry = new TelemetryRecordEntry(reading.Latitude, reading.Longitude, reading.Altitude, reading.RecordedAt,
            reading.ClientRecordId, reading.HeartRate, reading.Battery, reading.DeviationMeters);
        var result = await telemetryRecordCommandService.StageReading(new StageTelemetryReadingCommand(actor.AgencyId,
                sessionId, reading.WearableDeviceId, entry), actor, cancellationToken);
        return result switch
        {
            Result<StagedTelemetryReading, ESubmitTelemetryBatchError>.Success success => new(reading.ClientRecordId,
                success.Value.IsDuplicate ? TelemetryReadingStageStatus.Duplicate : TelemetryReadingStageStatus.Accepted),
            Result<StagedTelemetryReading, ESubmitTelemetryBatchError>.Failure failure => new(reading.ClientRecordId,
                failure.Error switch
                {
                    ESubmitTelemetryBatchError.AccessForbidden => TelemetryReadingStageStatus.AccessForbidden,
                    ESubmitTelemetryBatchError.InvalidData => TelemetryReadingStageStatus.InvalidData,
                    ESubmitTelemetryBatchError.SessionNotFound => TelemetryReadingStageStatus.SessionNotFound,
                    ESubmitTelemetryBatchError.SessionNotActive => TelemetryReadingStageStatus.SessionNotActive,
                    ESubmitTelemetryBatchError.WearableNotAssigned => TelemetryReadingStageStatus.WearableNotAssigned,
                    ESubmitTelemetryBatchError.ConsentRequired => TelemetryReadingStageStatus.ConsentRequired,
                    ESubmitTelemetryBatchError.RecordIdentityConflict => TelemetryReadingStageStatus.RecordIdentityConflict,
                    ESubmitTelemetryBatchError.ConcurrentChange => TelemetryReadingStageStatus.ConcurrentChange,
                    _ => TelemetryReadingStageStatus.UnexpectedError
                }),
            _ => new(reading.ClientRecordId, TelemetryReadingStageStatus.UnexpectedError)
        };
    }

    public async Task<bool> StageSessionEndAsync(AuthenticatedActor actor, int sessionId, DateTimeOffset endedAt,
        CancellationToken cancellationToken = default)
    {
        if (!FieldTrackingAuthorization.CanWrite(actor, actor.AgencyId)) return false;
        var session = await trackingSessionRepository.FindByIdAndAgencyIdAsync(sessionId, actor.AgencyId, cancellationToken);
        if (session is null || !await expeditionSetupContextFacade.CanAccessExpeditionGroup(actor,
                session.ExpeditionGroupId, cancellationToken)) return false;
        if (session.Status == SessionStatus.Completed) return true;
        if (!session.IsActive) return false;
        session.End(endedAt);
        return true;
    }

    public async Task<int?> FindActiveSessionIdByGroupIdAsync(int expeditionGroupId, CancellationToken cancellationToken = default) =>
        (await trackingSessionRepository.FindActiveByGroupIdAsync(expeditionGroupId, cancellationToken))?.Id;

    public async Task<bool> SessionExistsAsync(int sessionId, CancellationToken cancellationToken = default) =>
        await trackingSessionRepository.FindByIdAsync(sessionId, cancellationToken) is not null;

    public async Task<bool> SessionExistsInAgencyAsync(int agencyId, int sessionId, CancellationToken cancellationToken = default) =>
        await trackingSessionRepository.FindByIdAndAgencyIdAsync(sessionId, agencyId, cancellationToken) is not null;

    public async Task<bool> IsSessionActiveAsync(int sessionId, CancellationToken cancellationToken = default) =>
        (await trackingSessionRepository.FindByIdAsync(sessionId, cancellationToken))?.IsActive ?? false;

    public async Task<int?> FindExpeditionGroupIdBySessionIdAsync(int sessionId, CancellationToken cancellationToken = default) =>
        (await trackingSessionRepository.FindByIdAsync(sessionId, cancellationToken))?.ExpeditionGroupId;

    public async Task<DateTimeOffset?> FindSessionStartedAtAsync(int agencyId, int sessionId,
        CancellationToken cancellationToken = default) =>
        (await trackingSessionRepository.FindByIdAndAgencyIdAsync(sessionId, agencyId, cancellationToken))?.StartedAt;

    public async Task<IReadOnlyList<TelemetryReadingSnapshot>> FindReadingsAsync(int agencyId, int sessionId,
        IReadOnlyCollection<Guid> clientRecordIds, CancellationToken cancellationToken = default)
    {
        if (telemetryRecordRepository is null)
            throw new InvalidOperationException("The telemetry record repository is required to read readings.");
        if (clientRecordIds.Count == 0 ||
            await trackingSessionRepository.FindByIdAndAgencyIdAsync(sessionId, agencyId, cancellationToken) is null)
            return [];
        var records = await telemetryRecordRepository.FindByClientRecordIdsAsync(sessionId, clientRecordIds,
            cancellationToken);
        return records.Select(record => new TelemetryReadingSnapshot(record.ClientRecordId, record.MemberId,
                record.WearableDeviceId, record.RecordedAt, record.SynchronizedAt, record.Latitude, record.Longitude,
                record.Altitude, record.HeartRate, record.Battery, record.DeviationMeters)).ToArray();
    }

    public async Task<IReadOnlyList<ActiveTrackingSession>> FindActiveSessionsAsync(int maxCount,
        CancellationToken cancellationToken = default)
    {
        if (maxCount <= 0) return [];
        var sessions = await trackingSessionRepository.FindActiveAsync(maxCount, cancellationToken);
        return sessions
            .Select(session => new ActiveTrackingSession(session.Id, session.AgencyId, session.ExpeditionGroupId))
            .ToArray();
    }

    public async Task<TrackingSessionSnapshot?> FindSessionForGroupAsync(int agencyId, int expeditionGroupId,
        int? sessionId = null, CancellationToken cancellationToken = default)
    {
        if (agencyId <= 0 || expeditionGroupId <= 0) return null;

        Domain.Model.Aggregates.TrackingSession? session;
        if (sessionId.HasValue)
        {
            session = await trackingSessionRepository.FindByIdAndAgencyIdAsync(sessionId.Value, agencyId, cancellationToken);
            if (session is null || session.ExpeditionGroupId != expeditionGroupId) return null;
        }
        else
        {
            session = await trackingSessionRepository.FindActiveByGroupIdAsync(expeditionGroupId, cancellationToken);
            if (session is not null && session.AgencyId != agencyId) session = null;
            session ??= await trackingSessionRepository.FindLatestByGroupAndAgencyAsync(expeditionGroupId, agencyId, cancellationToken);
            if (session is null) return null;
        }

        return new TrackingSessionSnapshot(
            session.Id,
            session.AgencyId,
            session.ExpeditionGroupId,
            session.StartedAt,
            session.EndedAt,
            session.IsActive);
    }

    public async Task<DateTimeOffset?> CloseSessionAsync(int agencyId, int sessionId, DateTimeOffset? closedAt = null,
        CancellationToken cancellationToken = default)
    {
        var session = await trackingSessionRepository.FindByIdAndAgencyIdAsync(sessionId, agencyId, cancellationToken);
        if (session is null) return null;
        if (!session.IsActive) return session.EndedAt;

        var effectiveClosedAt = closedAt ?? DateTimeOffset.UtcNow;
        if (effectiveClosedAt < session.StartedAt)
            effectiveClosedAt = session.StartedAt;

        session.End(effectiveClosedAt);
        if (unitOfWork is not null)
            await unitOfWork.CompleteAsync();

        return session.EndedAt;
    }
}