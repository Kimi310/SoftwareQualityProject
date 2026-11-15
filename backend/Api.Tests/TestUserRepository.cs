using System.Collections.Concurrent;
using Service.Dto;
using Service.Interfaces;

namespace Api.Tests;

public sealed class TestUserRepository : IUserRepository
{
    private readonly ConcurrentDictionary<(string, string), ApplicationUser> _users = new();
    private int _nextId;
    public bool Active { get; set; } = true;

    public Task<ApplicationUser> GetOrCreateAsync(string issuer, string subject, string displayName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var user = _users.AddOrUpdate((issuer, subject),
            _ => new ApplicationUser(Interlocked.Increment(ref _nextId), displayName, "pending", Active),
            (_, existing) => existing with { DisplayName = displayName, IsActive = Active });
        return Task.FromResult(user);
    }
}
