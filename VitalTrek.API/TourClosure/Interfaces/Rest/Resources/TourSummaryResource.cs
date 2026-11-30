using System;

namespace VitalTrek.API.TourClosure.Interfaces.Rest.Resources
{
    public record TourSummaryResource(
        int Id,
        int ExpeditionGroupId,
        int AgencyId,
        DateTimeOffset StartedAt,
        DateTimeOffset? ClosedAt,
        int TotalParticipants,
        int CheckpointsReached,
        int AlertsRaised,
        int IncidentsReported,
        string Notes,
        string Status,
        int? ClosedByUserId,
        int? TotalRouteCheckpoints,
        IReadOnlyList<int> ConfirmedCheckpointIds,
        int PendingLocalRecordCount,
        int OpenIncidentsAtClosure,
        int AcknowledgedAlertsAtClosure
    );

    public sealed record TouristTourSummaryResource(
        int Id,
        int ExpeditionGroupId,
        DateTimeOffset StartedAt,
        DateTimeOffset? ClosedAt,
        int TotalParticipants,
        int CheckpointsReached,
        int AlertsRaised,
        int IncidentsReported,
        int? TotalRouteCheckpoints,
        IReadOnlyList<int> ConfirmedCheckpointIds,
        int PendingLocalRecordCount,
        int OpenIncidentsAtClosure,
        int AcknowledgedAlertsAtClosure
    );
}
