namespace Service.Dto;

/// <summary>Input for creating a finding, from the internal form or a public report.</summary>
public sealed record NewFinding(string Title, string Description, string AffectedAsset, string Severity);
