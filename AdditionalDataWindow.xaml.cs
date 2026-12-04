using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace FvCad;

public partial class AdditionalDataWindow : Window
{
    private sealed record DataRow(Grid Container, TextBox Dato, TextBox Valore);
    private readonly List<DataRow> _rows = [];

    public List<AdditionalDataEntry> AdditionalData { get; private set; } = [];

    public AdditionalDataWindow(List<AdditionalDataEntry> entries)
    {
        InitializeComponent();
        foreach (var entry in entries)
        {
            AddRow(entry.Dato, entry.Valore);
        }
    }

    private void AddRow(string dato, string valore)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });

        var datoBox = new TextBox { Text = dato, Margin = new Thickness(0, 0, 8, 0) };
        var valoreBox = new TextBox { Text = valore, Margin = new Thickness(0, 0, 8, 0) };
        AutomationProperties.SetName(datoBox, "Dato");
        AutomationProperties.SetName(valoreBox, "Valore");
        Grid.SetColumn(valoreBox, 1);
        grid.Children.Add(datoBox);
        grid.Children.Add(valoreBox);

        var deleteIcon = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 2,4 L 14,4 M 5,4 L 5,2 L 11,2 L 11,4 M 4,4 L 5,14 L 11,14 L 12,4 M 7,6 L 7,12 M 9,6 L 9,12"),
            StrokeThickness = 1.5,
            Width = 16,
            Height = 16,
            Stretch = Stretch.Uniform
        };
        deleteIcon.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "RequiredBrush");
        var deleteButton = new Button
        {
            ToolTip = "Elimina riga",
            Padding = new Thickness(6),
            VerticalAlignment = VerticalAlignment.Center,
            Content = deleteIcon
        };
        AutomationProperties.SetName(deleteButton, "Elimina riga");
        Grid.SetColumn(deleteButton, 2);
        grid.Children.Add(deleteButton);

        var row = new DataRow(grid, datoBox, valoreBox);
        deleteButton.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Eliminare questa riga?", "Conferma eliminazione",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
            {
                _rows.Remove(row);
                RowsPanel.Children.Remove(row.Container);
            }
        };
        _rows.Add(row);
        RowsPanel.Children.Add(grid);
    }

    private void AddRow_Click(object sender, RoutedEventArgs e)
    {
        AddRow("", "");
        _rows[^1].Dato.Focus();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        AdditionalData = _rows.Select(row => new AdditionalDataEntry
        {
            Dato = row.Dato.Text.Trim(),
            Valore = row.Valore.Text.Trim()
        }).ToList();
        DialogResult = true;
    }
}
