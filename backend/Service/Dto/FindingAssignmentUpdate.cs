namespace Service.Dto;

/// <summary>
/// A change to a finding's owner and/or due date. A null field means "leave unchanged"; there is
/// currently no way to unassign a finding or clear its due date (known gap against FIND-04).
/// ExpectedVersion is the finding version the client last read; a mismatch is a conflict.
/// </summary>
public sealed record FindingAssignmentUpdate(int? AssignedToUserId, DateTimeOffset? DueAt, uint ExpectedVersion);
