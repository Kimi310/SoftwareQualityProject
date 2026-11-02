using System.ComponentModel.DataAnnotations;

namespace Api.Services;

public record WeatherForecast(
    [property: Required] DateOnly Date,
    [property: Required] int TemperatureC,
    string? Summary)
{
    [Required]
    public int TemperatureF => 32 + (int)(TemperatureC / 0.5556);
}

public interface IWeatherForecastService
{
    WeatherForecast[] GetForecast();
}

public sealed class WeatherForecastService(ILogger<WeatherForecastService> logger) : IWeatherForecastService
{
    private static readonly string[] Summaries =
        ["Freezing", "Bracing", "Chilly", "Cool", "Mild", "Warm", "Balmy", "Hot", "Sweltering", "Scorching"];

    public WeatherForecast[] GetForecast()
    {
        const int days = 5;
        logger.LogInformation(message: $"Generating {{Days}}-day forecast", days);

        return [.. Enumerable.Range(1, days).Select(index =>
            new WeatherForecast(
                DateOnly.FromDateTime(DateTime.Now.AddDays(index)),
                Random.Shared.Next(-20, 55),
                Summaries[Random.Shared.Next(Summaries.Length)]))];
    }
}
