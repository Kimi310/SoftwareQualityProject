namespace Service.Rules;

public static class FindingSeverities
{
    public const string Critical = "critical";
    public const string High = "high";
    public const string Medium = "medium";
    public const string Low = "low";

    public static readonly string[] All = [Critical, High, Medium, Low];

    public static bool IsValid(string severity) => All.Contains(severity, StringComparer.Ordinal);
}
