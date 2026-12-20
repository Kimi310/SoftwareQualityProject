using Api.Setup;

var builder = WebApplication.CreateBuilder(args);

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

// No response may be MIME-sniffed into something executable (OWASP A05, ASVS 14.4.4).
app.Use((context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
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
