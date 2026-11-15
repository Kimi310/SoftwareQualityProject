using System.ComponentModel.DataAnnotations;

namespace Api.Authentication;

public sealed class OidcSettings
{
    public const string SectionName = "Authentication:Oidc";

    [Required, Url]
    public string Authority { get; set; } = "";

    [Required]
    public string ClientId { get; set; } = "";

    [Required]
    public string ClientSecret { get; set; } = "";

    [Required, Url]
    public string FrontendUrl { get; set; } = "";

    public static bool IsValidUrl(string value, bool development) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttps || development && uri.Scheme == Uri.UriSchemeHttp)
        && string.IsNullOrEmpty(uri.UserInfo)
        && string.IsNullOrEmpty(uri.Query)
        && string.IsNullOrEmpty(uri.Fragment);
}
