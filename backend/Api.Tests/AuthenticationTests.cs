using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Api.Authentication;
using Api.Dto;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Service.Dto;
using Service.Interfaces;
using Service.Authorization;

namespace Api.Tests;

public sealed class AuthenticationTests : IClassFixture<AuthenticationApplication>
{
    private readonly AuthenticationApplication _application;
    private readonly HttpClient _client;

    public AuthenticationTests(AuthenticationApplication application)
    {
        _application = application;
        _client = application.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://api.example.test"),
            AllowAutoRedirect = false,
            HandleCookies = false
        });
    }

    [Theory]
    [InlineData("/auth/me")]
    [InlineData("/auth/csrf")]
    public async Task AnonymousApiRequestsReturn401InsteadOfRedirecting(string path)
    {
        using var response = await _client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task AnonymousLogoutIsRejected()
    {
        using var response = await _client.PostAsync("/auth/logout", null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Fact]
    public async Task LoginUsesCodeFlowPkceAndTheBackendCallback()
    {
        using var response = await _client.GetAsync("/auth/login?returnUrl=https://untrusted.example");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = Assert.IsType<Uri>(response.Headers.Location);
        Assert.Equal("https://identity.example.test/authorize", location.GetLeftPart(UriPartial.Path));
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal("vms-backend", query["client_id"]);
        Assert.Equal("code", query["response_type"]);
        Assert.True(!query.TryGetValue("response_mode", out var mode) || mode == "query");
        Assert.Equal("S256", query["code_challenge_method"]);
        Assert.False(string.IsNullOrEmpty(query["code_challenge"]));
        Assert.False(string.IsNullOrEmpty(query["nonce"]));
        Assert.Equal("https://api.example.test/signin-oidc", query["redirect_uri"]);
        Assert.DoesNotContain("client_secret", query.Keys);
        var options = _application.Services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>()
            .Get(OpenIdConnectDefaults.AuthenticationScheme);
        Assert.Equal(OpenIdConnectResponseMode.Query, options.ResponseMode);
        var properties = options.StateDataFormat.Unprotect(query["state"]);
        Assert.Equal(AuthenticationApplication.FrontendUrl, properties?.RedirectUri);
        var cookies = response.Headers.GetValues("Set-Cookie").ToArray();
        Assert.Contains(cookies, cookie => cookie.Contains(".AspNetCore.Correlation.")
                                          && cookie.Contains("httponly", StringComparison.OrdinalIgnoreCase)
                                          && cookie.Contains("secure", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task OidcCallbackPreservesIdentityAndStoresOnlyTheIdToken()
    {
        using var login = await _client.GetAsync("/auth/login");
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        var authorization = QueryHelpers.ParseQuery(Assert.IsType<Uri>(login.Headers.Location).Query);
        var callbackUrl = QueryHelpers.AddQueryString("/signin-oidc", new Dictionary<string, string?>
        {
            ["code"] = authorization["nonce"],
            ["state"] = authorization["state"]
        });
        using var callback = new HttpRequestMessage(HttpMethod.Get, callbackUrl);
        callback.Headers.Add("Cookie", string.Join("; ",
            login.Headers.GetValues("Set-Cookie").Select(cookie => cookie.Split(';')[0])));
        using var response = await _client.SendAsync(callback);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal(AuthenticationApplication.FrontendUrl, response.Headers.Location?.AbsoluteUri);
        var cookieHeader = string.Join("; ", response.Headers.GetValues("Set-Cookie")
            .Where(cookie => cookie.StartsWith("vms.session"))
            .Select(cookie => cookie.Split(';')[0]));
        var context = new DefaultHttpContext();
        context.Request.Headers.Cookie = cookieHeader;
        var options = _application.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var cookie = options.CookieManager.GetRequestCookie(context, options.Cookie.Name!);
        Assert.NotNull(cookie);
        var ticket = options.TicketDataFormat.Unprotect(cookie);
        Assert.NotNull(ticket);
        Assert.Equal("https://identity.example.test", ticket.Principal.FindFirstValue("iss"));
        Assert.Equal("test-subject", ticket.Principal.FindFirstValue("sub"));
        Assert.Equal("id_token", Assert.Single(ticket.Properties.GetTokens()).Name);

        using var me = new HttpRequestMessage(HttpMethod.Get, "/auth/me");
        me.Headers.Add("Cookie", cookieHeader);
        using var identity = await _client.SendAsync(me);
        Assert.Equal(HttpStatusCode.OK, identity.StatusCode);
    }

    [Fact]
    public async Task CurrentUserReturnsIdentityWithoutTokens()
    {
        using var request = AuthenticatedRequest(HttpMethod.Get, "/auth/me");
        using var response = await _client.SendAsync(request);
        var user = await response.Content.ReadFromJsonAsync<CurrentUserResponse>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.NotNull(user);
        Assert.Equal("https://identity.example.test", user.Issuer);
        Assert.Equal("test-subject", user.Subject);
        Assert.Equal("test", user.Username);
        Assert.Null(user.Email);
        Assert.True(user.Id > 0);
        Assert.Equal("pending", user.Role);
        Assert.DoesNotContain("test-id-token", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task CurrentUserEndpointDelegatesToTheInjectedService()
    {
        var service = new StubCurrentUserService();
        using var application = _application.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<ICurrentUserService>(service))));
        using var client = application.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://api.example.test"),
            AllowAutoRedirect = false,
            HandleCookies = false
        });
        using var request = AuthenticatedRequest(HttpMethod.Get, "/auth/me", services: application.Services);
        using var response = await client.SendAsync(request);
        var user = await response.Content.ReadFromJsonAsync<CurrentUserResponse>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(user);
        Assert.Equal("service-subject", user.Subject);
        Assert.Equal("test-subject", service.Principal?.FindFirstValue("sub"));
    }

    [Fact]
    public async Task ConflictingKeycloakRolesDoNotIssueASession()
    {
        using var application = new AuthenticationApplication
        {
            Roles = [ApplicationRoles.Analyst, ApplicationRoles.Pm]
        };
        using var client = application.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://api.example.test"), AllowAutoRedirect = false, HandleCookies = false
        });
        using var response = await CompleteLoginAsync(client);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain(response.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : [],
            cookie => cookie.StartsWith("vms.session"));
    }

    [Theory]
    [InlineData("analyst", "analyst")]
    [InlineData("developer", "developer")]
    [InlineData("pm", "pm")]
    [InlineData("auditor", "auditor")]
    [InlineData("admin", "pending")]
    [InlineData("analyst,admin", "analyst")]
    [InlineData("analyst,analyst", "analyst")]
    [InlineData(null, "pending")]
    public async Task KeycloakRolesAreMappedIntoTheCookieAndCurrentUser(string? roles, string expectedRole)
    {
        using var application = new AuthenticationApplication { Roles = roles?.Split(',') ?? [] };
        using var client = application.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://api.example.test"), AllowAutoRedirect = false, HandleCookies = false
        });
        using var response = await CompleteLoginAsync(client);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var cookieHeader = string.Join("; ", response.Headers.GetValues("Set-Cookie")
            .Where(cookie => cookie.StartsWith("vms.session")).Select(cookie => cookie.Split(';')[0]));
        var context = new DefaultHttpContext();
        context.Request.Headers.Cookie = cookieHeader;
        var options = application.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var cookie = options.CookieManager.GetRequestCookie(context, options.Cookie.Name!);
        var ticket = options.TicketDataFormat.Unprotect(Assert.IsType<string>(cookie));
        Assert.NotNull(ticket);
        var mappedRoles = ticket.Principal.FindAll(ApplicationRoles.ClaimType).Select(claim => claim.Value).ToArray();
        Assert.All(mappedRoles, role => Assert.True(ApplicationRoles.IsRecognized(role)));
        Assert.Equal(expectedRole != ApplicationRoles.Pending, ticket.Principal.IsInRole(expectedRole));
        Assert.Equal(expectedRole == ApplicationRoles.Pm, ticket.Principal.IsInRole(ApplicationRoles.Pm));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/auth/me");
        request.Headers.Add("Cookie", cookieHeader);
        using var me = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
        var user = await me.Content.ReadFromJsonAsync<CurrentUserResponse>();
        Assert.Equal(expectedRole, user?.Role);
    }

    [Theory]
    [InlineData(ApplicationPolicies.ViewFindings, "analyst,developer,pm,auditor")]
    [InlineData(ApplicationPolicies.CreateFinding, "analyst,pm")]
    [InlineData(ApplicationPolicies.UpdateFinding, "analyst,developer,pm")]
    [InlineData(ApplicationPolicies.AssignFinding, "analyst,pm")]
    [InlineData(ApplicationPolicies.ManageSla, "pm")]
    [InlineData(ApplicationPolicies.ManageUserRoles, "pm")]
    [InlineData(ApplicationPolicies.ReadAuditTrail, "pm,auditor")]
    public async Task PoliciesMatchTheSpecifiedRolePermissions(string policy, string allowedRoles)
    {
        using var scope = _application.Services.CreateScope();
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        foreach (var role in new[] { "analyst", "developer", "pm", "auditor", "pending", "admin" })
        {
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ApplicationRoles.ClaimType, role)], "test", "name", ApplicationRoles.ClaimType));
            var result = await authorization.AuthorizeAsync(principal, null, policy);
            Assert.Equal(allowedRoles.Split(',').Contains(role), result.Succeeded);
        }
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ApplicationRoles.ClaimType, ApplicationRoles.Pm)], null, "name", ApplicationRoles.ClaimType));
        Assert.False((await authorization.AuthorizeAsync(anonymous, null, policy)).Succeeded);
    }

    private static async Task<HttpResponseMessage> CompleteLoginAsync(HttpClient client)
    {
        using var login = await client.GetAsync("/auth/login");
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        var authorization = QueryHelpers.ParseQuery(Assert.IsType<Uri>(login.Headers.Location).Query);
        using var callback = new HttpRequestMessage(HttpMethod.Get,
            QueryHelpers.AddQueryString("/signin-oidc", new Dictionary<string, string?>
            {
                ["code"] = authorization["nonce"], ["state"] = authorization["state"]
            }));
        callback.Headers.Add("Cookie", string.Join("; ",
            login.Headers.GetValues("Set-Cookie").Select(cookie => cookie.Split(';')[0])));
        return await client.SendAsync(callback);
    }

    [Fact]
    public async Task InactiveAccountDoesNotReceiveASessionOnSignIn()
    {
        using var application = _application.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IUserRepository>(
                new TestUserRepository { Active = false }))));
        using var client = application.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://api.example.test"), AllowAutoRedirect = false, HandleCookies = false
        });
        using var login = await client.GetAsync("/auth/login");
        var authorization = QueryHelpers.ParseQuery(Assert.IsType<Uri>(login.Headers.Location).Query);
        using var callback = new HttpRequestMessage(HttpMethod.Get,
            QueryHelpers.AddQueryString("/signin-oidc", new Dictionary<string, string?>
            {
                ["code"] = authorization["nonce"], ["state"] = authorization["state"]
            }));
        callback.Headers.Add("Cookie", string.Join("; ",
            login.Headers.GetValues("Set-Cookie").Select(cookie => cookie.Split(';')[0])));
        using var response = await client.SendAsync(callback);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain(response.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : [],
            cookie => cookie.StartsWith("vms.session"));
    }

    [Fact]
    public async Task InactiveAccountCannotInitializeFrontendSession()
    {
        using var application = _application.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IUserRepository>(
                new TestUserRepository { Active = false }))));
        using var client = application.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://api.example.test"), AllowAutoRedirect = false, HandleCookies = false
        });
        using var request = AuthenticatedRequest(HttpMethod.Get, "/auth/me", services: application.Services);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task SessionsWithoutOidcIdentityAreRejected()
    {
        using var request = AuthenticatedRequest(HttpMethod.Get, "/auth/me", includeSubject: false);
        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid-token")]
    public async Task LogoutRequiresAValidCsrfToken(string? token)
    {
        using var request = AuthenticatedRequest(HttpMethod.Post, "/auth/logout");
        if (token is not null)
        {
            request.Headers.Add("X-CSRF-TOKEN", token);
        }
        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(response.Headers.Location);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ValidLogoutClearsSessionAndRedirectsToKeycloak(bool useForm)
    {
        using var csrfRequest = AuthenticatedRequest(HttpMethod.Get, "/auth/csrf");
        using var csrfResponse = await _client.SendAsync(csrfRequest);
        Assert.Equal(HttpStatusCode.OK, csrfResponse.StatusCode);
        Assert.True(csrfResponse.Headers.CacheControl?.NoStore);
        var token = await csrfResponse.Content.ReadFromJsonAsync<CsrfTokenResponse>();
        Assert.NotNull(token);
        var csrfCookie = Assert.Single(csrfResponse.Headers.GetValues("Set-Cookie"),
            cookie => cookie.StartsWith("vms.csrf="));

        using var logout = AuthenticatedRequest(HttpMethod.Post, "/auth/logout");
        var session = Assert.Single(logout.Headers.GetValues("Cookie"));
        logout.Headers.Remove("Cookie");
        logout.Headers.Add("Cookie", $"{session}; {csrfCookie.Split(';')[0]}");
        if (useForm)
        {
            logout.Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token.RequestToken
            });
        }
        else
        {
            logout.Headers.Add("X-CSRF-TOKEN", token.RequestToken);
        }
        using var response = await _client.SendAsync(logout);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var location = Assert.IsType<Uri>(response.Headers.Location);
        Assert.Equal("https://identity.example.test/logout", location.GetLeftPart(UriPartial.Path));
        var query = QueryHelpers.ParseQuery(location.Query);
        Assert.Equal("test-id-token", query["id_token_hint"]);
        Assert.Equal("https://api.example.test/signout-callback-oidc", query["post_logout_redirect_uri"]);
        Assert.Contains(response.Headers.GetValues("Set-Cookie"), cookie => cookie.StartsWith("vms.session=;"));
    }

    [Theory]
    [InlineData("https://frontend.example.test", true)]
    [InlineData("https://untrusted.example", false)]
    public async Task CorsOnlyAllowsConfiguredOriginWithCredentials(string origin, bool allowed)
    {
        using var request = new HttpRequestMessage(HttpMethod.Options, "/auth/me");
        request.Headers.Add("Origin", origin);
        request.Headers.Add("Access-Control-Request-Method", "GET");
        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(allowed, response.Headers.Contains("Access-Control-Allow-Origin"));
        if (allowed)
        {
            Assert.Equal(origin, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
            Assert.Equal("true", Assert.Single(response.Headers.GetValues("Access-Control-Allow-Credentials")));
        }
    }

    [Fact]
    public async Task InvalidOidcStateDoesNotCreateSession()
    {
        using var response = await _client.GetAsync("/signin-oidc?code=invalid&state=invalid");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(response.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : [],
            cookie => cookie.StartsWith("vms.session="));
    }

    [Theory]
    [InlineData("https://identity.example.test/realms/vms", false, true)]
    [InlineData("http://keycloak.vms.test:6060/realms/vms", true, true)]
    [InlineData("http://identity.example.test", false, false)]
    [InlineData("https://user:password@identity.example.test", false, false)]
    [InlineData("https://identity.example.test?query=value", false, false)]
    [InlineData("https://identity.example.test#fragment", false, false)]
    [InlineData("/relative", true, false)]
    [InlineData("ftp://identity.example.test", true, false)]
    public void OidcUrlsRequireSafeAbsoluteUrls(string value, bool development, bool valid)
    {
        Assert.Equal(valid, OidcSettings.IsValidUrl(value, development));
    }

    private HttpRequestMessage AuthenticatedRequest(HttpMethod method, string path,
        bool includeSubject = true, IServiceProvider? services = null)
    {
        var claims = new List<Claim>
        {
            new("iss", "https://identity.example.test"),
            new("preferred_username", "test")
        };
        if (includeSubject)
        {
            claims.Add(new Claim("sub", "test-subject"));
        }
        var identity = new ClaimsIdentity(claims, "test", "preferred_username", "role");
        var properties = new AuthenticationProperties();
        properties.StoreTokens([new AuthenticationToken { Name = "id_token", Value = "test-id-token" }]);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), properties,
            CookieAuthenticationDefaults.AuthenticationScheme);
        var options = (services ?? _application.Services).GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("Cookie", $"{options.Cookie.Name}={options.TicketDataFormat.Protect(ticket)}");
        return request;
    }

    private sealed class StubCurrentUserService : ICurrentUserService
    {
        public ClaimsPrincipal? Principal { get; private set; }

        public Task<AuthenticatedUser> GetCurrentUserAsync(
            ClaimsPrincipal principal, CancellationToken cancellationToken)
        {
            Principal = principal;
            return Task.FromResult(new AuthenticatedUser(
                "https://identity.example.test", "service-subject", "test", null, null, 1, "test", "pending"));
        }
    }
}

