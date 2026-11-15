using Api.Authentication;
using Api.Errors;
using Database;
using Database.Repositories;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Service.Interfaces;
using Service.Exceptions;
using Service.Services;

namespace Api.Setup;

public static class DependencyInjection
{
    public static IServiceCollection AddApplicationServices(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.AddLogging(logging =>
        {
            logging.ClearProviders();
            logging.AddJsonConsole();
        });

        var connectionString = configuration.GetConnectionString("DefaultConnection");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "Set ConnectionStrings__DefaultConnection to your PostgreSQL connection string.");
        }

        services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));
        services.AddScoped<ICurrentUserService, CurrentUserService>();
        services.AddScoped<IUserRepository, UserRepository>();

        ConfigureAuthentication(services, configuration, environment);

        services.AddControllers();
        services.AddSwaggerGen();
        services.AddHealthChecks().AddDbContextCheck<AppDbContext>("database");

        var allowedOrigins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        services.AddCors(options =>
        {
            options.AddPolicy("ReactDev", policy => policy
                .WithOrigins(allowedOrigins)
                .AllowCredentials()
                .AllowAnyHeader()
                .AllowAnyMethod());
        });

        services.AddProblemDetails();
        services.AddExceptionHandler<GlobalExceptionHandler>();
        return services;
    }

    private static void ConfigureAuthentication(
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
                options.Scope.Clear();
                options.Scope.Add("openid");
                options.Scope.Add("profile");
                options.Scope.Add("email");
                options.SaveTokens = true;

                // Code responses arrive by top-level GET, allowing Lax cookies even with a separate IdP site.
                options.CorrelationCookie.SameSite = SameSiteMode.Lax;
                options.CorrelationCookie.SecurePolicy = securePolicy;
                options.NonceCookie.SameSite = SameSiteMode.Lax;
                options.NonceCookie.SecurePolicy = securePolicy;

                options.Events.OnTicketReceived = async context =>
                {
                    try
                    {
                        await context.HttpContext.RequestServices.GetRequiredService<ICurrentUserService>()
                            .GetCurrentUserAsync(context.Principal
                                ?? throw new InvalidSessionException(), context.HttpContext.RequestAborted);
                    }
                    catch (InactiveUserException)
                    {
                        context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                            .CreateLogger("Authentication").LogWarning("Inactive application account denied sign-in.");
                        context.HandleResponse();
                        await Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                            title: "Your application account is inactive.").ExecuteAsync(context.HttpContext);
                        return;
                    }
                    // This app only needs the ID token for Keycloak's logout hint, not API/refresh tokens.
                    if (context.Properties is { } properties)
                    {
                        properties.StoreTokens(properties.GetTokens().Where(token => token.Name == "id_token").ToArray());
                    }
                };
                options.Events.OnRemoteFailure = context =>
                {
                    context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                        .CreateLogger("OidcAuthentication")
                        .LogWarning(context.Failure, "OIDC sign-in failed.");
                    context.HandleResponse();
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest,
                        title: "Sign-in failed. Please start the login process again.").ExecuteAsync(context.HttpContext);
                };
                options.Events.OnAccessDenied = context =>
                {
                    context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
                        .CreateLogger("OidcAuthentication").LogWarning("OIDC sign-in was denied.");
                    context.HandleResponse();
                    return Results.Problem(statusCode: StatusCodes.Status403Forbidden,
                        title: "Sign-in was denied.").ExecuteAsync(context.HttpContext);
                };
            });

        services.AddOptions<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme)
            .Configure<IOptions<OidcSettings>>((options, settings) =>
            {
                options.Authority = settings.Value.Authority;
                options.ClientId = settings.Value.ClientId;
                options.ClientSecret = settings.Value.ClientSecret;
                options.SignedOutRedirectUri = settings.Value.FrontendUrl;
            });

        services.AddAuthorizationBuilder().SetFallbackPolicy(
            new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-CSRF-TOKEN";
            options.Cookie.Name = "vms.csrf";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = securePolicy;
        });
    }
}
