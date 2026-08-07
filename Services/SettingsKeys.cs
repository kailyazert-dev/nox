namespace Nox.Services;

public static class SettingsKeys
{
    public const string SystemPrompt = "system_prompt";
    public const string DisplayName = "user_display_name";
    public const string NoxTone = "nox_tone";
    public const string AppThemeKey = "app_theme";
    public const string SelectedModel = "selected_model";

    public static readonly string[] ModelOptions = ["gpt-5.6-sol", "gpt-5.6-terra", "gpt-5.6-luna"];
    public const string DefaultModel = "gpt-5.6-sol";

    public const string DefaultSystemPrompt =
        "Tu es Nox, un assistant IA personnel. Tu discutes, aides au travail et accompagnes l'utilisateur dans ses reflexions. Reponds en francais, de maniere naturelle.";

    public const string DefaultDisplayName = "Kyle Perry";

    public static readonly string[] ToneOptions =
    [
        "Chaleureux (tutoiement)",
        "Formel (vouvoiement)",
        "Direct et concis",
    ];

    public const string DefaultTone = "Chaleureux (tutoiement)";

    public static readonly string[] ThemeOptions = ["Système", "Clair", "Sombre"];
    public const string DefaultThemeOption = "Système";

    public const string GmailAddress = "gmail_address";
    public const string GmailAppPasswordSecureKey = "gmail_app_password";

    public static string GetTonePhrase(string tone) => tone switch
    {
        "Formel (vouvoiement)" => "Vouvoie l'utilisateur et adopte un ton formel et professionnel.",
        "Direct et concis" => "Sois direct, concis, et va droit au but sans digression.",
        _ => "Tutoie l'utilisateur et adopte un ton chaleureux et amical.",
    };

    public static void ApplyTheme(string themeOption)
    {
        if (Application.Current is null)
            return;

        Application.Current.UserAppTheme = themeOption switch
        {
            "Clair" => AppTheme.Light,
            "Sombre" => AppTheme.Dark,
            _ => AppTheme.Unspecified,
        };

#if ANDROID
        // RequestedTheme et non le libellé : « Système » doit être résolu en clair ou sombre réel.
        ApplyAndroidSystemBars(Application.Current.RequestedTheme == AppTheme.Dark);
#endif
    }

#if ANDROID
    // Les barres système d'Android échappent totalement à MAUI : leur couleur vient du thème
    // Android, que l'on ne peut PAS piloter par un dossier de ressources values-night/. Android
    // choisit ces ressources d'après le thème du SYSTÈME, alors que Nox laisse choisir le sien
    // dans ses réglages — téléphone en clair + Nox en sombre donnait donc une barre claire.
    // D'où ce réglage à l'exécution, seul endroit qui connaît le thème réellement appliqué.
    private static void ApplyAndroidSystemBars(bool isDark)
    {
        var window = Platform.CurrentActivity?.Window;
        if (window is null)
            return;

        // Mêmes couleurs que le style Page de Styles.xaml : la zone derrière les barres doit
        // prolonger la page, sinon la jointure se voit.
        var background = isDark
            ? Android.Graphics.Color.ParseColor("#1f1f1f")   // OffBlack
            : Android.Graphics.Color.White;

        // C'est CETTE ligne qui corrige le liseré sur Android 15. En mode « bord à bord » (imposé
        // aux apps visant l'API 35+), la zone des barres système laisse voir le fond de la FENÊTRE
        // et non celui de la page MAUI : il restait donc clair pendant que la page était sombre.
        window.SetBackgroundDrawable(new Android.Graphics.Drawables.ColorDrawable(background));

        // Android 10 à 14 : le système peut poser un voile translucide derrière les barres pour
        // garantir le contraste des icônes — voile blanc sur fond sombre, donc un gris clair. On
        // le désactive puisqu'on gère nous-mêmes le contraste juste en dessous.
        // Ces deux propriétés sont dépréciées à partir d'Android 15, où elles ne font plus rien :
        // sans effet donc sur le téléphone de test, mais utiles sur les versions antérieures.
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
        {
#pragma warning disable CA1422 // Déprécié sur Android 35+, sans effet — conservé pour Android 10-14.
            window.NavigationBarContrastEnforced = false;
            window.StatusBarContrastEnforced = false;
#pragma warning restore CA1422
        }

        // Sans voile système, plus rien ne garantit la lisibilité des icônes des barres : on la
        // règle nous-mêmes, icônes sombres sur fond clair et inversement.
        var insets = AndroidX.Core.View.WindowCompat.GetInsetsController(window, window.DecorView);
        if (insets is not null)
        {
            insets.AppearanceLightNavigationBars = !isDark;
            insets.AppearanceLightStatusBars = !isDark;
        }
    }
#endif
}
