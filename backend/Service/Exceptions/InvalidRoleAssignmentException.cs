namespace Service.Exceptions;

public sealed class InvalidRoleAssignmentException()
    : Exception("The Keycloak account has more than one application role. Assign exactly one application role.");
