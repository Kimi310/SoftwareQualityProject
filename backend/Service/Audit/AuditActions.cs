namespace Service.Audit;

/// <summary>
/// Every action the audit trail knows. The database holds the same list in finding_audit_events_action_check, so
/// an unknown or misspelled action can't be stored, not even with raw SQL.
/// </summary>
public static class AuditActions
{
    public const string FindingCreated = "finding_created";
    public const string FindingReported = "finding_reported";
    public const string AssigneeChanged = "assignee_changed";
    public const string DueDateChanged = "due_date_changed";
    public const string AttachmentAdded = "attachment_added";

    /// <summary>Reserved for the "record every finding change" card (status and edit endpoints).</summary>
    public const string StatusChanged = "status_changed";

    /// <summary>Reserved for the "record every finding change" card (status and edit endpoints).</summary>
    public const string DetailsEdited = "details_edited";

    public static readonly IReadOnlyList<string> All =
    [
        FindingCreated, FindingReported, AssigneeChanged, DueDateChanged, AttachmentAdded, StatusChanged, DetailsEdited
    ];
}

public static class AuditActorTypes
{
    /// <summary>A signed-in user of the application.</summary>
    public const string User = "user";

    /// <summary>Someone who used the public report form; anonymous by design.</summary>
    public const string PublicReporter = "public_reporter";

    /// <summary>The application itself, for future scheduled work such as SLA escalation.</summary>
    public const string System = "system";

    public static readonly IReadOnlyList<string> All = [User, PublicReporter, System];
}
