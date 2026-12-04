namespace FvCad;

internal static class AppVersion
{
    public static Version Current { get; } =
        typeof(AppVersion).Assembly.GetName().Version
        ?? throw new InvalidOperationException("Versione dell'applicazione non disponibile.");
}
