namespace Service.Rules;

/// <summary>The reason that goes with a status change, and when one is required.</summary>
public static class StatusChangeRules
{
    public const int MaxReasonLength = 500;

    /// <summary>Closing a finding (remediated or accepted risk) has to be justified, and the reason is audited.</summary>
    public static bool RequiresReason(string status) => FindingStatuses.IsClosed(status);

    /// <summary>
    /// Null if the (already trimmed) reason is acceptable, otherwise why not. Control characters other than line
    /// breaks are refused, so the text can't forge lines or escape sequences wherever the trail is shown (ASVS 5.1.4).
    /// </summary>
    public static string? ReasonProblem(string status, string? reason)
    {
        if (string.IsNullOrEmpty(reason))
            return RequiresReason(status) ? "Give a reason for closing this finding." : null;
        if (reason.Length > MaxReasonLength)
            return $"The reason can be at most {MaxReasonLength} characters.";
        if (reason.Any(c => char.IsControl(c) && c is not '\n' and not '\r' and not '\t'))
            return "The reason can't contain control characters.";
        return null;
    }
}
