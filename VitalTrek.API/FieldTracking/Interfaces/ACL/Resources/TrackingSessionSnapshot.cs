namespace VitalTrek.API.FieldTracking.Interfaces.ACL.Resources;

public sealed record TrackingSessionSnapshot(
    int SessionId,
    int AgencyId,
    int ExpeditionGroupId,
    DateTimeOffset StartedAt,
    DateTimeOffset? EndedAt,
    bool IsActive);