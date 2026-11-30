using VitalTrek.API.IAM.Application.Services;
using VitalTrek.API.IAM.Domain.Model.Queries;
using VitalTrek.API.IAM.Domain.Model.ValueObjects;
using VitalTrek.API.IAM.Domain.Repositories;
using VitalTrek.API.IAM.Interfaces.ACL;

namespace VitalTrek.API.IAM.Application.ACL;

/// <summary>
///     Implementation of <see cref="IIamContextFacade"/> backed by the IAM query service.
/// </summary>
/// <param name="userQueryService">The user query service.</param>
/// <param name="userRepository">The user account repository.</param>
public class IamContextFacade(IUserQueryService userQueryService, IUserRepository userRepository) : IIamContextFacade
{
    /// <inheritdoc />
    public Task<bool> HasFieldGuideAccount(int agencyId, int fieldGuideId, CancellationToken cancellationToken = default) =>
        userRepository.ExistsByAgencyIdAndFieldGuideIdAsync(agencyId, fieldGuideId, cancellationToken);

    /// <inheritdoc />
    public async Task<int> FetchAgencyIdByUserId(int userId, CancellationToken cancellationToken = default)
    {
        var user = await userQueryService.Handle(new GetUserByIdQuery(userId), cancellationToken);
        return user?.AgencyId ?? 0;
    }

    /// <inheritdoc />
    public async Task<int?> FetchFieldGuideIdByUserId(int userId, CancellationToken cancellationToken = default)
    {
        var user = await userQueryService.Handle(new GetUserByIdQuery(userId), cancellationToken);
        return user?.FieldGuideId;
    }

    /// <inheritdoc />
    public async Task<string?> FetchIdentityDocumentByUserId(int userId, CancellationToken cancellationToken = default)
    {
        var user = await userQueryService.Handle(new GetUserByIdQuery(userId), cancellationToken);
        return user?.IdentityDocument;
    }

    /// <inheritdoc />
    public async Task<bool> IsAgencyStaffEmail(int agencyId, string email, CancellationToken cancellationToken = default)
    {
        if (agencyId <= 0 || string.IsNullOrWhiteSpace(email)) return false;
        var normalized = email.Trim();
        var users = await userQueryService.Handle(new GetAllUsersByAgencyIdQuery(agencyId), cancellationToken);
        return users.Any(user => user.AgencyId == agencyId &&
                                 user.Role is Role.OperationsAdministrator or Role.FieldGuide &&
                                 string.Equals(user.Username.Value, normalized, StringComparison.OrdinalIgnoreCase));
    }
}
