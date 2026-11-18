using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FvCad;

public partial class BatteryDetailsWindow : Window
{
    private sealed record BmsRow(
        TextBox Brand,
        TextBox Model,
        TextBox SerialNumber,
        TextBox BatteryCount,
        Button ApplyBatteryCount,
        StackPanel BatteriesPanel,
        List<BatteryRow> BatteryRows);

    private sealed record BatteryRow(
        TextBox Brand,
        TextBox Model,
        TextBox Power,
        TextBox SerialNumber);

    private readonly List<BmsRow> _bmsRows = [];
    private readonly List<BatteryRow> _batteriesWithoutBmsRows = [];
    public List<BmsData> BmsList { get; private set; } = [];
    public List<BatteryModuleData> BatteriesWithoutBms { get; private set; } = [];

    public BatteryDetailsWindow(List<BmsData> existingBmsList, List<BatteryModuleData> existingBatteriesWithoutBms)
    {
        InitializeComponent();
        BmsList = existingBmsList.Select(bms => new BmsData
        {
            Brand = bms.Brand,
            Model = bms.Model,
            SerialNumber = bms.SerialNumber,
            Batteries = bms.Batteries.Select(b => new BatteryModuleData
            {
                Brand = b.Brand,
                Model = b.Model,
                PowerKw = b.PowerKw,
                SerialNumber = b.SerialNumber
            }).ToList()
        }).ToList();
        BatteriesWithoutBms = existingBatteriesWithoutBms.Select(b => new BatteryModuleData
        {
            Brand = b.Brand,
            Model = b.Model,
            PowerKw = b.PowerKw,
            SerialNumber = b.SerialNumber
        }).ToList();

        BmsCountBox.Text = BmsList.Count.ToString(CultureInfo.CurrentCulture);
        BatteriesWithoutBmsCountBox.Text = BatteriesWithoutBms.Count.ToString(CultureInfo.CurrentCulture);
        UpdateVisibility();
        BuildContent();
    }

    private void UpdateVisibility()
    {
        var hasBms = BmsList.Count > 0;
        BatteriesWithoutBmsPanel.Visibility = hasBms ? Visibility.Collapsed : Visibility.Visible;
    }

    private void BuildContent()
    {
        if (BmsList.Count > 0)
        {
            BuildBmsRows();
        }
        else
        {
            BuildBatteriesWithoutBmsRows();
        }
    }

    private void BmsCount_Changed(object sender, TextChangedEventArgs e)
    {
        // Abilita il pulsante Applica solo se il valore è valido
    }

