using System.Windows;
using System.Windows.Controls;

namespace FvCad;

public partial class PlantDataWindow : Window
{
    public int? NumeroInverter =>
        int.TryParse(NumeroInverterBox.Text.Trim(), out var count) ? count : null;
    public string TipologiaImpianto =>
        (TipologiaImpiantoCombo.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Nuovo";
    public DateTime? DataInizioLavori => DataInizioLavoriPicker.SelectedDate?.Date;
    public DateTime? DataFineLavori => DataFineLavoriPicker.SelectedDate?.Date;

    public PlantDataWindow(ProjectData projectData)
    {
        InitializeComponent();
        NumeroInverterBox.Text = projectData.NumeroInverter.ToString();
        foreach (ComboBoxItem item in TipologiaImpiantoCombo.Items)
        {
            if (item.Content?.ToString() == projectData.TipologiaImpianto)
            {
                TipologiaImpiantoCombo.SelectedItem = item;
                break;
            }
        }

        DataInizioLavoriPicker.SelectedDate = projectData.DataInizioLavori;
        DataFineLavoriPicker.SelectedDate = projectData.DataFineLavori;
        Loaded += (_, _) => NumeroInverterBox.Focus();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (NumeroInverter is not int inverterCount || inverterCount is < 1 or > 128)
        {
            MessageBox.Show(
                this,
                "Inserisci un numero di inverter compreso tra 1 e 128.",
                "Numero inverter non valido",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            NumeroInverterBox.Focus();
            NumeroInverterBox.SelectAll();
            return;
        }

        DialogResult = true;
    }
}
