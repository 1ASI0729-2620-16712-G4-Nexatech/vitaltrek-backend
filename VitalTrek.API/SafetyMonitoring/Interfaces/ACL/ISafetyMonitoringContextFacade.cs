using VitalTrek.API.SafetyMonitoring.Interfaces.ACL.Resources;

namespace VitalTrek.API.SafetyMonitoring.Interfaces.ACL;

public interface ISafetyMonitoringContextFacade
{
    Task<bool> HasActiveAlertsForSessionAsync(int sessionId, CancellationToken cancellationToken = default);
    Task<int> CountCriticalAlertsBySessionAsync(int sessionId, CancellationToken cancellationToken = default);
    Task<(int Total, int Active, int Acknowledged)> GetSessionClosureAlertsAsync(int agencyId, int sessionId,
        CancellationToken cancellationToken = default);
    Task<bool> EvaluateSyncBatchAsync(int agencyId, int batchId, CancellationToken cancellationToken = default);
    Task<AlertReference?> FindAlertReferenceAsync(int agencyId, int alertId, CancellationToken cancellationToken = default);
}
