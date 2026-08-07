using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nox.Services.Tools;

public class GetWeatherTool : ITool
{
    // Timeout court : sans ça, HttpClient attend jusqu'à 100 s par défaut si le
    // service météo ne répond pas, ce qui gèlerait la conversation.
    private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static readonly JsonSerializerOptions jsonOptions = new() { PropertyNameCaseInsensitive = true };

    public string Name => "get_weather";

    public string Description =>
        "Récupère la météo actuelle (température, vent, conditions). "
        + "Laisse « location » vide pour la météo là où se trouve l'utilisateur : l'outil utilise alors sa position. "
        + "Ne demande son adresse à l'utilisateur que si l'outil signale une position indisponible.";

    public string ParametersSchemaJson => """
        {
            "type": "object",
            "properties": {
                "location": { "type": "string", "description": "Nom de la ville (ex: Paris, Montreal). À omettre pour utiliser la position actuelle de l'utilisateur." }
            },
            "required": []
        }
        """;

    public async Task<string> ExecuteAsync(string argumentsJson)
    {
        var location = new ToolArguments(argumentsJson).GetString("location").Trim();

        // Deux façons d'obtenir un point sur la carte : le nom d'une ville, ou la position de
        // l'appareil. Elles se rejoignent ensuite sur le même appel de prévisions.
        var (place, error) = string.IsNullOrWhiteSpace(location)
            ? await FindCurrentPositionAsync()
            : await FindCityAsync(location);

        if (place is null)
            return error ?? "Lieu introuvable.";

        var latitude = place.Latitude.ToString(CultureInfo.InvariantCulture);
        var longitude = place.Longitude.ToString(CultureInfo.InvariantCulture);
        var forecastUrl = $"https://api.open-meteo.com/v1/forecast?latitude={latitude}&longitude={longitude}&current_weather=true";

        ForecastResponse? forecast;
        try
        {
            forecast = await http.GetFromJsonAsync<ForecastResponse>(forecastUrl, jsonOptions);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return $"Impossible de récupérer la météo pour {place.Name} pour le moment ({ex.Message}).";
        }

        var current = forecast?.CurrentWeather;

        if (current is null)
            return $"Impossible de récupérer la météo pour {place.Name}.";

        return $"Météo à {place.Name} : {current.Temperature}°C, vent {current.WindSpeed} km/h, {DescribeWeatherCode(current.WeatherCode)}.";
    }

    /// <summary>Coordonnées de l'appareil, avec le nom du lieu quand il est connu.</summary>
    private static async Task<(GeocodeResult? Place, string? Error)> FindCurrentPositionAsync()
    {
        var (position, error) = await LocationService.TryGetCurrentAsync();

        if (position is null)
            return (null, error);

        // Le géocodage inverse peut échouer sans empêcher la météo : les coordonnées suffisent,
        // seul le libellé affiché en pâtit. D'où ce repli sur « ta position » plutôt qu'un refus.
        var name = string.IsNullOrWhiteSpace(position.City) ? "ta position" : position.City;

        return (new GeocodeResult { Name = name, Latitude = position.Latitude, Longitude = position.Longitude }, null);
    }

    /// <summary>Coordonnées d'une ville, via le service de géocodage d'Open-Meteo.</summary>
    private static async Task<(GeocodeResult? Place, string? Error)> FindCityAsync(string location)
    {
        var geocodeUrl = $"https://geocoding-api.open-meteo.com/v1/search?name={Uri.EscapeDataString(location)}&count=1&language=fr";

        GeocodeResponse? geocode;
        try
        {
            geocode = await http.GetFromJsonAsync<GeocodeResponse>(geocodeUrl, jsonOptions);
        }
        // Couvre les erreurs réseau (HttpRequestException), les timeouts
        // (TaskCanceledException) et les réponses JSON invalides (JsonException).
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return (null, $"Impossible de localiser {location} pour le moment ({ex.Message}).");
        }

        var place = geocode?.Results?.FirstOrDefault();

        return place is null
            ? (null, $"Ville introuvable : {location}.")
            : (place, null);
    }

    private static string DescribeWeatherCode(int code) => code switch
    {
        0 => "ciel dégagé",
        1 or 2 or 3 => "partiellement nuageux",
        45 or 48 => "brouillard",
        51 or 53 or 55 => "bruine",
        61 or 63 or 65 => "pluie",
        71 or 73 or 75 => "neige",
        80 or 81 or 82 => "averses",
        95 or 96 or 99 => "orage",
        _ => "conditions inconnues",
    };

    private class GeocodeResponse
    {
        public List<GeocodeResult>? Results { get; set; }
    }

    private class GeocodeResult
    {
        public string Name { get; set; } = string.Empty;
        public double Latitude { get; set; }
        public double Longitude { get; set; }
    }

    private class ForecastResponse
    {
        [JsonPropertyName("current_weather")]
        public CurrentWeather? CurrentWeather { get; set; }
    }

    private class CurrentWeather
    {
        public double Temperature { get; set; }
        public double WindSpeed { get; set; }
        public int WeatherCode { get; set; }
    }
}
