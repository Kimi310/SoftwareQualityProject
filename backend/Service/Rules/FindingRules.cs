namespace Service.Rules;

public static class FindingRules
{
    public static bool IsOverdue(DateTime? dueAt, string status, DateTime nowUtc) =>
        dueAt.HasValue && dueAt.Value < nowUtc && !FindingStatuses.IsClosed(status);

    /// <summary>A new due date must lie in the future and not before the day the finding was discovered.</summary>
    public static bool IsValidDueDate(DateTime dueAtUtc, DateOnly discoveryDate, DateTime nowUtc) =>
        dueAtUtc > nowUtc && dueAtUtc >= discoveryDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
}
