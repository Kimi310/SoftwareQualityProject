using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using Service.Dto;
using Service.Interfaces;
using static Api.Tests.AuthenticationApplication;

namespace Api.Tests;

public sealed class DashboardTests
{
    private static WebApplicationFactory<Program> Application(Mock<IFindingRepository> repository) =>
        new AuthenticationApplication().WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton(repository.Object))));

    private static HttpClient Client(WebApplicationFactory<Program> application) =>
        application.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://api.example.test"), AllowAutoRedirect = false, HandleCookies = false
        });

    [Fact]
    public async Task GetSummary_ReturnsStats_ForAuthorizedRole()
    {
        var mockRepo = new Mock<IFindingRepository>();
        mockRepo.Setup(r => r.GetSummaryStatsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FindingSummaryStats(
                new Dictionary<string, int> { { "critical", 2 }, { "high", 5 } },
                new Dictionary<string, int> { { "new", 3 }, { "triaged", 2 }, { "in progress", 2 } },
                new Dictionary<string, int> { { "new", 3 }, { "triaged", 2 }, { "in progress", 2 }, { "remediated", 4 } },
                11, 7, new SlaSummary(3, 1, 3, 75), new Dictionary<string, int> { { "high", 1 } },
                [new OverdueFinding(9, "Old TLS", "high", new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc), null)]));
        using var application = Application(mockRepo);
        using var client = Client(application);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/findings/summary");
        request.Headers.Add("Cookie", SessionCookie(application, "analyst"));

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, json.GetProperty("overdueCount").GetInt32());
        var stats = json.Deserialize<FindingSummaryStats>(JsonSerializerOptions.Web);
        Assert.NotNull(stats);
        Assert.Equal(11, stats.Total);
        Assert.Equal(7, stats.TotalOpen);
        Assert.Equal(3, stats.ByStatus["new"]);
        Assert.DoesNotContain("remediated", stats.ByStatus.Keys);
        Assert.Equal(4, stats.AllByStatus["remediated"]);
        Assert.Equal(new SlaSummary(3, 1, 3, 75), stats.Sla);
        Assert.Equal(1, stats.OverdueBySeverity["high"]);
        var overdue = Assert.Single(stats.MostOverdue);
        Assert.Equal((9, "Old TLS"), (overdue.Id, overdue.Title));
    }

    [Theory]
    [InlineData("analyst", HttpStatusCode.OK)]
    [InlineData("pm", HttpStatusCode.OK)]
    [InlineData("developer", HttpStatusCode.OK)]
    [InlineData("auditor", HttpStatusCode.OK)]
    [InlineData("pending", HttpStatusCode.Forbidden)]
    [InlineData(null, HttpStatusCode.Unauthorized)]
    public async Task GetSummary_RequiresAuthorizedRole(string? role, HttpStatusCode expectedStatus)
    {
        var mockRepo = new Mock<IFindingRepository>();
        mockRepo.Setup(r => r.GetSummaryStatsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(FindingSummaryStats.Empty);
        using var application = Application(mockRepo);
        using var client = Client(application);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/findings/summary");
        if (role is not null)
            request.Headers.Add("Cookie", SessionCookie(application, role));

        using var response = await client.SendAsync(request);

        Assert.Equal(expectedStatus, response.StatusCode);
        mockRepo.Verify(r => r.GetSummaryStatsAsync(It.IsAny<CancellationToken>()),
            expectedStatus == HttpStatusCode.OK ? Times.Once() : Times.Never());
    }
}