namespace VitalTrek.API.TourClosure.Interfaces.Rest.Resources;

public record CloseTourResource(
    int ExpeditionGroupId,
    string? Notes = null,
    int? TrackingSessionId = null
);