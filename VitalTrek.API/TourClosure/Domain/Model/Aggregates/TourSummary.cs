using System;
using System.Text.Json;

namespace VitalTrek.API.TourClosure.Domain.Model.Aggregates
{
    public partial class TourSummary
    {
        public const int MaximumNotesLength = 1000;
        public int Id { get; private set; }
        public int ExpeditionGroupId { get; private set; }
        public int AgencyId { get; private set; }
        public DateTimeOffset StartedAt { get; private set; }
        public DateTimeOffset? ClosedAt { get; private set; }
        public int TotalParticipants { get; private set; }
        public int CheckpointsReached { get; private set; }
        public int AlertsRaised { get; private set; }
        public int IncidentsReported { get; private set; }
        public string Notes { get; private set; }
        public string Status { get; private set; } // "Draft" o "Published"
        public int? ClosedByUserId { get; private set; }
        public int? TotalRouteCheckpoints { get; private set; }
        public int PendingLocalRecordCount { get; private set; }
        public int OpenIncidentsAtClosure { get; private set; }
        public int AcknowledgedAlertsAtClosure { get; private set; }
        private string? ConfirmedCheckpointIdsJson { get; set; }

        public TourSummary()
        {
            Notes = string.Empty;
            Status = "Draft";
        }

        public TourSummary(
            int expeditionGroupId,
            int agencyId,
            DateTimeOffset startedAt,
            DateTimeOffset closedAt,
            int totalParticipants,
            int checkpointsReached,
            int alertsRaised,
            int incidentsReported,
            string notes)
        {
            ExpeditionGroupId = expeditionGroupId;
            AgencyId = agencyId;
            StartedAt = startedAt;
            ClosedAt = closedAt;
            TotalParticipants = totalParticipants;
            CheckpointsReached = checkpointsReached;
            AlertsRaised = alertsRaised;
            IncidentsReported = incidentsReported;
            Notes = notes ?? string.Empty;
            Status = "Draft";
        }

        public void Publish()
        {
            Status = "Published";
        }

        public void RecordClosureEvidence(int actorUserId, int routeCheckpointCount, IReadOnlyList<int> checkpointIds,
            int pendingLocalRecordCount, int openIncidents, int acknowledgedAlerts)
        {
            ClosedByUserId = actorUserId;
            TotalRouteCheckpoints = routeCheckpointCount;
            ConfirmedCheckpointIdsJson = JsonSerializer.Serialize(checkpointIds);
            PendingLocalRecordCount = pendingLocalRecordCount;
            OpenIncidentsAtClosure = openIncidents;
            AcknowledgedAlertsAtClosure = acknowledgedAlerts;
        }

        public IReadOnlyList<int> GetConfirmedCheckpointIds() =>
            ConfirmedCheckpointIdsJson is null ? [] : JsonSerializer.Deserialize<int[]>(ConfirmedCheckpointIdsJson) ?? [];

        public void UpdateNotes(string notes)
        {
            Notes = notes ?? string.Empty;
        }
    }
}
