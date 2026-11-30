using VitalTrek.API.SafetyMonitoring.Application.Services;
using VitalTrek.API.SafetyMonitoring.Domain.Model.Commands;
using VitalTrek.API.SafetyMonitoring.Domain.Model.ValueObjects;
using VitalTrek.API.SafetyMonitoring.Domain.Repositories;
using VitalTrek.API.SafetyMonitoring.Interfaces.ACL;
using VitalTrek.API.SafetyMonitoring.Interfaces.ACL.Resources;

namespace VitalTrek.API.SafetyMonitoring.Application.ACL;

public class SafetyMonitoringContextFacade(
    IEarlyWarningAlertRepository alertRepository,
    IEarlyWarningAlertCommandService alertCommandService) : ISafetyMonitoringContextFacade
{
    public async Task<bool> HasActiveAlertsForSessionAsync(int sessionId, CancellationToken cancellationToken = default) =>
        await alertRepository.HasOpenBySessionIdAsync(sessionId, cancellationToken);

    public async Task<int> CountCriticalAlertsBySessionAsync(int sessionId, CancellationToken cancellationToken = default) =>
        await alertRepository.CountCriticalBySessionIdAsync(sessionId, cancellationToken);

    public async Task<(int Total, int Active, int Acknowledged)> GetSessionClosureAlertsAsync(int agencyId,
        int sessionId, CancellationToken cancellationToken = default)
    {
        var alerts = (await alertRepository.FindBySessionIdAndAgencyIdAsync(sessionId, agencyId, cancellationToken))
            .ToArray();
        return (alerts.Length, alerts.Count(alert => alert.Status == AlertStatus.Active),
            alerts.Count(alert => alert.Status == AlertStatus.Acknowledged));
    }

    public async Task<bool> EvaluateSyncBatchAsync(int agencyId, int batchId, CancellationToken cancellationToken = default) =>
        (await alertCommandService.Handle(new EvaluateSyncBatchCommand(agencyId, batchId), cancellationToken)).IsSuccess;

    public async Task<AlertReference?> FindAlertReferenceAsync(int agencyId, int alertId,
        CancellationToken cancellationToken = default) =>
        await alertRepository.FindByIdAndAgencyIdAsync(alertId, agencyId, cancellationToken) is { } alert
            ? new AlertReference(alert.Id, alert.SessionId, alert.ExpeditionGroupId, alert.Status.ToCode())
            : null;
}
