using System.ComponentModel.DataAnnotations;

namespace Api.Dto;

public sealed record CsrfTokenResponse([property: Required] string RequestToken);
