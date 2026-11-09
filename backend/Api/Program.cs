using Api.Services;
using Database;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// Logging (structured JSON, readable with `docker compose logs api`)
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();

// Database
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Set ConnectionStrings__DefaultConnection to your PostgreSQL connection string.");
}

builder.Services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));

// Application services
builder.Services.AddScoped<IWeatherForecastService, WeatherForecastService>();

// Swagger / OpenAPI (Swashbuckle only; the built-in AddOpenApi was a duplicate)
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

// Health checks
builder.Services.AddHealthChecks()
    .AddDbContextCheck<AppDbContext>("database");

// CORS for the local React dev server
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
                     ?? ["http://localhost:5173", "http://localhost:3000"];

builder.Services.AddCors(options =>
{
    options.AddPolicy("ReactDev", policy => policy
        .WithOrigins(allowedOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod());
});

// Consistent error responses (RFC 7807 ProblemDetails)
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

var app = builder.Build();

// Development only: apply pending EF migrations on startup.
// For anything beyond a single instance, run migrations as a separate step instead.
if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.Migrate();
}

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

app.UseCors("ReactDev");

app.MapHealthChecks("/health");

app.MapGet("/weatherforecast", (IWeatherForecastService service) => service.GetForecast())
    .WithName("GetWeatherForecast")
    .Produces<WeatherForecast[]>()
    .ProducesProblem(StatusCodes.Status500InternalServerError);

app.Run();
