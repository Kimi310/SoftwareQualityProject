using Api;
using Api.Services;
using Database;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// 1. Dependency injection + structured logging
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();

builder.Services.AddScoped<IWeatherForecastService, WeatherForecastService>();

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Default") ??
                      "Data Source=/app/data/app.db"));

// 2. Health checks
builder.Services.AddHealthChecks()
    .AddDbContextCheck<AppDbContext>("database");

// 3. CORS for the local React dev server
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
                     ?? ["http://localhost:5173", "http://localhost:3000"];

builder.Services.AddCors(options =>
{
    options.AddPolicy("ReactDev", policy => policy
        .WithOrigins(allowedOrigins)
        .AllowAnyHeader()
        .AllowAnyMethod());
});

// 4. Consistent error responses (RFC 7807 ProblemDetails)
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

var app = builder.Build();

// Temporary: create the SQLite schema from the model. Replace with EF migrations later.
using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
}

// Order matters: error handling first, then CORS, then endpoints
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseCors("ReactDev");

app.MapHealthChecks("/health");

app.MapGet("/weatherforecast", (IWeatherForecastService s) => s.GetForecast())
   .WithName("GetWeatherForecast")
   .Produces<WeatherForecast[]>()
   .ProducesProblem(StatusCodes.Status500InternalServerError);

app.Run();
