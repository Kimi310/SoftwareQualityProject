using System.ComponentModel.DataAnnotations;

namespace Api.Dto;

public sealed record CurrentUserResponse(
    [property: Required] string Issuer,
    [property: Required] string Subject,
    string? Username,
    string? Name,
    string? Email,
    [property: Required] int Id,
    [property: Required] string DisplayName,
    [property: Required] string Role);
