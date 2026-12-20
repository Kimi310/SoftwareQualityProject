using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text.Json;
using Api.Authentication;
using Database;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Service.Audit;
using Service.Interfaces;

namespace Api.Tests;

/// <summary>The audit trail over HTTP: who may read it, that nobody can write it, and that refusals are logged.</summary>
public sealed class AuditEventsTests
{
    [Theory]
    [InlineData("pm", 200)]
    [InlineData("auditor", 200)]
    [InlineData("analyst", 403)]
    [InlineData("developer", 403)]
    [InlineData("pending", 403)]
    [InlineData(null, 401)]
    public async Task OnlyPmsAndAuditorsCanReadTheTrail(string? role, int expectedStatus)
    {
        using var application = Application(new FakeAudit());
        using var client = Client(application);

        using var list = await client.SendAsync(Get(application, role, "/audit-events"));
        using var integrity = await client.SendAsync(Get(application, role, "/audit-events/integrity"));

        Assert.Equal(expectedStatus, (int)list.StatusCode);
        Assert.Equal(expectedStatus, (int)integrity.StatusCode);
    }

    [Fact]
    public async Task InactiveAccountsCannotReadTheTrail()
    {
        using var application = Application(new FakeAudit(), active: false);
        using var client = Client(application);
        using var response = await client.SendAsync(Get(application, "auditor", "/audit-events"));
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task RefusedRequestsAreLogged()
    {
        var logs = new RecordingLoggerProvider();
        using var application = Application(new FakeAudit(), logs: logs);
        using var client = Client(application);
        using var response = await client.SendAsync(Get(application, "developer", "/audit-events?findingId=3"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var denied = Assert.Single(logs.Entries, e => e.EventId == LoggingAuthorizationResultHandler.DeniedEvent);
        Assert.Contains("/audit-events", denied.Message);
        Assert.Contains("developer", denied.Message);
        // The query string is not logged.
        Assert.DoesNotContain("findingId", denied.Message);
    }

    [Fact]
    public async Task ReadsAreLoggedAndFiltersReachTheRepository()
    {
        var audit = new FakeAudit();
        var logs = new RecordingLoggerProvider();
        using var application = Application(audit, logs: logs);
        using var client = Client(application);
        using var response = await client.SendAsync(Get(application, "auditor",
            "/audit-events?findingId=3&action=assignee_changed&actorUserId=9&from=2027-01-01T00:00:00Z&to=2027-02-01T00:00:00%2B01:00&page=2"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(2, audit.LastPage);
        Assert.Equal(new AuditQuery(3, AuditActions.AssigneeChanged, 9,
            new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2027, 1, 31, 23, 0, 0, DateTimeKind.Utc)),
            audit.LastQuery);
        Assert.Contains(logs.Entries, e => e.EventId.Name == "AuditTrailRead");

        var events = await response.Content.ReadFromJsonAsync<JsonElement>();
        var first = events[0];
        Assert.Equal("assignee_changed", first.GetProperty("action").GetString());
        Assert.Equal("dueAt", first.GetProperty("details").GetProperty("changes")[0].GetProperty("field").GetString());
    }

    [Theory]
    [InlineData("action=deleted_quietly")]
    [InlineData("findingId=0")]
    [InlineData("actorUserId=-1")]
    [InlineData("page=0")]
    [InlineData("from=2027-02-01T00:00:00Z&to=2027-01-01T00:00:00Z")]
    [InlineData("from=yesterday")]
    public async Task InvalidFiltersAreRejected(string query)
    {
        var audit = new FakeAudit();
        using var application = Application(audit);
        using var client = Client(application);
        using var response = await client.SendAsync(Get(application, "pm", $"/audit-events?{query}"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(audit.LastQuery);
    }

    [Theory]
    [InlineData("POST", "/audit-events")]
    [InlineData("PUT", "/audit-events")]
    [InlineData("PATCH", "/audit-events")]
    [InlineData("DELETE", "/audit-events")]
    [InlineData("DELETE", "/audit-events/1")]
    [InlineData("PUT", "/audit-events/1")]
    public async Task TheTrailCannotBeChangedThroughTheApi(string method, string path)
    {
        using var application = Application(new FakeAudit());
        using var client = Client(application);
        var request = Get(application, "pm", path);
        request.Method = new HttpMethod(method);
        request.Content = JsonContent.Create(new { action = "finding_created" });
        using var response = await client.SendAsync(request);

        Assert.True(response.StatusCode is HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotFound,
            $"{method} {path} returned {(int)response.StatusCode}");
    }

    [Fact]
    public async Task IntegrityReportsATamperedChain()
    {
        var audit = new FakeAudit { Tamper = true };
        using var application = Application(audit);
        using var client = Client(application);
        using var response = await client.SendAsync(Get(application, "auditor", "/audit-events/integrity"));

        var report = await response.Content.ReadFromJsonAsync<AuditIntegrityReport>(JsonSerializerOptions.Web);
        Assert.False(report!.Intact);
        Assert.Equal(2, report.FirstBrokenSeq);
    }

    [Fact]
    public void SensitiveDataLoggingIsNeverEnabled()
    {
        using var application = new AuthenticationApplication();
        using var scope = application.Services.CreateScope();
        var options = scope.ServiceProvider.GetRequiredService<DbContextOptions<AppDbContext>>();
        Assert.False(options.FindExtension<CoreOptionsExtension>()?.IsSensitiveDataLoggingEnabled ?? false);
    }

    private static WebApplicationFactory<Program> Application(
        FakeAudit audit, bool active = true, RecordingLoggerProvider? logs = null) =>
        new AuthenticationApplication().WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.Replace(ServiceDescriptor.Scoped<IAuditRepository>(_ => audit));
            services.Replace(ServiceDescriptor.Singleton<IUserRepository>(new TestUserRepository { Active = active }));
            if (logs is not null)
                services.AddSingleton<ILoggerProvider>(logs);
        }));

    private static HttpClient Client(WebApplicationFactory<Program> application) =>
        application.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://api.example.test"), AllowAutoRedirect = false, HandleCookies = false
        });

    private static HttpRequestMessage Get(WebApplicationFactory<Program> application, string? role, string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (role is null) return request;
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("iss", "https://identity.example.test"), new Claim("sub", "audit-test"), new Claim("role", role)
        ], "test", "sub", "role"));
        var options = application.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var ticket = new AuthenticationTicket(principal, CookieAuthenticationDefaults.AuthenticationScheme);
        request.Headers.Add("Cookie", $"{options.Cookie.Name}={options.TicketDataFormat.Protect(ticket)}");
        return request;
    }

    private sealed class FakeAudit : IAuditRepository
    {
        public AuditQuery? LastQuery { get; private set; }
        public int? LastPage { get; private set; }
        public bool Tamper { get; init; }

        public Task<IReadOnlyList<AuditEventView>> ListAsync(int page, AuditQuery query, CancellationToken cancellationToken)
        {
            LastPage = page;
            LastQuery = query;
            var details = JsonDocument.Parse("""{"changes":[{"field":"dueAt","to":"2027-02-01T10:00:00Z"}]}""").RootElement;
            return Task.FromResult<IReadOnlyList<AuditEventView>>(
            [
                new AuditEventView(11, 3, "SQL injection", AuditActorTypes.User, 9, "Pat Manager", "pm",
                    AuditActions.AssigneeChanged, details, new DateTime(2027, 1, 5, 9, 0, 0, DateTimeKind.Utc),
                    "4bf92f3577b34da6a3ce929d0e0e4736", 42)
            ]);
        }

        public async IAsyncEnumerable<AuditChainRow> ReadChainAsync(
            [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.Yield();
            foreach (var row in AuditChainTests.Chain(3, tamperSeq: Tamper ? 2 : null))
                yield return row;
        }
    }

    internal sealed class RecordingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<(EventId EventId, string Message)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new Logger(this);

        public void Dispose()
        {
        }

        private sealed class Logger(RecordingLoggerProvider provider) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter) =>
                provider.Entries.Enqueue((eventId, formatter(state, exception)));
        }
    }
}
