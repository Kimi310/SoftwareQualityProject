namespace Service.Exceptions;

public sealed class InvalidSessionException()
    : Exception("The session is missing a valid authenticated OIDC identity.");
