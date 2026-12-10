using System.Collections.Generic;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Api.Dto;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Database.Repositories;
using Moq;
using Service.Audit;
using Service.Dto;
using Service.Interfaces;
using Xunit;

namespace Api.Tests;

public sealed class DashboardTests
{
    [Fact]
    public void FindingSummaryStats_Record_InitializesCorrectly()
    {
        var stats = new FindingSummaryStats(
            new Dictionary<string, int> { { "critical", 5 }, { "high", 10 } },
            new Dictionary<string, int> { { "new", 3 }, { "triaged", 12 } },
            7, 48);

        Assert.Equal(2, stats.BySeverity.Count);
        Assert.Equal(5, stats.BySeverity["critical"]);
        Assert.Equal(2, stats.ByStatus.Count);
        Assert.Equal(3, stats.ByStatus["new"]);
        Assert.Equal(7, stats.OverdueCount);
        Assert.Equal(48, stats.TotalOpen);
    }

    [Fact]
    public async Task IFindingRepository_GetSummaryStatsAsync_ReturnsStats()
    {
        var mockRepo = new Mock<IFindingRepository>();
        mockRepo.Setup(r => r.GetSummaryStatsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FindingSummaryStats(
                new Dictionary<string, int> { { "critical", 1 } },
                new Dictionary<string, int> { { "new", 1 } },
                0, 1));

        var result = await mockRepo.Object.GetSummaryStatsAsync(CancellationToken.None);

        Assert.Equal(1, result.BySeverity["critical"]);
        Assert.Equal(1, result.ByStatus["new"]);
        Assert.Equal(0, result.OverdueCount);
        Assert.Equal(1, result.TotalOpen);
    }

    private static WebApplicationFactory<Program> Application(Mock<IFindingRepository> mockRepo, string? role, bool active = true)
    {
        var recordingRepo = new RecordingRepository();
        if (mockRepo != null)
        {
            mockRepo.Setup(r => r.GetSummaryStatsAsync(It.IsAny<CancellationToken>()))
                .ReturnsAsync(new FindingSummaryStats(
                    new Dictionary<string, int> { { "critical", 2 }, { "high", 5 } },
                    new Dictionary<string, int> { { "new", 3 }, { "triaged", 2 } },
                    1, 7));
        }

        return new AuthenticationApplication().WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IFindingRepository>(mockRepo?.Object ?? recordingRepo));
            services.Replace(ServiceDescriptor.Singleton<IUserRepository>(new TestUserRepository { Active = active }));
        }));
    }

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

    [Fact]
    public async Task GetSummary_ReturnsStats_ForAuthorizedRole()
    {
        var mockRepo = new Mock<IFindingRepository>();
        using var application = Application(mockRepo, "analyst");
        using var client = Client(application);
        
        var request = new HttpRequestMessage(HttpMethod.Get, "/findings/summary");
        request.Headers.Add("Cookie", SessionCookie(application, "analyst"));
        
        using var response = await client.SendAsync(request);
        
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var stats = await response.Content.ReadFromJsonAsync<FindingSummaryStats>();
        Assert.NotNull(stats);
        Assert.Equal(7, stats.TotalOpen);
        Assert.Equal(1, stats.OverdueCount);
    }

    [Theory]
    [InlineData("analyst")]
    [InlineData("pm")]
    [InlineData("developer")]
    [InlineData("auditor")]
    public async Task GetSummary_AllowsAuthorizedRoles(string role)
    {
        var mockRepo = new Mock<IFindingRepository>();
        using var application = Application(mockRepo, role);
        using var client = Client(application);
        
        var request = new HttpRequestMessage(HttpMethod.Get, "/findings/summary");
        request.Headers.Add("Cookie", SessionCookie(application, role));
        
        using var response = await client.SendAsync(request);
        
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("pending")]
    public async Task GetSummary_Returns403_ForUnauthorizedRole(string role)
    {
        var mockRepo = new Mock<IFindingRepository>();
        using var application = Application(mockRepo, role);
        using var client = Client(application);
        
        var request = new HttpRequestMessage(HttpMethod.Get, "/findings/summary");
        request.Headers.Add("Cookie", SessionCookie(application, role));
        
        using var response = await client.SendAsync(request);
        
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task GetSummary_Returns401_ForUnauthenticated()
    {
        var mockRepo = new Mock<IFindingRepository>();
        using var application = Application(mockRepo, null);
        using var client = Client(application);
        
        var request = new HttpRequestMessage(HttpMethod.Get, "/findings/summary");
        
        using var response = await client.SendAsync(request);
        
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private sealed class RecordingRepository : IFindingRepository
    {
        public Task<FindingChangeResult> UpdateStatusAsync(
            int id, FindingStatusUpdate update, AuditActor actor, CancellationToken cancellationToken) =>
            Task.FromResult(FindingChangeResult.NotFound);

        public Task<FindingChangeResult> UpdateDetailsAsync(
            int id, FindingDetailsUpdate update, AuditActor actor, CancellationToken cancellationToken) =>
            Task.FromResult(FindingChangeResult.NotFound);

        public List<(NewFinding Details, int? UserId, string? Email)> Created { get; } = [];
        private readonly List<FindingSummary> _summaries = [];
        public int? LastPage { get; private set; }

        public Task<FindingSummary> CreateAsync(
            NewFinding finding, AuditActor actor, string? reporterEmail, CancellationToken cancellationToken)
        {
            Created.Add((finding, actor.UserId, reporterEmail));
            var summary = new FindingSummary(Created.Count, finding.Title, finding.AffectedAsset,
                finding.Severity, DateOnly.FromDateTime(DateTime.UtcNow), "new",
                actor.UserId.HasValue ? "internal" : "external",
                AssignedToUserId: null, AssignedToName: null, DueAt: null, IsOverdue: false);
            _summaries.Add(summary);
            return Task.FromResult(summary);
        }

        public Task<IReadOnlyList<FindingSummary>> ListAsync(
            int page, FindingFilter filter, CancellationToken cancellationToken)
        {
            LastPage = page;
            return Task.FromResult<IReadOnlyList<FindingSummary>>(_summaries);
        }

        public Task<IReadOnlyList<FindingAssignee>> ListAssigneesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FindingAssignee>>([]);

        public Task<FindingSummaryStats> GetSummaryStatsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new FindingSummaryStats(
                new Dictionary<string, int>(), new Dictionary<string, int>(), 0, 0));

        public Task<FindingDetail?> GetAsync(int id, CancellationToken cancellationToken) =>
            Task.FromResult<FindingDetail?>(null);

        public Task<FindingAssignmentResult> UpdateAssignmentAsync(
            int id, FindingAssignmentUpdate update, AuditActor actor, CancellationToken cancellationToken) =>
            Task.FromResult(FindingAssignmentResult.NotFound);
    }
}