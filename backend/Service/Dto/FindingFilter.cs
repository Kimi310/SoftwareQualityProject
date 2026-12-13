namespace Service.Dto;

/// <summary>
/// FIND-05 list filters. Every field set must match (AND). Only fields the findings list already shows can be
/// filtered on, so a search can never reveal hidden data such as a reporter's email or a description.
/// </summary>
public sealed record FindingFilter(
    string? Status = null,
    string? Severity = null,
    int? AssigneeId = null,
    bool UnassignedOnly = false,
    string? Asset = null,
    string? TitleSearch = null,
    bool OpenOnly = false,
    bool OverdueOnly = false)
{
    public static readonly FindingFilter None = new();
}
