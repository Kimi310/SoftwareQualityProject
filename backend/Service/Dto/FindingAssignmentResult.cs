namespace Service.Dto;

public enum FindingAssignmentOutcome
{
    Updated,
    NotFound,
    InvalidAssignee,
    InvalidDueDate,
    Conflict
}

public sealed record FindingAssignmentResult(FindingAssignmentOutcome Outcome, FindingDetail? Finding = null)
{
    public static FindingAssignmentResult Updated(FindingDetail finding) => new(FindingAssignmentOutcome.Updated, finding);
    public static readonly FindingAssignmentResult NotFound = new(FindingAssignmentOutcome.NotFound);
    public static readonly FindingAssignmentResult InvalidAssignee = new(FindingAssignmentOutcome.InvalidAssignee);
    public static readonly FindingAssignmentResult InvalidDueDate = new(FindingAssignmentOutcome.InvalidDueDate);
    public static readonly FindingAssignmentResult Conflict = new(FindingAssignmentOutcome.Conflict);
}
