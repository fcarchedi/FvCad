using System.IO;
using System.Security.Cryptography;

namespace FvCad;

internal static class UpdateInstaller
{
    public static string GetDesktopDirectory()
    {
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        if (string.IsNullOrWhiteSpace(desktop) || !Directory.Exists(desktop))
        {
            throw new DirectoryNotFoundException("La cartella Desktop non è disponibile.");
        }

        return desktop;
    }

    public static string CopyExecutable(string source, string destinationDirectory)
    {
        var destination = Path.Combine(destinationDirectory, Path.GetFileName(source));
        var created = false;
        var complete = false;
        try
        {
            using (var input = File.OpenRead(source))
            using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                input.CopyTo(output);
                output.Flush(flushToDisk: true);
            }

            using var sourceStream = File.OpenRead(source);
            using var destinationStream = File.OpenRead(destination);
            if (!SHA256.HashData(sourceStream).SequenceEqual(SHA256.HashData(destinationStream)))
            {
                throw new InvalidDataException("La verifica dell'eseguibile copiato sul Desktop è fallita.");
            }

            complete = true;
            return destination;
        }
        finally
        {
            if (created && !complete)
            {
                File.Delete(destination);
            }
        }
    }
}
