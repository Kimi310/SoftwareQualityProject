using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using Api.Authentication;
using Api.Dto;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Service.Audit;
using Service.Dto;
using Service.Interfaces;

namespace Api.Tests;

/// <summary>The status and edit endpoints over HTTP: access, validation, CSRF and how outcomes become responses.</summary>
public sealed class FindingChangeEndpointTests
{
    private static readonly object ValidStatus = new { status = "triaged", version = 3 };
    private static readonly object ValidEdit = new { severity = "low", version = 3 };

    [Theory]
    [InlineData("analyst", 200)]
    [InlineData("developer", 200)]
    [InlineData("pm", 200)]
    [InlineData("auditor", 403)]
    [InlineData("pending", 403)]
    [InlineData(null, 401)]
    public async Task OnlyRolesThatUpdateFindingsGetThrough(string? role, int expected)
    {
        var repository = new FakeFindings();
        using var application = Application(repository);
        using var client = Client(application);

        using var status = await client.SendAsync(await Patch(application, client, role, "/findings/5/status", ValidStatus));
        using var edit = await client.SendAsync(await Patch(application, client, role, "/findings/5", ValidEdit));

        Assert.Equal(expected, (int)status.StatusCode);
        Assert.Equal(expected, (int)edit.StatusCode);
        Assert.Equal(expected == 200 ? 2 : 0, repository.Calls);
    }

    [Fact]
    public async Task TheActorComesFromTheSessionAndInputIsTrimmed()
    {
        var repository = new FakeFindings();
        using var application = Application(repository);
        using var client = Client(application);

        using var status = await client.SendAsync(await Patch(application, client, "developer", "/findings/5/status",
            new { status = "remediated", reason = "  Fixed in 2.4.1.  ", version = 3 }));
        using var edit = await client.SendAsync(await Patch(application, client, "developer", "/findings/5",
            new { title = "  New title ", affectedAsset = " API ", version = 3 }));

        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        Assert.Equal(new FindingStatusUpdate("remediated", "Fixed in 2.4.1.", 3), repository.LastStatus);
        Assert.Equal(new FindingDetailsUpdate("New title", null, "API", null, 3), repository.LastDetails);
        Assert.Equal((AuditActorTypes.User, "developer"), (repository.LastActor!.Type, repository.LastActor.Role));
    }

