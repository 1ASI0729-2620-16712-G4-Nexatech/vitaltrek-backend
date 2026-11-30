using VitalTrek.API.ExpeditionSetup.Interfaces.ACL.Resources;
using VitalTrek.API.IAM.Interfaces.ACL.Resources;

namespace VitalTrek.API.TourClosure.Domain.Model.Commands;

public record CloseTourCommand(
    AuthenticatedActor Actor,
    int ExpeditionGroupId,
    string Notes,
    IReadOnlyList<ExpeditionWearableReturn> Returns,
    int PendingLocalRecordCount,
    bool AcknowledgeOpenIncidents,
    bool AcknowledgeIncomplete,
    int? TrackingSessionId = null);
