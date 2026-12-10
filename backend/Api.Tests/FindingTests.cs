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
using Service.Audit;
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
        Assert.Equal(new NewFinding("Example", "Description", "Website", "high"), created.Details);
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

    [Theory]
    [InlineData("analyst", 200)]
    [InlineData("pm", 200)]
    [InlineData("developer", 403)]
    [InlineData("auditor", 403)]
    [InlineData("pending", 403)]
    [InlineData(null, 401)]
    public async Task OnlyAnalystsAndPmsCanAssign(string? role, int expectedStatus)
    {
        var repository = new RecordingRepository { Detail = Detail() };
        using var application = Application(repository);
        using var client = Client(application);
        using var request = await Assignment(application, client, role,
            new { assignedToUserId = 7, dueAt = "2027-01-15T12:00:00+02:00", version = 41 });
        using var response = await client.SendAsync(request);
        Assert.Equal(expectedStatus, (int)response.StatusCode);

        if (expectedStatus != 200)
        {
            Assert.Empty(repository.AssignmentUpdates);
            return;
        }

        var (id, update, actor) = Assert.Single(repository.AssignmentUpdates);
        Assert.Equal(5, id);
        Assert.Equal(1, actor);
        Assert.Equal(7, update.AssignedToUserId);
        Assert.Equal(new DateTimeOffset(2027, 1, 15, 10, 0, 0, TimeSpan.Zero), update.DueAt);
        Assert.Equal(41u, update.ExpectedVersion);
        var detail = await response.Content.ReadFromJsonAsync<FindingDetail>();
        Assert.Equal(7, detail!.AssignedToUserId);
        Assert.Equal(42u, detail.Version);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.DoesNotContain("reporterEmail", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("""{"version":1}""", "AssignedToUserId")]
    [InlineData("""{"assignedToUserId":null,"dueAt":null,"version":1}""", "AssignedToUserId")]
    [InlineData("""{"assignedToUserId":3}""", "Version")]
    [InlineData("""{"assignedToUserId":0,"version":1}""", "AssignedToUserId")]
    [InlineData("""{"dueAt":"2027-01-15T12:00:00","version":1}""", "dueAt")]
    [InlineData("""{"dueAt":"2027-01-15","version":1}""", "dueAt")]
    public async Task InvalidAssignmentsAreRejected(string json, string field)
    {
        var repository = new RecordingRepository { Detail = Detail() };
        using var application = Application(repository);
        using var client = Client(application);
        using var request = await Assignment(application, client, "analyst", new { });
        request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Contains(problem!.Errors.Keys, key => key.Contains(field, StringComparison.OrdinalIgnoreCase));
        Assert.Empty(repository.AssignmentUpdates);
    }

    [Theory]
    [InlineData(FindingAssignmentOutcome.InvalidAssignee, 400)]
    [InlineData(FindingAssignmentOutcome.InvalidDueDate, 400)]
    [InlineData(FindingAssignmentOutcome.Conflict, 409)]
    [InlineData(FindingAssignmentOutcome.NotFound, 404)]
    public async Task RepositoryOutcomesMapToStatusCodes(FindingAssignmentOutcome outcome, int expectedStatus)
    {
        var repository = new RecordingRepository { Detail = Detail(), AssignmentOutcome = outcome };
        using var application = Application(repository);
        using var client = Client(application);
        using var request = await Assignment(application, client, "pm",
            new { assignedToUserId = 9, version = 41 });
        using var response = await client.SendAsync(request);
        Assert.Equal(expectedStatus, (int)response.StatusCode);
        Assert.Single(repository.AssignmentUpdates);
    }

    [Fact]
    public async Task AssignmentRequiresCsrfProtection()
    {
        var repository = new RecordingRepository { Detail = Detail() };
        using var application = Application(repository);
        using var client = Client(application);
        using var request = new HttpRequestMessage(HttpMethod.Patch, "/findings/5/assignment")
        {
            Content = JsonContent.Create(new { assignedToUserId = 7, version = 41 })
        };
        request.Headers.Add("Cookie", SessionCookie(application, "analyst"));
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(repository.AssignmentUpdates);
    }

    [Theory]
    [InlineData(5, 200)]
    [InlineData(6, 404)]
    public async Task DetailIsReturnedWithoutReporterEmail(int id, int expectedStatus)
    {
        var repository = new RecordingRepository { Detail = Detail() };
        using var application = Application(repository);
        using var client = Client(application);
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/findings/{id}");
        request.Headers.Add("Cookie", SessionCookie(application, "developer"));
        using var response = await client.SendAsync(request);
        Assert.Equal(expectedStatus, (int)response.StatusCode);
        Assert.DoesNotContain("reporterEmail", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("analyst", 200)]
    [InlineData("pm", 200)]
    [InlineData("developer", 403)]
    [InlineData("auditor", 403)]
    public async Task AssignableUsersAreListedForAssigners(string role, int expectedStatus)
    {
        var users = new TestUserRepository();
        users.Assignable.Add(new AssignableUser(3, "Dana Developer", "developer"));
        using var application = Application(new RecordingRepository(), users: users);
        using var client = Client(application);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/users/assignable");
        request.Headers.Add("Cookie", SessionCookie(application, role));
        using var response = await client.SendAsync(request);
        Assert.Equal(expectedStatus, (int)response.StatusCode);
        if (expectedStatus == 200)
            Assert.Equal(users.Assignable, await response.Content.ReadFromJsonAsync<AssignableUser[]>());
    }

    private static FindingDetail Detail() =>
        new(5, "Example", "Description", "Website", "high", new DateOnly(2026, 12, 1), "new", "internal",
            AssignedToUserId: null, AssignedToName: null, DueAt: null, IsOverdue: false,
            CreatedAt: new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
            UpdatedAt: new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), Version: 41);

    private static Task<HttpRequestMessage> Assignment(
        WebApplicationFactory<Program> application, HttpClient client, string? role, object body) =>
        Submission(application, client, role, body, HttpMethod.Patch, "/findings/5/assignment");

    [Fact]
    public async Task ListWithoutFiltersAsksForEverything()
    {
        var repository = new RecordingRepository();
        using var application = Application(repository);
        using var client = Client(application);
        using var response = await List(application, client, "auditor", "");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, repository.LastPage);
        Assert.Equal(FindingFilter.None, repository.LastFilter);
    }

    [Fact]
    public async Task AllFiltersAreCombined()
    {
        var repository = new RecordingRepository();
        using var application = Application(repository);
        using var client = Client(application);
        using var response = await List(application, client, "developer",
            "?page=3&status=in%20progress&severity=high&assignee=7&asset=%20Web%20&q=%20sql%20&open=true");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(3, repository.LastPage);
        Assert.Equal(new FindingFilter("in progress", "high", 7, false, "Web", "sql", true), repository.LastFilter);
    }

    [Theory]
    [InlineData("?assignee=unassigned")]
    [InlineData("?assignee=unassigned&asset=%20%20")]
    public async Task UnassignedAndBlankTextFiltersAreUnderstood(string query)
    {
        var repository = new RecordingRepository();
        using var application = Application(repository);
        using var client = Client(application);
        using var response = await List(application, client, "pm", query);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new FindingFilter(UnassignedOnly: true), repository.LastFilter);
    }

    [Theory]
    [InlineData("?status=accepted_risk", "status")]
    [InlineData("?status=Remediated", "status")]
    [InlineData("?severity=urgent", "severity")]
    [InlineData("?assignee=abc", "assignee")]
    [InlineData("?assignee=0", "assignee")]
    [InlineData("?assignee=-3", "assignee")]
    [InlineData("?open=maybe", "open")]
    public async Task InvalidFilterValuesAreRejected(string query, string field)
    {
        var repository = new RecordingRepository();
        using var application = Application(repository);
        using var client = Client(application);
        using var response = await List(application, client, "analyst", query);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        Assert.Contains(problem!.Errors.Keys, key => key.Equals(field, StringComparison.OrdinalIgnoreCase));
        Assert.Null(repository.LastPage);
    }

    [Theory]
    [InlineData("asset")]
    [InlineData("q")]
    public async Task OverlongTextFiltersAreRejected(string field)
    {
        var repository = new RecordingRepository();
        using var application = Application(repository);
        using var client = Client(application);
        using var response = await List(application, client, "analyst", $"?{field}={new string('a', 201)}");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Null(repository.LastPage);
    }

    [Theory]
    [InlineData("pending", true, 403)]
    [InlineData(null, true, 401)]
    [InlineData("analyst", false, 403)]
    public async Task FilteredListsNeedAnActiveViewer(string? role, bool active, int expectedStatus)
    {
        var repository = new RecordingRepository();
        using var application = Application(repository, active);
        using var client = Client(application);
        using var response = await List(application, client, role, "?severity=critical&q=sql");
        Assert.Equal(expectedStatus, (int)response.StatusCode);
        Assert.Null(repository.LastPage);
    }

    [Theory]
    [InlineData("analyst", 200)]
    [InlineData("pm", 200)]
    [InlineData("developer", 200)]
    [InlineData("auditor", 200)]
    [InlineData("pending", 403)]
    [InlineData(null, 401)]
    public async Task FindingOwnersAreListedForViewers(string? role, int expectedStatus)
    {
        var repository = new RecordingRepository();
        repository.Assignees.Add(new FindingAssignee(7, "Dana Developer"));
        using var application = Application(repository);
        using var client = Client(application);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/findings/assignees");
        if (role is not null) request.Headers.Add("Cookie", SessionCookie(application, role));
        using var response = await client.SendAsync(request);
        Assert.Equal(expectedStatus, (int)response.StatusCode);
        if (expectedStatus == 200)
            Assert.Equal(repository.Assignees, await response.Content.ReadFromJsonAsync<FindingAssignee[]>());
    }

    private static async Task<HttpResponseMessage> List(
        WebApplicationFactory<Program> application, HttpClient client, string? role, string query)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/findings{query}");
        if (role is not null) request.Headers.Add("Cookie", SessionCookie(application, role));
        return await client.SendAsync(request);
    }

    private static Dictionary<string, object> ValidFinding() => new()
    {
        ["title"] = "  Example  ", ["description"] = "  Description  ",
        ["affectedAsset"] = "  Website  ", ["severity"] = "high",
        ["status"] = "remediated", ["source"] = "external", ["reportedByUserId"] = 999,
        ["reporterEmail"] = "ignored@example.invalid", ["discoveryDate"] = "1900-01-01"
    };

    private static WebApplicationFactory<Program> Application(
        RecordingRepository repository, bool active = true, TestUserRepository? users = null) =>
        new AuthenticationApplication().WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IFindingRepository>(repository));
            services.Replace(ServiceDescriptor.Singleton<IUserRepository>(
                users ?? new TestUserRepository { Active = active }));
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
        WebApplicationFactory<Program> application, HttpClient client, string? role, object body,
        HttpMethod? method = null, string path = "/findings")
    {
        var request = new HttpRequestMessage(method ?? HttpMethod.Post, path) { Content = JsonContent.Create(body) };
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
        public List<(int Id, FindingStatusUpdate Update, AuditActor Actor)> StatusUpdates { get; } = [];
        public List<(int Id, FindingDetailsUpdate Update, AuditActor Actor)> DetailUpdates { get; } = [];

        public Task<FindingChangeResult> UpdateStatusAsync(
            int id, FindingStatusUpdate update, AuditActor actor, CancellationToken cancellationToken)
        {
            StatusUpdates.Add((id, update, actor));
            return Task.FromResult(FindingChangeResult.NotFound);
        }

        public Task<FindingChangeResult> UpdateDetailsAsync(
            int id, FindingDetailsUpdate update, AuditActor actor, CancellationToken cancellationToken)
        {
            DetailUpdates.Add((id, update, actor));
            return Task.FromResult(FindingChangeResult.NotFound);
        }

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

        public FindingFilter? LastFilter { get; private set; }
        public List<FindingAssignee> Assignees { get; } = [];

        public Task<IReadOnlyList<FindingSummary>> ListAsync(
            int page, FindingFilter filter, CancellationToken cancellationToken)
        {
            LastPage = page;
            LastFilter = filter;
            return Task.FromResult<IReadOnlyList<FindingSummary>>(_summaries);
        }

        public Task<IReadOnlyList<FindingAssignee>> ListAssigneesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FindingAssignee>>(Assignees);

        public Task<FindingSummaryStats> GetSummaryStatsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new FindingSummaryStats(
                new Dictionary<string, int>(), new Dictionary<string, int>(), 0, 0));

        public FindingDetail? Detail { get; set; }
        public FindingAssignmentOutcome AssignmentOutcome { get; set; } = FindingAssignmentOutcome.Updated;
        public List<(int Id, FindingAssignmentUpdate Update, int ActorUserId)> AssignmentUpdates { get; } = [];

        public Task<FindingDetail?> GetAsync(int id, CancellationToken cancellationToken) =>
            Task.FromResult(Detail?.Id == id ? Detail : null);

        public Task<FindingAssignmentResult> UpdateAssignmentAsync(
            int id, FindingAssignmentUpdate update, AuditActor actor, CancellationToken cancellationToken)
        {
            AssignmentUpdates.Add((id, update, actor.UserId!.Value));
            if (Detail is null || Detail.Id != id) return Task.FromResult(FindingAssignmentResult.NotFound);
            return Task.FromResult(AssignmentOutcome switch
            {
                FindingAssignmentOutcome.Updated => FindingAssignmentResult.Updated(Detail with
                {
                    AssignedToUserId = update.AssignedToUserId ?? Detail.AssignedToUserId,
                    DueAt = update.DueAt?.UtcDateTime ?? Detail.DueAt,
                    Version = Detail.Version + 1
                }),
                FindingAssignmentOutcome.InvalidAssignee => FindingAssignmentResult.InvalidAssignee,
                FindingAssignmentOutcome.InvalidDueDate => FindingAssignmentResult.InvalidDueDate,
                FindingAssignmentOutcome.Conflict => FindingAssignmentResult.Conflict,
                _ => FindingAssignmentResult.NotFound
            });
        }
    }
}