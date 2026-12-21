using Api.Setup;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);
builder.Services.AddApplicationServices(builder.Configuration, builder.Environment);

var app = builder.Build();

// Migrations are applied by the separate migrator service (the database owner). The API connects with a
// least-privilege account that cannot change the schema or rewrite the audit trail.

// Order matters: error handling first, then CORS, then endpoints
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
else
{
    // The container only serves plain HTTP; in development this would just log warnings
    app.UseHttpsRedirection();
}

app.Use((context, next) =>
{
    context.Response.OnStarting(() =>
    {
        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "no-referrer";
        headers.TryAdd("Content-Security-Policy", "default-src 'none'; frame-ancestors 'none'");
        return Task.CompletedTask;
    });
    return next(context);
});

app.UseCors("ReactDev");
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();

app.MapHealthChecks("/health").AllowAnonymous();
app.MapControllers();

app.Run();

public partial class Program;
