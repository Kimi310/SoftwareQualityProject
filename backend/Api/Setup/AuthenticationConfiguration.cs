using Api.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Service.Authorization;

namespace Api.Setup;

public static class AuthenticationConfiguration
{
    public static void Configure(
        IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        var development = environment.IsDevelopment();
        var securePolicy = development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;

        services.AddOptions<OidcSettings>()
            .Bind(configuration.GetSection(OidcSettings.SectionName))
            .ValidateDataAnnotations()
            .Validate(settings => OidcSettings.IsValidUrl(settings.Authority, development)
                                  && OidcSettings.IsValidUrl(settings.FrontendUrl, development),
                "OIDC Authority and FrontendUrl must be absolute HTTP(S) URLs without credentials, queries or fragments. HTTPS is required outside Development.")
            .ValidateOnStart();

        var dataProtection = services.AddDataProtection().SetApplicationName("VmsApi");
        if (configuration["DataProtection:KeysPath"] is { Length: > 0 } keysPath)
        {
            dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
        }

        services.AddAuthentication(options =>
            {
                options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
                options.DefaultChallengeScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            })
            .AddCookie(options =>
            {
                options.Cookie.Name = "vms.session";
                options.Cookie.HttpOnly = true;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.Cookie.SecurePolicy = securePolicy;
                options.ExpireTimeSpan = TimeSpan.FromHours(1);
                options.SlidingExpiration = false;
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
            })
            .AddOpenIdConnect(options =>
            {
                options.ResponseType = OpenIdConnectResponseType.Code;
                options.ResponseMode = OpenIdConnectResponseMode.Query;
                options.UsePkce = true;
                options.MapInboundClaims = false;
                options.ClaimActions.Remove("iss");
                options.RequireHttpsMetadata = !development;
                options.CallbackPath = "/signin-oidc";
                options.SignedOutCallbackPath = "/signout-callback-oidc";
                options.TokenValidationParameters.NameClaimType = "preferred_username";
                options.TokenValidationParameters.RoleClaimType = ApplicationRoles.ClaimType;
                options.Scope.Clear();
                options.Scope.Add("openid");
                options.Scope.Add("profile");
                options.Scope.Add("email");
                options.SaveTokens = true;
                options.EventsType = typeof(KeycloakAuthenticationEvents);

                // Code responses arrive by top-level GET, allowing Lax cookies even with a separate IdP site.
                options.CorrelationCookie.SameSite = SameSiteMode.Lax;
                options.CorrelationCookie.SecurePolicy = securePolicy;
                options.NonceCookie.SameSite = SameSiteMode.Lax;
                options.NonceCookie.SecurePolicy = securePolicy;
            });

        services.AddOptions<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme)
            .Configure<IOptions<OidcSettings>>((options, settings) =>
            {
                options.Authority = settings.Value.Authority;
                options.ClientId = settings.Value.ClientId;
                options.ClientSecret = settings.Value.ClientSecret;
                options.SignedOutRedirectUri = settings.Value.FrontendUrl;
            });

        ConfigureAuthorization(services);

        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-CSRF-TOKEN";
            options.Cookie.Name = "vms.csrf";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = securePolicy;
        });
    }

    private static void ConfigureAuthorization(IServiceCollection services)
    {
        services.AddAuthorizationBuilder().SetFallbackPolicy(
                new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build())
            .AddPolicy(ApplicationPolicies.SubmitPublicReport, policy => policy.RequireAssertion(
                context => !context.User.Identities.Any(identity => identity.IsAuthenticated)))
            .AddPolicy(ApplicationPolicies.ViewFindings, policy => policy.RequireAuthenticatedUser()
                .RequireRole(ApplicationRoles.Analyst, ApplicationRoles.Developer, ApplicationRoles.Pm, ApplicationRoles.Auditor))
            .AddPolicy(ApplicationPolicies.CreateFinding, policy => policy.RequireAuthenticatedUser()
                .RequireRole(ApplicationRoles.Analyst, ApplicationRoles.Pm))
            .AddPolicy(ApplicationPolicies.UpdateFinding, policy => policy.RequireAuthenticatedUser()
                .RequireRole(ApplicationRoles.Analyst, ApplicationRoles.Developer, ApplicationRoles.Pm))
            .AddPolicy(ApplicationPolicies.AssignFinding, policy => policy.RequireAuthenticatedUser()
                .RequireRole(ApplicationRoles.Analyst, ApplicationRoles.Pm))
            .AddPolicy(ApplicationPolicies.ManageSla, policy => policy.RequireAuthenticatedUser()
                .RequireRole(ApplicationRoles.Pm))
            .AddPolicy(ApplicationPolicies.ManageUserRoles, policy => policy.RequireAuthenticatedUser()
                .RequireRole(ApplicationRoles.Pm))
            .AddPolicy(ApplicationPolicies.ReadAuditTrail, policy => policy.RequireAuthenticatedUser()
                .RequireRole(ApplicationRoles.Pm, ApplicationRoles.Auditor));
    }
}
