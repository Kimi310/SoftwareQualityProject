namespace Service.Authorization;

public static class ApplicationPolicies
{
    public const string SubmitPublicReport = "SubmitPublicReport";
    public const string ViewFindings = "ViewFindings";
    public const string CreateFinding = "CreateFinding";
    public const string UpdateFinding = "UpdateFinding";
    public const string AssignFinding = "AssignFinding";
    public const string ManageSla = "ManageSla";
    public const string ManageUserRoles = "ManageUserRoles";
    public const string ReadAuditTrail = "ReadAuditTrail";
}