    private void ApplyBmsCount_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(BmsCountBox.Text, out var count) || count is < 0 or > 100)
        {
            MessageBox.Show(
                this,
                "Inserisci un numero di BMS compreso tra 0 e 100.",
                "Numero BMS non valido",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            BmsCountBox.Focus();
            BmsCountBox.SelectAll();
            return;
        }

        // Aggiungi o rimuovi BMS
        while (BmsList.Count < count)
        {
            BmsList.Add(new BmsData());
        }

        while (BmsList.Count > count)
        {
            BmsList.RemoveAt(BmsList.Count - 1);
        }

        UpdateVisibility();
        BuildContent();
    }

    private void ApplyBatteriesWithoutBmsCount_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(BatteriesWithoutBmsCountBox.Text, out var count) || count is < 0 or > 1000)
        {
            MessageBox.Show(
                this,
                "Inserisci un numero di moduli batteria compreso tra 0 e 1000.",
                "Numero moduli non valido",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            BatteriesWithoutBmsCountBox.Focus();
            BatteriesWithoutBmsCountBox.SelectAll();
            return;
        }

        while (BatteriesWithoutBms.Count < count)
        {
            BatteriesWithoutBms.Add(new BatteryModuleData());
        }

        while (BatteriesWithoutBms.Count > count)
        {
            BatteriesWithoutBms.RemoveAt(BatteriesWithoutBms.Count - 1);
        }

        BuildBatteriesWithoutBmsRows();
    }

    private void BuildBmsRows()
    {
        BmsPanel.Children.Clear();
        _bmsRows.Clear();

        for (var bmsIndex = 0; bmsIndex < BmsList.Count; bmsIndex++)
        {
            var bms = BmsList[bmsIndex];
            var bmsCard = CreateBmsCard(bmsIndex, bms);
            BmsPanel.Children.Add(bmsCard);
        }
    }

    private void BuildBatteriesWithoutBmsRows()
    {
        BmsPanel.Children.Clear();
        _batteriesWithoutBmsRows.Clear();

        for (var index = 0; index < BatteriesWithoutBms.Count; index++)
        {
            var battery = BatteriesWithoutBms[index];
            var rowGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var moduleLabel = new TextBlock
            {
                Text = $"Modulo {index + 1}:",
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            rowGrid.Children.Add(moduleLabel);

            var brand = CreateField(rowGrid, 1, "Marca", battery.Brand);
            var model = CreateField(rowGrid, 2, "Modello", battery.Model);
            var power = CreateField(rowGrid, 3, "Potenza (KW)", battery.PowerKw > 0
                ? battery.PowerKw.ToString("0.##", CultureInfo.CurrentCulture)
                : "");
            var serial = CreateField(rowGrid, 4, "S/N", battery.SerialNumber);

            _batteriesWithoutBmsRows.Add(new BatteryRow(brand, model, power, serial));

            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(248, 250, 252)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(216, 224, 234)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8),
                Child = rowGrid
            };
            BmsPanel.Children.Add(card);
        }
    }

    private Border CreateBmsCard(int bmsIndex, BmsData bms)
    {
        var mainGrid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        mainGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        // Riga BMS
        var bmsGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        bmsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        bmsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bmsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bmsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var bmsLabel = new TextBlock
        {
            Text = $"BMS {bmsIndex + 1}:",
            FontWeight = FontWeights.Bold,
            FontSize = 14,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        bmsGrid.Children.Add(bmsLabel);

        var bmsBrand = CreateField(bmsGrid, 1, "Marca", bms.Brand);
        var bmsModel = CreateField(bmsGrid, 2, "Modello", bms.Model);
        var bmsSerial = CreateField(bmsGrid, 3, "S/N", bms.SerialNumber);

        Grid.SetRow(bmsGrid, 0);
        mainGrid.Children.Add(bmsGrid);

        // Riga N° Moduli Batteria
        var batteryCountGrid = new Grid { Margin = new Thickness(80, 0, 0, 8) };
        batteryCountGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        batteryCountGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        batteryCountGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var batteryCountLabel = new TextBlock
        {
            Text = "N° Moduli Batteria:",
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        batteryCountGrid.Children.Add(batteryCountLabel);

        var batteryCountBox = new TextBox
        {
            Text = bms.Batteries.Count.ToString(CultureInfo.CurrentCulture),
            Width = 60,
            Height = 28,
            VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        };
        Grid.SetColumn(batteryCountBox, 1);
        batteryCountGrid.Children.Add(batteryCountBox);

        var applyBatteryCountBtn = new Button
        {
            Content = "Applica",
            Padding = new Thickness(10, 5, 10, 5),
            Height = 28
        };
        Grid.SetColumn(applyBatteryCountBtn, 2);
        batteryCountGrid.Children.Add(applyBatteryCountBtn);

        Grid.SetRow(batteryCountGrid, 1);
        mainGrid.Children.Add(batteryCountGrid);

        // Pannello batterie
        var batteriesPanel = new StackPanel { Margin = new Thickness(80, 0, 0, 0) };
        Grid.SetRow(batteriesPanel, 2);
        mainGrid.Children.Add(batteriesPanel);

        var batteryRows = new List<BatteryRow>();
        var bmsRow = new BmsRow(bmsBrand, bmsModel, bmsSerial, batteryCountBox, applyBatteryCountBtn, batteriesPanel, batteryRows);
        _bmsRows.Add(bmsRow);

        // Popola le batterie esistenti
        BuildBatteryRows(bmsRow, bms.Batteries);

        // Evento per applicare il numero di batterie
        applyBatteryCountBtn.Click += (_, _) =>
        {
            if (!int.TryParse(batteryCountBox.Text, out var count) || count is < 0 or > 1000)
            {
                MessageBox.Show(
                    this,
                    "Inserisci un numero di moduli batteria compreso tra 0 e 1000.",
                    "Numero moduli non valido",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                batteryCountBox.Focus();
                batteryCountBox.SelectAll();
                return;
            }

            while (bms.Batteries.Count < count)
            {
                bms.Batteries.Add(new BatteryModuleData());
            }

            while (bms.Batteries.Count > count)
            {
                bms.Batteries.RemoveAt(bms.Batteries.Count - 1);
            }

            BuildBatteryRows(bmsRow, bms.Batteries);
        };

        return new Border
        {
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(216, 224, 234)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(12),
            Child = mainGrid
        };
    }

    private void BuildBatteryRows(BmsRow bmsRow, List<BatteryModuleData> batteries)
    {
        bmsRow.BatteriesPanel.Children.Clear();
        bmsRow.BatteryRows.Clear();

        for (var index = 0; index < batteries.Count; index++)
        {
            var battery = batteries[index];
            var rowGrid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var moduleLabel = new TextBlock
            {
                Text = $"Modulo {index + 1}:",
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            rowGrid.Children.Add(moduleLabel);

            var brand = CreateField(rowGrid, 1, "Marca", battery.Brand);
            var model = CreateField(rowGrid, 2, "Modello", battery.Model);
            var power = CreateField(rowGrid, 3, "Potenza (KW)", battery.PowerKw > 0
                ? battery.PowerKw.ToString("0.##", CultureInfo.CurrentCulture)
                : "");
            var serial = CreateField(rowGrid, 4, "S/N", battery.SerialNumber);

            bmsRow.BatteryRows.Add(new BatteryRow(brand, model, power, serial));

            var card = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(248, 250, 252)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(216, 224, 234)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8),
                Child = rowGrid
            };
            bmsRow.BatteriesPanel.Children.Add(card);
        }
    }

    private static TextBox CreateField(Grid grid, int column, string label, string value)
    {
        var fieldPanel = new StackPanel { Margin = new Thickness(4, 0, 4, 0) };
        fieldPanel.Children.Add(new TextBlock
        {
            Text = label,
            FontSize = 11,
            Margin = new Thickness(0, 0, 0, 3)
        });
        var textBox = new TextBox
        {
            Text = value,
            Height = 28,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        fieldPanel.Children.Add(textBox);
        Grid.SetColumn(fieldPanel, column);
        grid.Children.Add(fieldPanel);
        return textBox;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (BmsList.Count > 0)
        {
            // Salva con BMS
            var updatedBmsList = new List<BmsData>(_bmsRows.Count);

            for (var bmsIndex = 0; bmsIndex < _bmsRows.Count; bmsIndex++)
            {
                var bmsRow = _bmsRows[bmsIndex];

                if (string.IsNullOrWhiteSpace(bmsRow.Brand.Text) ||
                    string.IsNullOrWhiteSpace(bmsRow.Model.Text) ||
                    string.IsNullOrWhiteSpace(bmsRow.SerialNumber.Text))
                {
                    MessageBox.Show(
                        this,
                        $"Completa Marca, Modello e S/N del BMS {bmsIndex + 1}.",
                        "Dati BMS mancanti",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                var updatedBatteries = new List<BatteryModuleData>(bmsRow.BatteryRows.Count);
                for (var batteryIndex = 0; batteryIndex < bmsRow.BatteryRows.Count; batteryIndex++)
                {
                    var batteryRow = bmsRow.BatteryRows[batteryIndex];

                    if (string.IsNullOrWhiteSpace(batteryRow.Brand.Text) ||
                        string.IsNullOrWhiteSpace(batteryRow.Model.Text) ||
                        string.IsNullOrWhiteSpace(batteryRow.SerialNumber.Text))
                    {
                        MessageBox.Show(
                            this,
                            $"Completa Marca, Modello e S/N del Modulo {batteryIndex + 1} del BMS {bmsIndex + 1}.",
                            "Dati batteria mancanti",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                        return;
                    }

                    if (!double.TryParse(batteryRow.Power.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var powerKw) ||
                        !double.IsFinite(powerKw) || powerKw <= 0)
                    {
                        MessageBox.Show(
                            this,
                            $"Inserisci una Potenza (KW) valida e maggiore di zero per il Modulo {batteryIndex + 1} del BMS {bmsIndex + 1}.",
                            "Potenza non valida",
                            MessageBoxButton.OK,
                            MessageBoxImage.Warning);
                        batteryRow.Power.Focus();
                        batteryRow.Power.SelectAll();
                        return;
                    }

                    updatedBatteries.Add(new BatteryModuleData
                    {
                        Brand = batteryRow.Brand.Text.Trim(),
                        Model = batteryRow.Model.Text.Trim(),
                        PowerKw = powerKw,
                        SerialNumber = batteryRow.SerialNumber.Text.Trim()
                    });
                }

                updatedBmsList.Add(new BmsData
                {
                    Brand = bmsRow.Brand.Text.Trim(),
                    Model = bmsRow.Model.Text.Trim(),
                    SerialNumber = bmsRow.SerialNumber.Text.Trim(),
                    Batteries = updatedBatteries
                });
            }

            BmsList = updatedBmsList;
            BatteriesWithoutBms = [];
        }
        else
        {
            // Salva senza BMS
            var updatedBatteries = new List<BatteryModuleData>(_batteriesWithoutBmsRows.Count);

            for (var index = 0; index < _batteriesWithoutBmsRows.Count; index++)
            {
                var row = _batteriesWithoutBmsRows[index];

                if (string.IsNullOrWhiteSpace(row.Brand.Text) ||
                    string.IsNullOrWhiteSpace(row.Model.Text) ||
                    string.IsNullOrWhiteSpace(row.SerialNumber.Text))
                {
                    MessageBox.Show(
                        this,
                        $"Completa Marca, Modello e S/N del Modulo {index + 1}.",
                        "Dati batteria mancanti",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    return;
                }

                if (!double.TryParse(row.Power.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var powerKw) ||
                    !double.IsFinite(powerKw) || powerKw <= 0)
                {
                    MessageBox.Show(
                        this,
                        $"Inserisci una Potenza (KW) valida e maggiore di zero per il Modulo {index + 1}.",
                        "Potenza non valida",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                    row.Power.Focus();
                    row.Power.SelectAll();
                    return;
                }

                updatedBatteries.Add(new BatteryModuleData
                {
                    Brand = row.Brand.Text.Trim(),
                    Model = row.Model.Text.Trim(),
                    PowerKw = powerKw,
                    SerialNumber = row.SerialNumber.Text.Trim()
                });
            }

            BmsList = [];
            BatteriesWithoutBms = updatedBatteries;
        }

        DialogResult = true;
    }
}
