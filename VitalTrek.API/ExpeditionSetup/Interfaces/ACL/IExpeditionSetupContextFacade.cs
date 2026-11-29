using VitalTrek.API.IAM.Interfaces.ACL.Resources;
using VitalTrek.API.ExpeditionSetup.Interfaces.ACL.Resources;

namespace VitalTrek.API.ExpeditionSetup.Interfaces.ACL;

/// <summary>
///     Anti-corruption layer facade that exposes Expedition Setup information to other bounded contexts
///     without sharing the Expedition Setup domain model.
/// </summary>
public interface IExpeditionSetupContextFacade
{
    /// <summary>Returns only the route and participant identifiers visible in the actor's group scope.</summary>
    Task<TrackingProgressContext?> FindTrackingProgressContext(AuthenticatedActor actor, int expeditionGroupId,
        CancellationToken cancellationToken = default);

    /// <summary>Finds an unreturned, unambiguous wearable assignment in the authenticated actor's group scope.</summary>
    Task<TrackingParticipantPreparation?> FindTrackingPreparation(AuthenticatedActor actor, int expeditionGroupId,
        int wearableDeviceId, CancellationToken cancellationToken = default);

    /// <summary>Validates readiness and stages the group start. Does not save; the caller must use the shared unit of work.</summary>
    Task<ExpeditionStartStatus> StageExpeditionStart(AuthenticatedActor actor, int expeditionGroupId,
        DateTimeOffset startedAt, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Checks group visibility for an authenticated actor: agency administrators, assigned guides or manifest members.
    ///     Invalid or unlinked actors have no access. Callers must also enforce the role required by the operation.
    /// </summary>
    Task<bool> CanAccessExpeditionGroup(AuthenticatedActor actor, int expeditionGroupId,
        CancellationToken cancellationToken = default);

    /// <summary>Returns only the group identifiers visible to the authenticated actor.</summary>
    Task<IReadOnlyCollection<int>> FindAccessibleExpeditionGroupIds(AuthenticatedActor actor,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Checks whether a field guide profile exists in an agency.
    /// </summary>
    /// <param name="agencyId">The agency identifier.</param>
    /// <param name="fieldGuideId">The field guide identifier.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns><see langword="true"/> when the profile exists.</returns>
    Task<bool> ExistsFieldGuide(int agencyId, int fieldGuideId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Checks whether an identity document appears in a tourist manifest of an agency.
    /// </summary>
    /// <param name="agencyId">The agency identifier.</param>
    /// <param name="identityDocument">The identity document.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns><see langword="true"/> when the document is registered.</returns>
    Task<bool> ExistsManifestIdentityDocument(int agencyId, string identityDocument, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Checks whether a checkpoint belongs to the route assigned to an expedition group of an agency.
    /// </summary>
    /// <param name="agencyId">The agency identifier.</param>
    /// <param name="expeditionGroupId">The expedition group identifier.</param>
    /// <param name="checkpointId">The checkpoint identifier.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns><see langword="true"/> when the group exists and the checkpoint is part of its route.</returns>
    Task<bool> ExistsCheckpointInExpeditionGroupRoute(int agencyId, int expeditionGroupId, int checkpointId,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Returns the expected time windows of the route assigned to an expedition group of an agency.
    /// </summary>
    /// <param name="agencyId">The agency identifier.</param>
    /// <param name="expeditionGroupId">The expedition group identifier.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>
    ///     The segments of the route with their maximum expected minutes, or an empty list when the group does not exist.
    /// </returns>
    Task<IReadOnlyList<(int FromCheckpointId, int ToCheckpointId, int MaximumMinutes)>> FindExpectedTimeWindowsByExpeditionGroup(
        int agencyId, int expeditionGroupId, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Returns the heart rate baselines of the participants of an expedition group of an agency. It is an internal
    ///     lookup for the server-side safety evaluation and exposes no contact, consent or other health details.
    /// </summary>
    /// <param name="agencyId">The agency identifier.</param>
    /// <param name="expeditionGroupId">The expedition group identifier.</param>
    /// <param name="cancellationToken">A token to cancel the asynchronous operation.</param>
    /// <returns>The baselines of the group participants, or an empty list when the group is not in the agency.</returns>
    Task<IReadOnlyList<ParticipantBaseline>> FindParticipantBaselinesByExpeditionGroup(int agencyId, int expeditionGroupId,
        CancellationToken cancellationToken = default);
    /// <summary>Validates and stages the group finish and device returns in the caller's unit of work.</summary>
    Task<ExpeditionClosureStatus> StageExpeditionClosureAsync(AuthenticatedActor actor, int expeditionGroupId,
        IReadOnlyList<ExpeditionWearableReturn> returns, DateTimeOffset closedAt,
        CancellationToken cancellationToken = default);
}
