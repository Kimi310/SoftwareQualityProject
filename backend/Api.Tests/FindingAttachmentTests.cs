using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using Api.Dto;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Service.Attachments;
using Service.Audit;
using Service.Dto;
using Service.Interfaces;

namespace Api.Tests;

/// <summary>Attachment endpoints over HTTP, with a fake repository: who may do what, and what reaches storage.</summary>
public sealed class FindingAttachmentTests
{
    private const int FindingId = 7;

    [Theory]
    [InlineData("analyst", 201)]
    [InlineData("developer", 201)]
    [InlineData("pm", 201)]
    [InlineData("auditor", 403)]
    [InlineData("pending", 403)]
    [InlineData(null, 401)]
    public async Task OnlyAnalystsDevelopersAndPmsCanUpload(string? role, int expectedStatus)
    {
        var repository = new RecordingAttachments();
        using var application = Application(repository);
        using var client = Client(application);
        using var response = await client.SendAsync(
            await Upload(application, client, role, "scan.txt", AttachmentValidatorTests.Text));

        Assert.Equal(expectedStatus, (int)response.StatusCode);
        Assert.Equal(expectedStatus == 201 ? 1 : 0, repository.Added.Count);
    }

    [Fact]
    public async Task StoredUploadsUseTheServersTypeNameAndHash()
    {
        var repository = new RecordingAttachments();
        using var application = Application(repository);
        using var client = Client(application);
        using var request = await Upload(application, client, "analyst", "../../evidence.png",
            AttachmentValidatorTests.Png, claimedType: "text/html");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var (findingId, stored, _) = Assert.Single(repository.Added);
        Assert.Equal(FindingId, findingId);
        Assert.Equal("evidence.png", stored.FileName);
        Assert.Equal("image/png", stored.ContentType);
        Assert.Equal(AttachmentValidatorTests.Png, stored.Content);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(AttachmentValidatorTests.Png)),
            stored.Sha256);
    }

    [Fact]
    public async Task UploadsRequireCsrfProtection()
    {
        var repository = new RecordingAttachments();
        using var application = Application(repository);
        using var client = Client(application);
        using var request = await Upload(application, client, "analyst", "scan.txt", AttachmentValidatorTests.Text);
        request.Headers.Remove("X-CSRF-TOKEN");
        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(repository.Added);
    }

    [Theory]
    [InlineData("page.html", 415)]
    [InlineData("image.svg", 415)]
    [InlineData("disguised.png", 415)]
    [InlineData("empty.txt", 400)]
    [InlineData("big.txt", 413)]
    public async Task InvalidFilesAreRejected(string name, int expectedStatus)
    {
        var content = name switch
        {
            "empty.txt" => [],
            "big.txt" => Enumerable.Repeat((byte)'a', 2049).ToArray(),
            _ => "<html><script>alert(1)</script></html>"u8.ToArray()
        };
        var repository = new RecordingAttachments();
        using var application = Application(repository, maxBytes: 2048);
        using var client = Client(application);
        using var response = await client.SendAsync(await Upload(application, client, "analyst", name, content));

        Assert.Equal(expectedStatus, (int)response.StatusCode);
        Assert.Empty(repository.Added);
    }

    [Fact]
    public async Task OversizeRequestsAreRefusedBeforeTheBodyIsRead()
    {
        var repository = new RecordingAttachments();
        using var application = Application(repository, maxBytes: 2048);
        using var client = Client(application);
        var content = Enumerable.Repeat((byte)'a', 2048 + (int)AttachmentUploadLimits + 1).ToArray();
        using var response = await client.SendAsync(await Upload(application, client, "analyst", "big.txt", content));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Empty(repository.Added);
    }

    [Theory]
    [InlineData(AttachmentAddOutcome.NotFound, 404)]
    [InlineData(AttachmentAddOutcome.LimitReached, 400)]
    public async Task RepositoryOutcomesMapToStatusCodes(AttachmentAddOutcome outcome, int expectedStatus)
    {
        var repository = new RecordingAttachments { Outcome = outcome };
        using var application = Application(repository);
        using var client = Client(application);
        using var response = await client.SendAsync(
            await Upload(application, client, "pm", "scan.txt", AttachmentValidatorTests.Text));
        Assert.Equal(expectedStatus, (int)response.StatusCode);
    }

    [Theory]
    [InlineData("analyst", 200)]
    [InlineData("developer", 200)]
    [InlineData("pm", 200)]
    [InlineData("auditor", 200)]
    [InlineData("pending", 403)]
    [InlineData(null, 401)]
    public async Task ViewersCanListAndDownload(string? role, int expectedStatus)
    {
        var repository = new RecordingAttachments();
        using var application = Application(repository);
        using var client = Client(application);

        using var list = await client.SendAsync(Get(application, role, $"/findings/{FindingId}/attachments"));
        Assert.Equal(expectedStatus, (int)list.StatusCode);
        using var download = await client.SendAsync(Get(application, role, $"/findings/{FindingId}/attachments/3"));
        Assert.Equal(expectedStatus, (int)download.StatusCode);
    }

    [Fact]
    public async Task InactiveAccountsCannotListDownloadOrUpload()
    {
        var repository = new RecordingAttachments();
        using var application = Application(repository, active: false);
        using var client = Client(application);

        using var list = await client.SendAsync(Get(application, "analyst", $"/findings/{FindingId}/attachments"));
        using var download = await client.SendAsync(Get(application, "analyst", $"/findings/{FindingId}/attachments/3"));
        using var upload = await client.SendAsync(
            await Upload(application, client, "analyst", "scan.txt", AttachmentValidatorTests.Text));

        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, download.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, upload.StatusCode);
        Assert.Empty(repository.Added);
    }

    [Fact]
    public async Task DownloadsAreNeverRenderedOrCached()
    {
        var repository = new RecordingAttachments();
        using var application = Application(repository);
        using var client = Client(application);
        using var response = await client.SendAsync(
            Get(application, "auditor", $"/findings/{FindingId}/attachments/3"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal((FindingId, 3), repository.LastDownload);
        Assert.Equal(AttachmentValidatorTests.Pdf, await response.Content.ReadAsByteArrayAsync());
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);

        var disposition = response.Content.Headers.ContentDisposition;
        Assert.Equal("attachment", disposition?.DispositionType);
        Assert.Equal("report \"final\".pdf", disposition?.FileNameStar);

        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("default-src 'none'; sandbox", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task MissingFindingsAndAttachmentsAreNotFound()
    {
        var repository = new RecordingAttachments { Exists = false };
        using var application = Application(repository);
        using var client = Client(application);

        using var list = await client.SendAsync(Get(application, "analyst", "/findings/99/attachments"));
        using var download = await client.SendAsync(Get(application, "analyst", "/findings/99/attachments/3"));
        Assert.Equal(HttpStatusCode.NotFound, list.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, download.StatusCode);
    }

    private const long AttachmentUploadLimits = Api.Controllers.AttachmentUploadLimitsAttribute.MultipartOverheadBytes;

    private static WebApplicationFactory<Program> Application(
        RecordingAttachments repository, bool active = true, long? maxBytes = null) =>
        new AuthenticationApplication().WithWebHostBuilder(builder =>
        {
            if (maxBytes is { } max)
                builder.UseSetting("Attachments:MaxFileSizeBytes", max.ToString());
            builder.ConfigureServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IFindingAttachmentRepository>(repository));
                services.Replace(ServiceDescriptor.Singleton<IUserRepository>(new TestUserRepository { Active = active }));
            });
        });

    private static HttpClient Client(WebApplicationFactory<Program> application) =>
        application.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://api.example.test"), AllowAutoRedirect = false, HandleCookies = false
        });

    private static string SessionCookie(WebApplicationFactory<Program> application, string role)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("iss", "https://identity.example.test"), new Claim("sub", "attachment-test"),
            new Claim("role", role)
        ], "test", "sub", "role"));
        var options = application.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
            .Get(CookieAuthenticationDefaults.AuthenticationScheme);
        var ticket = new AuthenticationTicket(principal, CookieAuthenticationDefaults.AuthenticationScheme);
        return $"{options.Cookie.Name}={options.TicketDataFormat.Protect(ticket)}";
    }

    private static HttpRequestMessage Get(WebApplicationFactory<Program> application, string? role, string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (role is not null)
            request.Headers.Add("Cookie", SessionCookie(application, role));
        return request;
    }

    private static async Task<HttpRequestMessage> Upload(WebApplicationFactory<Program> application, HttpClient client,
        string? role, string fileName, byte[] content, string claimedType = "application/octet-stream")
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse(claimedType);
        var form = new MultipartFormDataContent { { file, "file", fileName } };
        var request = new HttpRequestMessage(HttpMethod.Post, $"/findings/{FindingId}/attachments") { Content = form };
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

    private sealed class RecordingAttachments : IFindingAttachmentRepository
    {
        public List<(int FindingId, NewFindingAttachment Attachment, int UserId)> Added { get; } = [];
        public AttachmentAddOutcome Outcome { get; init; } = AttachmentAddOutcome.Added;
        public bool Exists { get; init; } = true;
        public (int FindingId, int AttachmentId)? LastDownload { get; private set; }

        public Task<IReadOnlyList<FindingAttachmentSummary>?> ListAsync(int findingId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FindingAttachmentSummary>?>(Exists ? [Summary()] : null);

        public Task<AttachmentAddResult> AddAsync(int findingId, NewFindingAttachment attachment, AuditActor uploader,
            int maxAttachmentsPerFinding, CancellationToken cancellationToken)
        {
            if (Outcome != AttachmentAddOutcome.Added)
                return Task.FromResult(Outcome == AttachmentAddOutcome.NotFound
                    ? AttachmentAddResult.NotFound
                    : AttachmentAddResult.LimitReached);
            Added.Add((findingId, attachment, uploader.UserId!.Value));
            return Task.FromResult(AttachmentAddResult.Added(Summary()));
        }

        public Task<AttachmentFile?> GetFileAsync(int findingId, int attachmentId, CancellationToken cancellationToken)
        {
            LastDownload = (findingId, attachmentId);
            return Task.FromResult(Exists
                ? new AttachmentFile("report \"final\".pdf", "application/pdf", AttachmentValidatorTests.Pdf)
                : null);
        }

        private static FindingAttachmentSummary Summary() =>
            new(3, "scan.txt", "text/plain; charset=utf-8", 10, new string('a', 64), "Ada Analyst",
                new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc));
    }
}
