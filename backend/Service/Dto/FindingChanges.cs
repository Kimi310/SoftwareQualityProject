namespace Service.Dto;

/// <summary>A new status for a finding. ExpectedVersion is the version the client last read.</summary>
public sealed record FindingStatusUpdate(string Status, string? Reason, uint ExpectedVersion);

/// <summary>
/// Edited finding details. A null field means "leave unchanged". ExpectedVersion is the version the client last read.
/// </summary>
public sealed record FindingDetailsUpdate(
    string? Title, string? Description, string? AffectedAsset, string? Severity, uint ExpectedVersion);

public enum FindingChangeOutcome
{
    Updated,
    NotFound,
    Forbidden,
    Invalid,
    Conflict
}

/// <summary>
/// The result of changing a finding's status or details. Invalid carries the request field it is about, and
/// Forbidden carries why, for the log (it is not sent to the client).
/// </summary>
public sealed record FindingChangeResult(
    FindingChangeOutcome Outcome, FindingDetail? Finding = null, string? Field = null, string? Message = null)
{
    public static FindingChangeResult Updated(FindingDetail finding) => new(FindingChangeOutcome.Updated, finding);
    public static readonly FindingChangeResult NotFound = new(FindingChangeOutcome.NotFound);
    public static readonly FindingChangeResult Conflict = new(FindingChangeOutcome.Conflict);
    public static FindingChangeResult Forbidden(string why) => new(FindingChangeOutcome.Forbidden, Message: why);
    public static FindingChangeResult Invalid(string field, string message) =>
        new(FindingChangeOutcome.Invalid, Field: field, Message: message);
}
