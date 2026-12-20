using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Service.Dto;
using Service.Interfaces;

namespace Api.Tests;

public sealed class PublicReportingTests
{
    [Fact]
    public async Task AnonymousSubmissionIsSavedWithoutReturningFindingDetails()
    {
        var repository = new RecordingRepository();
        using var application = CreateApplication(repository);
        using var client = CreateClient(application);
        using var response = await client.PostAsJsonAsync("/public/reports", new
        {
            title = "  Example vulnerability  ",
            description = "  Steps to reproduce  ",
            affectedAsset = "  Public website / login  ",
            severity = "high",
            reporterEmail = "reporter@example.invalid",
            status = "remediated",
            source = "internal",
            reportedByUserId = 123,
            assignedToUserId = 123
        });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("", await response.Content.ReadAsStringAsync());
        Assert.Null(response.Headers.Location);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal(new PublicVulnerabilityReport("Example vulnerability", "Steps to reproduce",
            "Public website / login", "high", "reporter@example.invalid"), Assert.Single(repository.Reports));
    }

    [Theory]
    [InlineData("analyst")]
    [InlineData("developer")]
    [InlineData("pm")]
    [InlineData("auditor")]
    [InlineData("pending")]
    public async Task AuthenticatedSessionsCannotSubmitExternalReports(string role)
    {
        var repository = new RecordingRepository();
        using var application = CreateApplication(repository);
        using var client = CreateClient(application);
        client.DefaultRequestHeaders.Add("Cookie", AuthenticationApplication.SessionCookie(application, role));

        using var response = await client.PostAsJsonAsync("/public/reports", ValidReport());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(repository.Reports);
    }

    [Theory]
    [InlineData("title", "")]
    [InlineData("title", "   ")]
    [InlineData("description", "")]
    [InlineData("affectedAsset", "")]
    [InlineData("severity", "urgent")]
    [InlineData("severity", "HIGH")]
    [InlineData("reporterEmail", "not-an-email")]
    public async Task InvalidFieldsReturnUsefulErrorsWithoutSaving(string field, string value)
    {
        var repository = new RecordingRepository();
        using var application = CreateApplication(repository);
        using var client = CreateClient(application);
        var request = ValidReport();
        request[field] = value;

        using var response = await client.PostAsJsonAsync("/public/reports", request);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.NotNull(problem);
        Assert.Contains(problem.Errors, error =>
            error.Key.Equals(field, StringComparison.OrdinalIgnoreCase) && error.Value.Length > 0);
        Assert.Empty(repository.Reports);
    }

    [Theory]
    [InlineData("title", 200)]
    [InlineData("description", 10000)]
    [InlineData("affectedAsset", 200)]
    [InlineData("reporterEmail", 254)]
    public async Task InputLengthLimitsAreEnforced(string field, int limit)
    {
        var repository = new RecordingRepository();
        using var application = CreateApplication(repository);
        using var client = CreateClient(application);
        var request = ValidReport();
        request[field] = field == "reporterEmail"
            ? new string('a', limit - 13) + "@example.test"
            : new string('a', limit);
        using var accepted = await client.PostAsJsonAsync("/public/reports", request);
        Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);

        request[field] = field == "reporterEmail"
            ? new string('a', limit) + "@example.test"
            : new string('a', limit + 1);
        using var rejected = await client.PostAsJsonAsync("/public/reports", request);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Single(repository.Reports);
    }

    [Fact]
    public async Task MissingFieldsAndMalformedJsonAreRejected()
    {
        var repository = new RecordingRepository();
        using var application = CreateApplication(repository);
        using var client = CreateClient(application);
        using var missing = await client.PostAsJsonAsync("/public/reports", new { });
        using var malformed = await client.PostAsync("/public/reports",
            new StringContent("{", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.Empty(repository.Reports);
    }

    [Fact]
    public async Task CrossSiteFormPostsAreNotAccepted()
    {
        var repository = new RecordingRepository();
        using var application = CreateApplication(repository);
        using var client = CreateClient(application);
        using var response = await client.PostAsync("/public/reports",
            new FormUrlEncodedContent(ValidReport()));

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Empty(repository.Reports);
    }

    [Fact]
    public async Task AnonymousReportersCannotRetrieveFindings()
    {
        using var application = CreateApplication(new RecordingRepository());
        using var client = CreateClient(application);
        foreach (var path in new[] { "/public/reports", "/public/reports/1", "/findings", "/findings/1", "/auth/me" })
        {
            using var response = await client.GetAsync(path);
            Assert.False(response.IsSuccessStatusCode);
            Assert.Null(response.Headers.Location);
        }
    }

    [Fact]
    public async Task SubmissionsAreRateLimitedWithoutQueueingOrSavingRejectedRequests()
    {
        var repository = new RecordingRepository();
        using var application = CreateApplication(repository);
        using var client = CreateClient(application);
        for (var i = 0; i < 5; i++)
        {
            using var accepted = await client.PostAsJsonAsync("/public/reports", ValidReport());
            Assert.Equal(HttpStatusCode.NoContent, accepted.StatusCode);
        }

        using var rejected = await client.PostAsJsonAsync("/public/reports", ValidReport());
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.NotNull(rejected.Headers.RetryAfter);
        Assert.Equal(5, repository.Reports.Count);
    }

    [Fact]
    public async Task PersistenceFailureDoesNotAcknowledgeSuccessOrExposeDetails()
    {
        using var application = CreateApplication(new RecordingRepository
        {
            Failure = new InvalidOperationException("private database error")
        });
        using var client = CreateClient(application);
        using var response = await client.PostAsJsonAsync("/public/reports", ValidReport());

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("private database error", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task RequestSizeExceptionsRemain413InsteadOfBecoming500()
    {
        using var application = CreateApplication(new RecordingRepository
        {
            Failure = new BadHttpRequestException("private transport details", StatusCodes.Status413PayloadTooLarge)
        });
        using var client = CreateClient(application);
        using var response = await client.PostAsJsonAsync("/public/reports", ValidReport());

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.DoesNotContain("private transport details", await response.Content.ReadAsStringAsync());
    }

    private static Dictionary<string, string> ValidReport() => new()
    {
        ["title"] = "Example vulnerability",
        ["description"] = "Steps to reproduce",
        ["affectedAsset"] = "Public website / login",
        ["severity"] = "high",
        ["reporterEmail"] = "reporter@example.invalid"
    };

    private static WebApplicationFactory<Program> CreateApplication(RecordingRepository repository) =>
        new AuthenticationApplication().WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IPublicReportRepository>(repository))));

    private static HttpClient CreateClient(WebApplicationFactory<Program> application) =>
        application.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://api.example.test"),
            AllowAutoRedirect = false,
            HandleCookies = false
        });

    private sealed class RecordingRepository : IPublicReportRepository
    {
        public List<PublicVulnerabilityReport> Reports { get; } = [];
        public Exception? Failure { get; init; }

        public Task SubmitAsync(PublicVulnerabilityReport report, CancellationToken cancellationToken)
        {
            if (Failure is not null) throw Failure;
            Reports.Add(report);
            return Task.CompletedTask;
        }
    }
}
