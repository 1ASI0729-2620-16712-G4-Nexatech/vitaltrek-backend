namespace VitalTrek.API.TourClosure.Domain.Model.Commands;

public record CloseTourCommand(
    int ExpeditionGroupId,
    int AgencyId,
    string Notes,
    int? TrackingSessionId = null
);