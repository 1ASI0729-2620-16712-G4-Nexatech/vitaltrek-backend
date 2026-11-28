using System;
using System.Linq;
using System.Threading.Tasks;
using VitalTrek.API.CheckpointSync.Interfaces.ACL;
using VitalTrek.API.ExpeditionSetup.Interfaces.ACL;
using VitalTrek.API.FieldTracking.Interfaces.ACL;
using VitalTrek.API.IncidentResponse.Interfaces.ACL;
using VitalTrek.API.SafetyMonitoring.Interfaces.ACL;
using VitalTrek.API.Shared.Domain.Repositories;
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

        public async Task<CloseTourResult> CloseAsync(CloseTourCommand command)
        {
            var existing = await _tourSummaryRepository.FindByExpeditionGroupIdAsync(command.ExpeditionGroupId);
            if (existing is not null)
                return new CloseTourResult(CloseTourStatus.TourAlreadyClosed);

            var session = await _fieldTrackingFacade.FindSessionForGroupAsync(
                command.AgencyId, command.ExpeditionGroupId, command.TrackingSessionId);
            if (session is null)
                return new CloseTourResult(CloseTourStatus.TrackingSessionNotFound);

            if (await _safetyMonitoringFacade.HasActiveAlertsForSessionAsync(session.SessionId))
                return new CloseTourResult(CloseTourStatus.OpenAlertsExist);

            if (await _incidentResponseFacade.HasOpenIncidentsForSessionAsync(session.SessionId))
                return new CloseTourResult(CloseTourStatus.OpenIncidentsExist);

            if (!await _expeditionSetupFacade.AreAllWearablesReturnedForExpeditionGroupAsync(
                    command.AgencyId, command.ExpeditionGroupId))
                return new CloseTourResult(CloseTourStatus.WearablesNotReturned);

            var now = DateTimeOffset.UtcNow;
            var closedAt = now;
            if (session.IsActive)
            {
                if (closedAt < session.StartedAt)
                    closedAt = session.StartedAt;

                var staged = await _fieldTrackingFacade.StageSessionEndAsync(
                    command.Actor, session.SessionId, closedAt);
                if (!staged)
                    return new CloseTourResult(CloseTourStatus.TrackingSessionNotFound);
            }
            else
            {
                closedAt = session.EndedAt ?? now;
            }

            var participants = await _expeditionSetupFacade.FindParticipantBaselinesByExpeditionGroup(
                command.AgencyId, command.ExpeditionGroupId);
            var confirmedPassages = await _checkpointSyncFacade.FindConfirmedPassagesAsync(
                command.Actor, session.SessionId);
            var checkpointsReached = confirmedPassages
                .Select(p => p.CheckpointId)
                .Distinct()
                .Count();
            var alertsRaised = await _safetyMonitoringFacade.CountAlertsBySessionAsync(
                command.AgencyId, session.SessionId);
            var incidentOverview = await _incidentResponseFacade.GetSessionIncidentOverviewAsync(
                command.AgencyId, session.SessionId);

            var summary = new TourSummary(
                command.ExpeditionGroupId,
                command.AgencyId,
                session.StartedAt,
                closedAt,
                participants.Count,
                checkpointsReached,
                alertsRaised,
                incidentOverview.TotalIncidents,
                command.Notes
            );

            await _tourSummaryRepository.AddAsync(summary);
            await _unitOfWork.CompleteAsync();

            return new CloseTourResult(CloseTourStatus.Closed, summary);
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