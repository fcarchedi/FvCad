using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace FvCad;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        if (e.Args.Length > 0 && e.Args[0] == "--install-update")
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            InstallUpdate(e.Args);
            Shutdown();
            return;
        }

        base.OnStartup(e);
        ThemeManager.Initialize();
        new MainWindow().Show();

        if (e.Args.Length == 2 && e.Args[0] == "--clean-update" &&
            Guid.TryParseExact(e.Args[1], "N", out _))
        {
            if (EventWaitHandle.TryOpenExisting($@"Local\FvCadStarted-{e.Args[1]}", out var ready))
            {
                using (ready)
                {
                    ready.Set();
                }
            }

            _ = CleanupUpdateAsync(e.Args[1]);
        }
    }

    private static async Task CleanupUpdateAsync(string id)
    {
        var directory = Path.Combine(Path.GetTempPath(), "FvCad-updates", id);
        for (var attempt = 0; attempt < 20; attempt++)
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }

                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 19)
                {
                    MessageBox.Show($"Aggiornamento installato, ma non è stato possibile eliminare i file temporanei: {ex.Message}",
                        "FV Cad", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
            }

            await Task.Delay(500);
        }
    }

    private static void InstallUpdate(string[] args)
    {
        string? oldPath = null;
        string? newPath = null;
        var copied = false;
        var launched = false;
        try
        {
            if (args.Length != 3 || !int.TryParse(args[1], out var processId) ||
                !Path.IsPathFullyQualified(args[2]))
            {
                throw new InvalidDataException("Parametri di aggiornamento non validi.");
            }

            oldPath = Path.GetFullPath(args[2]);
            var source = Environment.ProcessPath ?? throw new InvalidOperationException("Eseguibile non disponibile.");
            var parentDirectory = Path.GetDirectoryName(source) ?? throw new InvalidOperationException("Cartella temporanea non disponibile.");
            var tempRoot = Path.Combine(Path.GetTempPath(), "FvCad-updates");
            var id = Path.GetFileName(parentDirectory);
            if (!Guid.TryParseExact(id, "N", out _) ||
                !Path.GetFullPath(parentDirectory).Equals(Path.GetFullPath(Path.Combine(tempRoot, id)), StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(source) != $"FvCad - {AppVersion.Current.ToString(3)}.exe")
            {
                throw new InvalidDataException("Eseguibile di aggiornamento non valido.");
            }

            using var oldProcess = Process.GetProcessById(processId);
            if (!string.Equals(oldProcess.MainModule?.FileName, oldPath, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Il processo da aggiornare non corrisponde all'applicazione.");
            }

            using (var ready = EventWaitHandle.OpenExisting($@"Local\FvCadUpdate-{id}"))
            {
                ready.Set();
            }

            if (!oldProcess.WaitForExit(120000))
            {
                throw new InvalidOperationException("L'applicazione non si è chiusa in tempo.");
            }

            newPath = UpdateInstaller.CopyExecutable(source, UpdateInstaller.GetDesktopDirectory());
            copied = true;
            using var started = new EventWaitHandle(false, EventResetMode.ManualReset, $@"Local\FvCadStarted-{id}");
            var start = new ProcessStartInfo(newPath) { UseShellExecute = false };
            start.ArgumentList.Add("--clean-update");
            start.ArgumentList.Add(id);
            using var newProcess = Process.Start(start) ?? throw new InvalidOperationException("Impossibile avviare la nuova versione.");
            launched = true;
            if (!started.WaitOne(TimeSpan.FromSeconds(30)))
            {
                throw new InvalidOperationException("La nuova versione non ha confermato l'avvio.");
            }

            try
            {
                File.Delete(oldPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show($"La nuova versione è stata avviata, ma non è stato possibile eliminare \"{oldPath}\": {ex.Message}",
                    "FV Cad", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
                                   InvalidOperationException or ArgumentException or Win32Exception or
                                   NotSupportedException or WaitHandleCannotBeOpenedException)
        {
            if (copied && !launched && newPath is not null)
            {
                try
                {
                    File.Delete(newPath);
                }
                catch (Exception cleanupException) when (cleanupException is IOException or UnauthorizedAccessException)
                {
                    MessageBox.Show($"Impossibile rimuovere il nuovo file: {cleanupException.Message}",
                        "FV Cad", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }

            MessageBox.Show($"Aggiornamento non completato: {ex.Message}\nLa versione precedente non è stata modificata.",
                "FV Cad", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}

