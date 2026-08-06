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
    }
}
