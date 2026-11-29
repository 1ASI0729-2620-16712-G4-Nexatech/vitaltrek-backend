using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using VitalTrek.API.CheckpointSync.Interfaces.ACL;
using VitalTrek.API.ExpeditionSetup.Interfaces.ACL;
using VitalTrek.API.ExpeditionSetup.Interfaces.ACL.Resources;
using VitalTrek.API.FieldTracking.Interfaces.ACL;
using VitalTrek.API.IncidentResponse.Interfaces.ACL;
using VitalTrek.API.SafetyMonitoring.Interfaces.ACL;
using VitalTrek.API.Shared.Domain.Repositories;
using VitalTrek.API.Shared.Infrastructure.Persistence.EntityFrameworkCore.Extensions;
using VitalTrek.API.TourClosure.Application.Model;
using VitalTrek.API.TourClosure.Application.Services;
using VitalTrek.API.TourClosure.Domain.Model.Aggregates;
using VitalTrek.API.TourClosure.Domain.Model.Commands;
using VitalTrek.API.TourClosure.Domain.Repositories;

namespace VitalTrek.API.TourClosure.Application.Internal.CommandServices
{
    public class TourSummaryCommandService : ITourSummaryCommandService
    {
        private readonly ITourSummaryRepository _tourSummaryRepository;
        private readonly IFieldTrackingContextFacade _fieldTrackingFacade;
        private readonly IExpeditionSetupContextFacade _expeditionSetupFacade;
        private readonly ICheckpointSyncContextFacade _checkpointSyncFacade;
        private readonly ISafetyMonitoringContextFacade _safetyMonitoringFacade;
        private readonly IIncidentResponseContextFacade _incidentResponseFacade;
        private readonly IUnitOfWork _unitOfWork;

        public TourSummaryCommandService(
            ITourSummaryRepository tourSummaryRepository,
            IFieldTrackingContextFacade fieldTrackingFacade,
            IExpeditionSetupContextFacade expeditionSetupFacade,
            ICheckpointSyncContextFacade checkpointSyncFacade,
            ISafetyMonitoringContextFacade safetyMonitoringFacade,
            IIncidentResponseContextFacade incidentResponseFacade,
            IUnitOfWork unitOfWork)
        {
            _tourSummaryRepository = tourSummaryRepository;
            _fieldTrackingFacade = fieldTrackingFacade;
            _expeditionSetupFacade = expeditionSetupFacade;
            _checkpointSyncFacade = checkpointSyncFacade;
            _safetyMonitoringFacade = safetyMonitoringFacade;
            _incidentResponseFacade = incidentResponseFacade;
            _unitOfWork = unitOfWork;
        }

