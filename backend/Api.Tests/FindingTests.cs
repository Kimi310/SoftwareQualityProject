using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Api.Dto;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Service.Dto;
using Service.Interfaces;

namespace Api.Tests;

public sealed class FindingTests
{
    [Theory]
    [InlineData("analyst", 201)]
    [InlineData("pm", 201)]
    [InlineData("developer", 403)]
    [InlineData("auditor", 403)]
    [InlineData("pending", 403)]
    [InlineData(null, 401)]
    public async Task OnlyAnalystsAndPmsCanCreate(string? role, int expectedStatus)
    {
        var repository = new RecordingRepository();
        using var application = Application(repository);
        using var client = Client(application);
        using var request = await Submission(application, client, role, ValidFinding());
        using var response = await client.SendAsync(request);
        Assert.Equal(expectedStatus, (int)response.StatusCode);

        if (expectedStatus != 201)
        {
            Assert.Empty(repository.Created);
            return;
        }

        var created = Assert.Single(repository.Created);
        Assert.Equal(new FindingDetails("Example", "Description", "Website", "high"), created.Details);
        Assert.Equal(1, created.UserId);
        Assert.Null(created.Email);
        var summary = await response.Content.ReadFromJsonAsync<FindingSummary>();
        Assert.NotNull(summary);
        Assert.Equal("new", summary.Status);
        Assert.Equal("internal", summary.Source);
        Assert.True(response.Headers.CacheControl?.NoStore);

        using var listRequest = new HttpRequestMessage(HttpMethod.Get, "/findings");
        listRequest.Headers.Add("Cookie", SessionCookie(application, role!));
        using var listResponse = await client.SendAsync(listRequest);
        Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
        Assert.Equal(summary, Assert.Single((await listResponse.Content.ReadFromJsonAsync<FindingSummary[]>())!));
        Assert.DoesNotContain("reporterEmail", await listResponse.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("analyst", 200)]
    [InlineData("pm", 200)]
    [InlineData("developer", 200)]
    [InlineData("auditor", 200)]
    [InlineData("pending", 403)]
    [InlineData(null, 401)]
    public async Task ListRequiresAnAuthorizedRole(string? role, int expectedStatus)
    {
        var repository = new RecordingRepository();
        using var application = Application(repository);
        using var client = Client(application);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/findings?page=2");
        if (role is not null) request.Headers.Add("Cookie", SessionCookie(application, role));
        using var response = await client.SendAsync(request);
        Assert.Equal(expectedStatus, (int)response.StatusCode);
        Assert.Equal(expectedStatus == 200 ? 2 : null, repository.LastPage);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("invalid")]
    public async Task CreationRequiresCsrfProtection(string? token)
    {
        var repository = new RecordingRepository();
        using var application = Application(repository);
        using var client = Client(application);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/findings")
        {
            Content = JsonContent.Create(ValidFinding())
        };
        request.Headers.Add("Cookie", SessionCookie(application, "analyst"));
        if (token is not null) request.Headers.Add("X-CSRF-TOKEN", token);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(repository.Created);
    }

    [Theory]
    [InlineData("title", " ")]
    [InlineData("description", "")]
    [InlineData("affectedAsset", "")]
    [InlineData("severity", "urgent")]
    public async Task InvalidFieldsAreRejected(string field, string value)
    {
        var repository = new RecordingRepository();
        using var application = Application(repository);
        using var client = Client(application);
        var body = ValidFinding();
        body[field] = value;
        using var request = await Submission(application, client, "analyst", body);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Contains(problem.Errors.Keys, key => key.Equals(field, StringComparison.OrdinalIgnoreCase));
        Assert.Empty(repository.Created);
    }

    [Fact]
    public async Task InactiveAccountsCannotCreateOrList()
    {
        var repository = new RecordingRepository();
        using var application = Application(repository, active: false);
        using var client = Client(application);
        using var request = await Submission(application, client, "analyst", ValidFinding());
        using var response = await client.SendAsync(request);
        using var list = new HttpRequestMessage(HttpMethod.Get, "/findings");
        list.Headers.Add("Cookie", SessionCookie(application, "analyst"));
        using var listResponse = await client.SendAsync(list);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, listResponse.StatusCode);
        Assert.Empty(repository.Created);
        Assert.Null(repository.LastPage);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1000001)]
    public async Task InvalidPagesAreRejected(int page)
    {
        var repository = new RecordingRepository();
        using var application = Application(repository);
        using var client = Client(application);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/findings?page={page}");
        request.Headers.Add("Cookie", SessionCookie(application, "auditor"));
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(repository.LastPage);
    }

    [Fact]
    public async Task PublicReportsStillUseExternalIdentityWithoutReturningDetails()
    {
        var repository = new RecordingRepository();
        using var application = Application(repository);
        using var client = Client(application);
        var report = ValidFinding();
        report["reporterEmail"] = "reporter@example.invalid";
        using var response = await client.PostAsJsonAsync("/public/reports", report);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var saved = Assert.Single(repository.Created);
        Assert.Null(saved.UserId);
        Assert.Equal("reporter@example.invalid", saved.Email);
        Assert.Empty(await response.Content.ReadAsStringAsync());
    }

    private static Dictionary<string, object> ValidFinding() => new()
    {
        ["title"] = "  Example  ", ["description"] = "  Description  ",
        ["affectedAsset"] = "  Website  ", ["severity"] = "high",
        ["status"] = "remediated", ["source"] = "external", ["reportedByUserId"] = 999,
        ["reporterEmail"] = "ignored@example.invalid", ["discoveryDate"] = "1900-01-01"
    };

    private static WebApplicationFactory<Program> Application(RecordingRepository repository, bool active = true) =>
        new AuthenticationApplication().WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IFindingRepository>(repository));
            services.Replace(ServiceDescriptor.Singleton<IUserRepository>(new TestUserRepository { Active = active }));
        }));

    private static HttpClient Client(WebApplicationFactory<Program> application) =>
        application.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://api.example.test"), AllowAutoRedirect = false, HandleCookies = false
        });

    private static string SessionCookie(WebApplicationFactory<Program> application, string role)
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

    private static async Task<HttpRequestMessage> Submission(
        WebApplicationFactory<Program> application, HttpClient client, string? role, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/findings") { Content = JsonContent.Create(body) };
        if (role is null) return request;
        var cookie = SessionCookie(application, role);
        using var csrfRequest = new HttpRequestMessage(HttpMethod.Get, "/auth/csrf");
        csrfRequest.Headers.Add("Cookie", cookie);
        using var csrfResponse = await client.SendAsync(csrfRequest);
        csrfResponse.EnsureSuccessStatusCode();
        var csrf = await csrfResponse.Content.ReadFromJsonAsync<CsrfTokenResponse>();
        var csrfCookie = Assert.Single(csrfResponse.Headers.GetValues("Set-Cookie"),
            value => value.StartsWith("vms.csrf=")).Split(';')[0];
        request.Headers.Add("Cookie", $"{cookie}; {csrfCookie}");
        request.Headers.Add("X-CSRF-TOKEN", csrf!.RequestToken);
        return request;
    }

    private sealed class RecordingRepository : IFindingRepository
    {
        public List<(FindingDetails Details, int? UserId, string? Email)> Created { get; } = [];
        private readonly List<FindingSummary> _summaries = [];
        public int? LastPage { get; private set; }

        public Task<FindingSummary> CreateAsync(
            FindingDetails finding, int? reportedByUserId, string? reporterEmail, CancellationToken cancellationToken)
        {
            Created.Add((finding, reportedByUserId, reporterEmail));
            var summary = new FindingSummary(Created.Count, finding.Title, finding.AffectedAsset,
                finding.Severity, DateOnly.FromDateTime(DateTime.UtcNow), "new",
                reportedByUserId.HasValue ? "internal" : "external");
            _summaries.Add(summary);
            return Task.FromResult(summary);
        }

        public Task<IReadOnlyList<FindingSummary>> ListAsync(int page, CancellationToken cancellationToken)
        {
            LastPage = page;
            return Task.FromResult<IReadOnlyList<FindingSummary>>(_summaries);
        }

        public Task<FindingSummaryStats> GetSummaryStatsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new FindingSummaryStats(
                new Dictionary<string, int>(), new Dictionary<string, int>(), 0, 0));
    }
}