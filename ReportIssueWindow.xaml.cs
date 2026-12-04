using System.ComponentModel;
using System.Diagnostics;
using System.Windows;

namespace FvCad;

public partial class ReportIssueWindow : Window
{
    public ReportIssueWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => NameBox.Focus();
    }

    private void PrepareEmail_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        var report = ReportBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(report))
        {
            MessageBox.Show(this, "Inserisci il nome e il testo della segnalazione.",
                "Segnala Bug / Miglioria", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        report = report.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
        var body = $"Nome: {name}\r\n\r\nSegnalazione:\r\n{report}";
        var mailto = "mailto:project@tecnow.tech?subject=" +
            Uri.EscapeDataString("SEGNALAZIONE FVCAD") +
            "&body=" + Uri.EscapeDataString(body);

        try
        {
            Process.Start(new ProcessStartInfo(mailto) { UseShellExecute = true });
            DialogResult = true;
        }
        catch (Win32Exception ex)
        {
            MessageBox.Show(this,
                $"Impossibile aprire il programma di posta. Verifica che sia configurato.\n\n{ex.Message}",
                "Segnala Bug / Miglioria", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(this,
                $"Impossibile aprire il programma di posta. Verifica che sia configurato.\n\n{ex.Message}",
                "Segnala Bug / Miglioria", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