        public async Task<CloseTourResult> CloseAsync(CloseTourCommand command,
            CancellationToken cancellationToken = default)
        {
            var agencyId = command.Actor.AgencyId;
            var groupId = command.ExpeditionGroupId;
            var context = await _expeditionSetupFacade.FindTrackingProgressContext(command.Actor, groupId,
                cancellationToken);
            if (context is null) return new CloseTourResult(CloseTourStatus.Forbidden);

            var existing = await _tourSummaryRepository.FindByExpeditionGroupIdAsync(agencyId, groupId, cancellationToken);
            if (existing is not null)
                return new CloseTourResult(CloseTourStatus.AlreadyClosed, existing);

            var session = await _fieldTrackingFacade.FindSessionForGroupAsync(
                agencyId, groupId, command.TrackingSessionId, cancellationToken);
            if (session is null)
                return new CloseTourResult(CloseTourStatus.TrackingSessionNotFound);

            var alerts = await _safetyMonitoringFacade.GetSessionClosureAlertsAsync(agencyId, session.SessionId,
                cancellationToken);
            if (alerts.Active > 0)
                return new CloseTourResult(CloseTourStatus.OpenAlertsExist);

            var incidentOverview = await _incidentResponseFacade.GetSessionIncidentOverviewAsync(
                agencyId, session.SessionId, cancellationToken);
            if (incidentOverview.OpenIncidents > 0 && !command.AcknowledgeOpenIncidents)
                return new CloseTourResult(CloseTourStatus.OpenIncidentsExist);
            if (command.PendingLocalRecordCount > 0 && !command.AcknowledgeIncomplete)
                return new CloseTourResult(CloseTourStatus.LocalRecordsPending);
            if ((incidentOverview.OpenIncidents > 0 || command.PendingLocalRecordCount > 0) &&
                string.IsNullOrWhiteSpace(command.Notes))
                return new CloseTourResult(CloseTourStatus.ReasonRequired);

            var confirmedPassages = await _checkpointSyncFacade.FindConfirmedPassagesAsync(command.Actor,
                session.SessionId, cancellationToken);
            var reached = confirmedPassages.Select(passage => passage.CheckpointId).ToHashSet();
            var checkpointIds = context.Checkpoints.Where(checkpoint => reached.Contains(checkpoint.Id))
                .Select(checkpoint => checkpoint.Id).ToArray();

            var closedAt = DateTimeOffset.FromUnixTimeSeconds(DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            var recordedEnd = session.EndedAt ?? session.StartedAt;
            if (closedAt < recordedEnd) closedAt = recordedEnd;

            var stage = await _expeditionSetupFacade.StageExpeditionClosureAsync(command.Actor, groupId,
                command.Returns, closedAt, cancellationToken);
            if (stage != ExpeditionClosureStatus.Staged)
            {
                if (stage == ExpeditionClosureStatus.Forbidden) return new CloseTourResult(CloseTourStatus.Forbidden);
                return await FindCommittedClosure(agencyId, groupId, stage == ExpeditionClosureStatus.GroupNotActive
                    ? CloseTourStatus.GroupNotActive : CloseTourStatus.InvalidReturns, cancellationToken);
            }
            if (session.IsActive && !await _fieldTrackingFacade.StageSessionEndAsync(
                    command.Actor, session.SessionId, closedAt, cancellationToken))
            {
                _unitOfWork.DiscardChanges();
                return new CloseTourResult(CloseTourStatus.TrackingSessionNotFound);
            }

            var summary = new TourSummary(
                groupId,
                agencyId,
                session.StartedAt,
                closedAt,
                context.MemberIds.Count,
                checkpointIds.Length,
                alerts.Total,
                incidentOverview.TotalIncidents,
                command.Notes.Trim()
            );
            summary.RecordClosureEvidence(command.Actor.UserId, context.Checkpoints.Count, checkpointIds,
                command.PendingLocalRecordCount, incidentOverview.OpenIncidents, alerts.Acknowledged);

            try
            {
                await _tourSummaryRepository.AddAsync(summary, cancellationToken);
                await _unitOfWork.CompleteAsync(cancellationToken);
            }
            catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException ||
                exception.IsDuplicateKeyViolation() || exception.IsMySqlTransactionConflict())
            {
                _unitOfWork.DiscardChanges();
                return await FindCommittedClosure(agencyId, groupId, CloseTourStatus.ConcurrentChange,
                    cancellationToken);
            }
            catch
            {
                _unitOfWork.DiscardChanges();
                throw;
            }

            return new CloseTourResult(CloseTourStatus.Closed, summary);
        }

        private async Task<CloseTourResult> FindCommittedClosure(int agencyId, int groupId, CloseTourStatus fallback,
            CancellationToken cancellationToken)
        {
            var summary = await _tourSummaryRepository.FindByExpeditionGroupIdAsync(agencyId, groupId, cancellationToken);
            return summary is null ? new CloseTourResult(fallback) : new CloseTourResult(CloseTourStatus.AlreadyClosed, summary);
        }

        public async Task<TourSummary?> Handle(CloseTourCommand command)
        {
            var result = await CloseAsync(command);
            return result.Summary;
        }

        public async Task<TourSummary?> Handle(PublishTourSummaryCommand command)
        {
            var summary = await _tourSummaryRepository.FindByIdAsync(command.TourSummaryId);
            if (summary == null) return null;

            summary.Publish();
            await _unitOfWork.CompleteAsync();
            return summary;
        }
    }
}
