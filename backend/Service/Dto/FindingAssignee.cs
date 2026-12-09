namespace Service.Dto;

/// <summary>Someone who currently owns at least one finding; the options for the list's owner filter.</summary>
public sealed record FindingAssignee(int Id, string DisplayName);
