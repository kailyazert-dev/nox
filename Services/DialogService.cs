namespace Nox.Services;

public static class DialogService
{
    static Page? CurrentPage => Application.Current?.Windows.FirstOrDefault()?.Page;

    public static Task AlertAsync(string title, string message, string cancel = "OK") =>
        CurrentPage is { } page ? page.DisplayAlertAsync(title, message, cancel) : Task.CompletedTask;

    public static Task<bool> ConfirmAsync(string title, string message, string accept, string cancel) =>
        CurrentPage is { } page ? page.DisplayAlertAsync(title, message, accept, cancel) : Task.FromResult(false);

    public static Task<string?> PromptAsync(string title, string message, string accept = "OK", string cancel = "Annuler", string? placeholder = null) =>
        CurrentPage is { } page ? page.DisplayPromptAsync(title, message, accept, cancel, placeholder: placeholder) : Task.FromResult<string?>(null);
}
