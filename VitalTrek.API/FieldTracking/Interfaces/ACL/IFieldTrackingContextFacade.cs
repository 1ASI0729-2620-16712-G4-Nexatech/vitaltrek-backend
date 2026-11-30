using VitalTrek.API.FieldTracking.Interfaces.ACL.Resources;
using VitalTrek.API.IAM.Interfaces.ACL.Resources;

namespace VitalTrek.API.FieldTracking.Interfaces.ACL;

public interface IFieldTrackingContextFacade
{
    Task<bool> CanReadSessionProgressAsync(AuthenticatedActor actor, int sessionId,
        CancellationToken cancellationToken = default);

    Task<TelemetryReadingStageResult> StageTelemetryReadingAsync(AuthenticatedActor actor, int sessionId,
        TelemetryReadingInput reading, CancellationToken cancellationToken = default);

    Task<bool> StageSessionEndAsync(AuthenticatedActor actor, int sessionId, DateTimeOffset endedAt,
        CancellationToken cancellationToken = default);

    Task<int?> FindActiveSessionIdByGroupIdAsync(int expeditionGroupId, CancellationToken cancellationToken = default);

    Task<bool> SessionExistsAsync(int sessionId, CancellationToken cancellationToken = default);

    Task<bool> SessionExistsInAgencyAsync(int agencyId, int sessionId,
        CancellationToken cancellationToken = default);

    Task<bool> IsSessionActiveAsync(int sessionId, CancellationToken cancellationToken = default);

    Task<int?> FindExpeditionGroupIdBySessionIdAsync(int sessionId, CancellationToken cancellationToken = default);

    Task<DateTimeOffset?> FindSessionStartedAtAsync(int agencyId, int sessionId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TelemetryReadingSnapshot>> FindReadingsAsync(int agencyId, int sessionId,
        IReadOnlyCollection<Guid> clientRecordIds, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ActiveTrackingSession>> FindActiveSessionsAsync(int maxCount,
        CancellationToken cancellationToken = default);

    Task<TrackingSessionSnapshot?> FindSessionForGroupAsync(int agencyId, int expeditionGroupId,
        int? sessionId = null, CancellationToken cancellationToken = default);

    Task<DateTimeOffset?> CloseSessionAsync(int agencyId, int sessionId, DateTimeOffset? closedAt = null,
        CancellationToken cancellationToken = default);
}