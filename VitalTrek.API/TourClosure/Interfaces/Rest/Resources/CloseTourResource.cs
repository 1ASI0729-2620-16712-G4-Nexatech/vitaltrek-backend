using System.ComponentModel.DataAnnotations;
using VitalTrek.API.TourClosure.Domain.Model.Aggregates;

namespace VitalTrek.API.TourClosure.Interfaces.Rest.Resources;

public record CloseTourResource(
    [Range(1, int.MaxValue)] int ExpeditionGroupId,
    [MaxLength(TourSummary.MaximumNotesLength)] string? Notes = null,
    int? TrackingSessionId = null,
    IReadOnlyList<WearableReturnResource>? Returns = null,
    [Range(0, int.MaxValue)] int PendingLocalRecordCount = 0,
    bool AcknowledgeOpenIncidents = false,
    bool AcknowledgeIncomplete = false);

public sealed record WearableReturnResource([Range(1, int.MaxValue)] int WearableId, [Required] string Condition);
