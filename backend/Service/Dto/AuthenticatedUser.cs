namespace Service.Dto;

public sealed record AuthenticatedUser(
    string Issuer,
    string Subject,
    string? Username,
    string? Name,
    string? Email);
