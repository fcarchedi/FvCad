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

        if (e.Args.Length == 2 && e.Args[0] == "--clean-update" &&
            Guid.TryParseExact(e.Args[1], "N", out _))
        {
            var directory = Path.Combine(Path.GetTempPath(), "FvCad-updates", e.Args[1]);
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                MessageBox.Show($"Aggiornamento installato, ma non è stato possibile eliminare i file temporanei: {ex.Message}",
                    "FV Cad", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        base.OnStartup(e);
        new MainWindow().Show();
    }

    private static void InstallUpdate(string[] args)
    {
        string? oldPath = null;
        string? newPath = null;
        var copied = false;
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

            newPath = Path.Combine(Path.GetDirectoryName(oldPath)!, Path.GetFileName(source));
            File.Copy(source, newPath, overwrite: false);
            copied = true;
            var start = new ProcessStartInfo(newPath) { UseShellExecute = false };
            start.ArgumentList.Add("--clean-update");
            start.ArgumentList.Add(id);
            Process.Start(start);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or
                                   InvalidOperationException or ArgumentException or Win32Exception or
                                   NotSupportedException or WaitHandleCannotBeOpenedException)
        {
            if (copied && newPath is not null)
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

