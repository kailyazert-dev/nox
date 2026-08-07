namespace Nox.Services;

/// <summary>Position de l'utilisateur. <c>City</c> et <c>Country</c> sont vides si le nom du lieu n'a pas pu être obtenu.</summary>
public record UserLocation(double Latitude, double Longitude, string City, string Country)
{
    /// <summary>Description lisible : le nom du lieu s'il est connu, les coordonnées sinon.</summary>
    public string Describe()
    {
        var place = string.Join(", ", new[] { City, Country }.Where(part => !string.IsNullOrWhiteSpace(part)));

        return string.IsNullOrWhiteSpace(place)
            ? $"latitude {Latitude:0.####}, longitude {Longitude:0.####}"
            : $"{place} (latitude {Latitude:0.####}, longitude {Longitude:0.####})";
    }
}

/// <summary>
/// Accès à la position de l'appareil, en un seul endroit : permission, lecture, et conversion des
/// coordonnées en nom de ville.
/// </summary>
public static class LocationService
{
    // Sans délai maximum, un appareil qui ne capte pas laisserait la conversation figée.
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Renvoie la position, ou un message d'erreur en français prêt à être transmis au modèle.
    /// Ne lève jamais d'exception : une position indisponible est un cas NORMAL (permission
    /// refusée, GPS coupé, intérieur d'un bâtiment) et ne doit pas interrompre la conversation.
    /// </summary>
    public static async Task<(UserLocation? Location, string? Error)> TryGetCurrentAsync()
    {
        try
        {
            // Sur le thread UI : la demande de permission affiche une boîte de dialogue système
            // et a besoin de l'activité courante, or un outil s'exécute sur un thread de fond.
            var status = await MainThread.InvokeOnMainThreadAsync(
                () => Permissions.RequestAsync<Permissions.LocationWhenInUse>());

            if (status != PermissionStatus.Granted)
                return (null, "L'accès à la position a été refusé. L'utilisateur peut l'autoriser dans les réglages de son appareil.");

            var request = new GeolocationRequest(GeolocationAccuracy.Medium, RequestTimeout);

            // Repli sur la dernière position connue : un GPS démarré à froid, ou un appareil à
            // l'intérieur d'un bâtiment, ne renvoie rien avant plusieurs dizaines de secondes.
            // Une position un peu ancienne vaut mieux qu'un échec pour un usage comme la météo.
            var position = await MainThread.InvokeOnMainThreadAsync(() => Geolocation.Default.GetLocationAsync(request))
                           ?? await Geolocation.Default.GetLastKnownLocationAsync();

            if (position is null)
                return (null, "Position indisponible pour le moment. Vérifie que la localisation est activée sur l'appareil.");

            var (city, country) = await DescribePlaceAsync(position.Latitude, position.Longitude);

            return (new UserLocation(position.Latitude, position.Longitude, city, country), null);
        }
        catch (FeatureNotSupportedException)
        {
            return (null, "Cet appareil ne gère pas la géolocalisation.");
        }
        catch (FeatureNotEnabledException)
        {
            return (null, "La localisation est désactivée sur l'appareil. L'utilisateur doit l'activer dans ses réglages.");
        }
        catch (PermissionException)
        {
            return (null, "L'application n'a pas la permission d'accéder à la position.");
        }
        catch (Exception ex)
        {
            return (null, $"Impossible d'obtenir la position : {ex.Message}");
        }
    }

    /// <summary>
    /// Nom de la ville et du pays pour des coordonnées, ou des chaînes vides en cas d'échec.
    /// </summary>
    /// <remarks>
    /// Le géocodage inverse est un service à part, absent de certaines plateformes (il lève alors
    /// <see cref="FeatureNotSupportedException"/>). Son échec est donc rattrapé séparément : ne
    /// pas connaître le nom de la ville n'empêche pas d'utiliser les coordonnées, qui sont ce
    /// dont la météo a réellement besoin.
    /// </remarks>
    private static async Task<(string City, string Country)> DescribePlaceAsync(double latitude, double longitude)
    {
        try
        {
            var placemarks = await Geocoding.Default.GetPlacemarksAsync(latitude, longitude);
            var placemark = placemarks?.FirstOrDefault();

            if (placemark is null)
                return (string.Empty, string.Empty);

            // Locality est la ville ; SubAdminArea (le département/comté) sert de repli pour les
            // lieux isolés, qui n'appartiennent à aucune commune reconnue par le service.
            var city = placemark.Locality ?? placemark.SubAdminArea ?? string.Empty;

            return (city, placemark.CountryName ?? string.Empty);
        }
        catch
        {
            return (string.Empty, string.Empty);
        }
    }
}
