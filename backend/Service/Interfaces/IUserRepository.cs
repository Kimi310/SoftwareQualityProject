using Service.Dto;

namespace Service.Interfaces;

public interface IUserRepository
{
    Task<ApplicationUser> GetOrCreateAsync(
        string issuer, string subject, string displayName, string role, CancellationToken cancellationToken);

    Task<IReadOnlyList<AssignableUser>> ListAssignableAsync(CancellationToken cancellationToken);
}
