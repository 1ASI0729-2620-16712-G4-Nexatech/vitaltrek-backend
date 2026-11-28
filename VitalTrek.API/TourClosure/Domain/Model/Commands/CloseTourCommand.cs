using VitalTrek.API.IAM.Interfaces.ACL.Resources;

namespace VitalTrek.API.TourClosure.Domain.Model.Commands;

public record CloseTourCommand(
    AuthenticatedActor Actor,
    int ExpeditionGroupId,
    int AgencyId,
    string Notes,
    int? TrackingSessionId = null
);