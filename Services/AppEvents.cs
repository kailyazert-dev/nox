namespace Nox.Services;

public static class AppEvents
{
    public static event Action? HistoryCleared;
    public static void RaiseHistoryCleared() => HistoryCleared?.Invoke();

    public static event Action? DisplayNameChanged;
    public static void RaiseDisplayNameChanged() => DisplayNameChanged?.Invoke();
}