    [Theory]
    [InlineData("""{"status":"done","version":3}""")]
    [InlineData("""{"status":"remediated","version":3}""")]
    [InlineData("""{"status":"accepted risk","reason":"   ","version":3}""")]
    [InlineData("""{"status":"remediated","reason":"bad \u001b[2J","version":3}""")]
    [InlineData("""{"status":"triaged"}""")]
    [InlineData("""{"version":3}""")]
    public async Task InvalidStatusChangesAreRejected(string body)
    {
        var repository = new FakeFindings();
        using var application = Application(repository);
        using var client = Client(application);
        using var response = await client.SendAsync(
            await Patch(application, client, "pm", "/findings/5/status", body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, repository.Calls);
    }

    [Theory]
    [InlineData("""{"version":3}""")]
    [InlineData("""{"title":"   ","version":3}""")]
    [InlineData("""{"severity":"urgent","version":3}""")]
    [InlineData("""{"title":"ok"}""")]
    public async Task InvalidEditsAreRejected(string body)
    {
        var repository = new FakeFindings();
        using var application = Application(repository);
        using var client = Client(application);
        using var response = await client.SendAsync(await Patch(application, client, "pm", "/findings/5", body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, repository.Calls);
    }

    [Fact]
    public async Task OversizedEditsAreRejected()
    {
        var repository = new FakeFindings();
        using var application = Application(repository);
        using var client = Client(application);
        using var tooLong = await client.SendAsync(await Patch(application, client, "pm", "/findings/5",
            new { description = new string('a', 10001), version = 3 }));
        using var tooBig = await client.SendAsync(await Patch(application, client, "pm", "/findings/5/status",
            new { status = "remediated", reason = new string('a', 5000), version = 3 }));

        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.True(tooBig.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge);
        Assert.Equal(0, repository.Calls);
    }

    [Fact]
    public async Task ChangesNeedACsrfToken()
    {
        var repository = new FakeFindings();
        using var application = Application(repository);
        using var client = Client(application);
        foreach (var path in new[] { "/findings/5/status", "/findings/5" })
        {
            using var request = new HttpRequestMessage(HttpMethod.Patch, path)
            {
                Content = JsonContent.Create(path.EndsWith("status") ? ValidStatus : ValidEdit)
            };
            request.Headers.Add("Cookie", SessionCookie(application, "pm"));
            using var response = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Equal(0, repository.Calls);
    }

    [Theory]
    [InlineData(FindingChangeOutcome.NotFound, 404)]
    [InlineData(FindingChangeOutcome.Conflict, 409)]
    [InlineData(FindingChangeOutcome.Forbidden, 403)]
    [InlineData(FindingChangeOutcome.Invalid, 400)]
    public async Task OutcomesBecomeResponses(FindingChangeOutcome outcome, int expected)
    {
        var repository = new FakeFindings { Outcome = outcome };
        using var application = Application(repository);
        using var client = Client(application);
        using var response = await client.SendAsync(
            await Patch(application, client, "analyst", "/findings/5/status", ValidStatus));
        Assert.Equal(expected, (int)response.StatusCode);
    }

    [Fact]
    public async Task APerFindingRefusalIsLogged()
    {
        var repository = new FakeFindings { Outcome = FindingChangeOutcome.Forbidden };
        var logs = new AuditEventsTests.RecordingLoggerProvider();
        using var application = Application(repository, logs);
        using var client = Client(application);
        using var response = await client.SendAsync(
            await Patch(application, client, "developer", "/findings/5", ValidEdit));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var denied = Assert.Single(logs.Entries, e => e.EventId == LoggingAuthorizationResultHandler.DeniedEvent);
        Assert.Contains("/findings/5", denied.Message);
        Assert.Contains("developer", denied.Message);
        // The reason for the log stays out of the response.
        Assert.DoesNotContain("may not", await response.Content.ReadAsStringAsync());
    }

    private static WebApplicationFactory<Program> Application(
        FakeFindings repository, AuditEventsTests.RecordingLoggerProvider? logs = null) =>
        new AuthenticationApplication().WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.Replace(ServiceDescriptor.Scoped<IFindingRepository>(_ => repository));
            if (logs is not null)
                services.AddSingleton<ILoggerProvider>(logs);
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
            new Claim("iss", "https://identity.example.test"), new Claim("sub", "change-test"), new Claim("role", role)
        ], "test", "sub", "role"));
        var options = application.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var ticket = new AuthenticationTicket(principal, CookieAuthenticationDefaults.AuthenticationScheme);
        return $"{options.Cookie.Name}={options.TicketDataFormat.Protect(ticket)}";
    }

    private static async Task<HttpRequestMessage> Patch(
        WebApplicationFactory<Program> application, HttpClient client, string? role, string path, object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Patch, path)
        {
            Content = body is string json
                ? new StringContent(json, System.Text.Encoding.UTF8, "application/json")
                : JsonContent.Create(body)
        };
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

    private sealed class FakeFindings : IFindingRepository
    {
        public FindingChangeOutcome Outcome { get; init; } = FindingChangeOutcome.Updated;
        public int Calls { get; private set; }
        public FindingStatusUpdate? LastStatus { get; private set; }
        public FindingDetailsUpdate? LastDetails { get; private set; }
        public AuditActor? LastActor { get; private set; }

        private static readonly FindingDetail Detail = new(5, "Title", "Description", "Website", "high",
            new DateOnly(2026, 12, 1), "triaged", "internal", null, null, null, false,
            new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), 4);

        private FindingChangeResult Result() => Outcome switch
        {
            FindingChangeOutcome.Updated => FindingChangeResult.Updated(Detail),
            FindingChangeOutcome.NotFound => FindingChangeResult.NotFound,
            FindingChangeOutcome.Conflict => FindingChangeResult.Conflict,
            FindingChangeOutcome.Forbidden => FindingChangeResult.Forbidden("role developer may not change finding 5"),
            _ => FindingChangeResult.Invalid("Reason", "Give a reason for closing this finding.")
        };

        public Task<FindingChangeResult> UpdateStatusAsync(
            int id, FindingStatusUpdate update, AuditActor actor, CancellationToken cancellationToken)
        {
            Calls++;
            (LastStatus, LastActor) = (update, actor);
            return Task.FromResult(Result());
        }

        public Task<FindingChangeResult> UpdateDetailsAsync(
            int id, FindingDetailsUpdate update, AuditActor actor, CancellationToken cancellationToken)
        {
            Calls++;
            (LastDetails, LastActor) = (update, actor);
            return Task.FromResult(Result());
        }

        public Task<FindingSummary> CreateAsync(NewFinding finding, AuditActor actor, string? reporterEmail,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<FindingSummary>> ListAsync(int page, FindingFilter filter,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<FindingAssignee>> ListAssigneesAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<FindingSummaryStats> GetSummaryStatsAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<FindingDetail?> GetAsync(int id, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<FindingAssignmentResult> UpdateAssignmentAsync(int id, FindingAssignmentUpdate update,
            AuditActor actor, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
