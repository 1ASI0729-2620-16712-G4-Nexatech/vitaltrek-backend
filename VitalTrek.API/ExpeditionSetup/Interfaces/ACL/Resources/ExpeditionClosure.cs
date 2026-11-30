namespace VitalTrek.API.ExpeditionSetup.Interfaces.ACL.Resources;

public sealed record ExpeditionWearableReturn(int WearableDeviceId, string Condition);

public enum ExpeditionClosureStatus
{
    Staged,
    Forbidden,
    GroupNotActive,
    InvalidReturns
}