public sealed class AuthenticationApplication : WebApplicationFactory<Program>
{
    internal static string SessionCookie(WebApplicationFactory<Program> application, string role)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("iss", "https://identity.example.test"), new Claim("sub", "finding-test"),
            new Claim("role", role)
        ], "test", "sub", "role"));
        var options = application.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var ticket = new AuthenticationTicket(principal, CookieAuthenticationDefaults.AuthenticationScheme);
        return $"{options.Cookie.Name}={options.TicketDataFormat.Protect(ticket)}";
    }

    public const string FrontendUrl = "https://frontend.example.test/";
    public string[] Roles { get; init; } = [];
    private readonly RsaSecurityKey _signingKey = new(RSA.Create(2048)) { KeyId = "test-key" };

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:DefaultConnection",
            "Host=localhost;Database=unused;Username=unused;Password=unused");
        builder.UseSetting("Authentication:Oidc:Authority", "https://identity.example.test");
        builder.UseSetting("Authentication:Oidc:ClientId", "vms-backend");
        builder.UseSetting("Authentication:Oidc:ClientSecret", "integration-test-only");
        builder.UseSetting("Authentication:Oidc:FrontendUrl", FrontendUrl);
        builder.UseSetting("Cors:AllowedOrigins:0", "https://frontend.example.test");
        builder.ConfigureServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IUserRepository>(new TestUserRepository()));
            services.AddDataProtection().UseEphemeralDataProtectionProvider();
            services.PostConfigure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, options =>
            {
                var configuration = new OpenIdConnectConfiguration
                {
                    Issuer = "https://identity.example.test",
                    AuthorizationEndpoint = "https://identity.example.test/authorize",
                    TokenEndpoint = "https://identity.example.test/token",
                    EndSessionEndpoint = "https://identity.example.test/logout"
                };
                configuration.SigningKeys.Add(_signingKey);
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                options.Backchannel = new HttpClient(new TokenEndpointHandler(_signingKey, Roles));
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _signingKey.Rsa.Dispose();
        }
    }

    private sealed class TokenEndpointHandler(RsaSecurityKey signingKey, string[] roles) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://identity.example.test/token", request.RequestUri?.AbsoluteUri);
            var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
            Assert.Equal("authorization_code", form["grant_type"]);
            Assert.False(string.IsNullOrEmpty(form["code_verifier"]));
            var now = DateTime.UtcNow;
            var token = new JwtSecurityToken(
                issuer: "https://identity.example.test",
                audience: "vms-backend",
                claims:
                [
                    new Claim("sub", "test-subject"),
                    new Claim("preferred_username", "test"),
                    new Claim(ApplicationRoles.KeycloakClaim, JsonSerializer.Serialize(roles), JsonClaimValueTypes.JsonArray),
                    new Claim(ApplicationRoles.ClaimType, "pm"),
                    new Claim("nonce", form["code"].ToString()),
                    new Claim("iat", new DateTimeOffset(now).ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64)
                ],
                notBefore: now.AddMinutes(-1),
                expires: now.AddMinutes(5),
                signingCredentials: new SigningCredentials(signingKey, SecurityAlgorithms.RsaSha256));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    id_token = new JwtSecurityTokenHandler().WriteToken(token),
                    access_token = "test-access-token",
                    refresh_token = "test-refresh-token",
                    token_type = "Bearer",
                    expires_in = 300
                })
            };
        }
    }
}
