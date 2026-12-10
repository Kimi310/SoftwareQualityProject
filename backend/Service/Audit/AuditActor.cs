using Service.Dto;

namespace Service.Audit;

/// <summary>
/// Who performed an audited action, as it was at that moment. It is built only from the server-side session,
/// never from anything in a request body, and the name and role are kept so later changes don't rewrite history.
/// </summary>
public sealed record AuditActor
{
    private AuditActor(string type, int? userId, string? name, string? role)
    {
        Type = type;
        UserId = userId;
        Name = name;
        Role = role;
    }

    public string Type { get; }
    public int? UserId { get; }
    public string? Name { get; }
    public string? Role { get; }

    public static AuditActor FromUser(AuthenticatedUser user) =>
        new(AuditActorTypes.User, user.Id, user.DisplayName, user.Role);

    /// <summary>An application user known only by id, name and role (seeding, tests and background work).</summary>
    public static AuditActor ForUser(int userId, string? name, string? role) =>
        new(AuditActorTypes.User, userId, name, role);

    /// <summary>The public report form. No email or address is kept: the trail does not need it (GDPR).</summary>
    public static readonly AuditActor PublicReporter = new(AuditActorTypes.PublicReporter, null, null, null);

    public static readonly AuditActor System = new(AuditActorTypes.System, null, null, null);

    /// <summary>For tests of the fail-closed behaviour only: an actor the database will refuse to store.</summary>
    public static AuditActor Invalid(string type) => new(type, null, null, null);
}
