using System.Windows;

namespace FvCad;

public partial class ProjectDetailsWindow : Window
{
    public string NomeProgetto => NomeProgettoBox.Text.Trim();
    public DateTime? DataProgetto => DataProgettoPicker.SelectedDate?.Date;
    public bool OpenProjectRequested { get; private set; }

    public ProjectDetailsWindow()
        : this(null)
    {
    }

    public ProjectDetailsWindow(ProjectData? projectData)
    {
        InitializeComponent();
        if (projectData is null)
        {
            DataProgettoPicker.SelectedDate = DateTime.Today;
        }
        else
        {
            Title = "Dati Progetto";
            DialogHeading.Text = "Dati Progetto";
            DialogDescription.Text = "Modifica nome e data del progetto.";
            DialogDescription.Text += $"\nCreato con: {projectData.CreatedWithVersion ?? "versione non registrata"}" +
                                      $"; ultimo salvataggio: {projectData.LastSavedWithVersion ?? "versione non registrata"}.";
            ConfirmButton.Content = "Salva";
            OpenProjectButton.Visibility = Visibility.Collapsed;
            NomeProgettoBox.Text = projectData.NomeProgetto;
            DataProgettoPicker.SelectedDate = projectData.DataProgetto;
        }

        Loaded += (_, _) => NomeProgettoBox.Focus();
    }

    private void OpenProject_Click(object sender, RoutedEventArgs e)
    {
        OpenProjectRequested = true;
        DialogResult = true;
    }

    private void CreateProject_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NomeProgetto))
        {
            MessageBox.Show(
                this,
                "Il campo Nome Progetto è obbligatorio.",
                "Dati progetto mancanti",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            NomeProgettoBox.Focus();
            return;
        }

        if (DataProgetto is null)
        {
            MessageBox.Show(
                this,
                "La Data Progetto è obbligatoria.",
                "Dati progetto mancanti",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            DataProgettoPicker.Focus();
            return;
        }

        DialogResult = true;
    }
}
