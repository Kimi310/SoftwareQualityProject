using Service.Dto;
using Service.Interfaces;

namespace Api.Tests;

public sealed class TestUserRepository : IUserRepository
{
    private readonly Dictionary<(string, string), ApplicationUser> _users = new();
    public bool Active { get; set; } = true;

    public Task<ApplicationUser> GetOrCreateAsync(
        string issuer, string subject, string displayName, string role, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var key = (issuer, subject);
        var id = _users.TryGetValue(key, out var existing) ? existing.Id : _users.Count + 1;
        var user = new ApplicationUser(id, displayName, role, Active);
        _users[key] = user;
        return Task.FromResult(user);
    }

    public Task<IReadOnlyList<AssignableUser>> ListAssignableAsync(CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}
