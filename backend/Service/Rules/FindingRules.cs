namespace Service.Rules;

public static class FindingRules
{
    public static bool IsOverdue(DateTime? dueAt, string status, DateTime nowUtc) =>
        dueAt.HasValue && dueAt.Value < nowUtc && !FindingStatuses.IsClosed(status);
}
