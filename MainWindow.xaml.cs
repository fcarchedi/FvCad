using Microsoft.Win32;
using ClosedXML.Excel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Media;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using PdfSharp;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace FvCad;

public partial class MainWindow : Window
{
    private static readonly Brush[] MpptColors =
    [
        Brushes.LimeGreen, Brushes.Magenta, Brushes.DarkOrange, Brushes.DodgerBlue,
        Brushes.MediumVioletRed, Brushes.DarkCyan, Brushes.Goldenrod, Brushes.MediumSeaGreen,
        Brushes.IndianRed, Brushes.SlateBlue, Brushes.OliveDrab, Brushes.DeepPink,
        Brushes.Teal, Brushes.Chocolate, Brushes.SteelBlue, Brushes.DarkViolet
    ];

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private const int MaxUndoSteps = 100;
    private const double PdfRenderDpi = 600;
    private const double PdfPointsPerInch = 72;
    private const double WpfDipsPerInch = 96;
    private const double A4WidthPoints = 595.275590551;
    private const double A4HeightPoints = 841.88976378;
    private const double PdfHeaderHeight = 64;
    private const double PdfLogoWidth = 176;

    private ProjectData _project = new()
    {
        NumeroInverter = 1,
        Inverters = [new InverterData { Name = "Inverter 1" }]
    };
    private readonly List<UndoSnapshot> _undoHistory = [];
    private string? _selectedPanelId;
    private int _selectedMppt = 1;
    private int? _drawingMppt;
    private readonly List<string> _drawingPanelIds = [];
    private readonly HashSet<string> _selectedPanelIds = [];
    private PanelData? _draggedPanel;
    private Point _dragStartPointer;
    private readonly Dictionary<string, Point> _dragStartPositions = [];
    private bool _isMarqueeSelecting;
    private Point _marqueeStart;
    private HashSet<string> _marqueeBaseSelection = [];
    private Rectangle? _selectionRectangle;
    private bool _dragUndoRecorded;
    private bool _serialRecording;
    private string? _serialRecordingPanelId;
    private bool _updatingPanelEditor;
    private double _zoom = 1;
    private string? _projectPath;
    private string _savedProjectState = "";
    private bool _updatingMpptCombo;
    private bool _mpptSelectionIsNull = true;
    private bool _updatingInverterEditor;
    private bool _updatingInverterTabs;
    private bool _skipCloseConfirmation;

    private sealed record UndoSnapshot(
        ProjectData Project,
        List<string> SelectedPanelIds,
        int SelectedMppt,
        bool MpptSelectionIsNull,
        int? DrawingMppt,
        List<string> DrawingPanelIds,
        bool SerialRecording,
        string? SerialRecordingPanelId,
        int ActiveInverterIndex);
    private sealed record PanelExportRow(
        string Label,
        int? Mppt,
        int? PanelNumber,
        string SerialNumber,
        double? Power,
        bool IsBlank = false);

    public MainWindow()
    {
        _updatingInverterEditor = true;
        InitializeComponent();
        UpdateWindowTitle();
        _updatingInverterEditor = false;
        RebuildInverterTabs();
        UpdateInverterEditor();
        RebuildMpptControls();
        RenderWorkspace();
        UpdatePanelEditor();
        UpdateDeleteNetButton();
        _savedProjectState = SerializeCurrentProjectState();
    }

    private static Brush GetMpptColor(int mppt) => MpptColors[(mppt - 1) % MpptColors.Length];

    private void UpdateWindowTitle()
    {
        Title = $"FV Cad - Layout Pannelli     Ver. {AppVersion.Current.ToString(3)}";
        if (_projectPath is not null)
        {
            Title += $" - {System.IO.Path.GetFileName(_projectPath)}";
        }
    }

    private string GetProjectFileBaseName()
    {
        var invalidFileNameChars = System.IO.Path.GetInvalidFileNameChars();
        var builder = new StringBuilder();
        var capitalizeNext = true;
        var previousWasSeparator = false;

        foreach (var character in _project.NomeProgetto.Trim())
        {
            if (char.IsWhiteSpace(character) || character == '_' || invalidFileNameChars.Contains(character))
            {
                if (!previousWasSeparator)
                {
                    builder.Append('_');
                }

                capitalizeNext = true;
                previousWasSeparator = true;
                continue;
            }

            builder.Append(capitalizeNext ? char.ToUpper(character, CultureInfo.CurrentCulture) : character);
            capitalizeNext = false;
            previousWasSeparator = false;
        }

        var baseName = builder.ToString().Trim('_', '.');
        return string.IsNullOrWhiteSpace(baseName) ? "Progetto" : baseName;
    }

    private void RecordUndoSnapshot()
    {
        var projectCopy = JsonSerializer.Deserialize<ProjectData>(JsonSerializer.Serialize(_project))
            ?? throw new InvalidOperationException("Impossibile creare uno snapshot del progetto per l’annullamento.");
        _undoHistory.Add(new UndoSnapshot(
            projectCopy,
            [.. _selectedPanelIds],
            _selectedMppt,
            _mpptSelectionIsNull,
            _drawingMppt,
            [.. _drawingPanelIds],
            _serialRecording,
            _serialRecordingPanelId,
            _project.ActiveInverterIndex));

        if (_undoHistory.Count > MaxUndoSteps)
        {
            _undoHistory.RemoveAt(0);
        }

        UpdateUndoButton();
    }

    private void UpdateUndoButton()
    {
        UndoButton.IsEnabled = _undoHistory.Count > 0;
        UndoButton.ToolTip = _undoHistory.Count > 0
            ? $"Annulla l’ultima modifica ({_undoHistory.Count} passaggi disponibili)"
            : "Nessuna modifica da annullare";
    }

    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (_undoHistory.Count == 0)
        {
            return;
        }

        var snapshot = _undoHistory[^1];
        _undoHistory.RemoveAt(_undoHistory.Count - 1);
        _project = snapshot.Project;
        _selectedMppt = snapshot.SelectedMppt;
        _mpptSelectionIsNull = snapshot.MpptSelectionIsNull;
        _drawingMppt = snapshot.DrawingMppt;
        _drawingPanelIds.Clear();
        _drawingPanelIds.AddRange(snapshot.DrawingPanelIds);
        _serialRecording = snapshot.SerialRecording;
        _serialRecordingPanelId = snapshot.SerialRecordingPanelId;
        _project.ActiveInverterIndex = snapshot.ActiveInverterIndex;
        UpdateSerialRecordingButton();
        _selectedPanelIds.Clear();
        foreach (var id in snapshot.SelectedPanelIds)
        {
            if (_project.Panels.Any(panel => panel.Id == id))
            {
                _selectedPanelIds.Add(id);
            }
        }

        _selectedPanelId = _selectedPanelIds.Count == 1 ? _selectedPanelIds.Single() : null;
        _draggedPanel = null;
        _dragStartPositions.Clear();
        _dragUndoRecorded = false;
        _dragUndoRecorded = false;
        RebuildMpptControls();
        RebuildInverterTabs();
        UpdateInverterEditor();
        RowsBox.Text = _project.Rows.ToString(CultureInfo.CurrentCulture);
        ColumnsBox.Text = _project.Columns.ToString(CultureInfo.CurrentCulture);
        DefaultWidthBox.Text = _project.DefaultWidth.ToString("0.##", CultureInfo.CurrentCulture);
        DefaultHeightBox.Text = _project.DefaultHeight.ToString("0.##", CultureInfo.CurrentCulture);
        DefaultPowerBox.Text = _project.DefaultPower.ToString("0.##", CultureInfo.CurrentCulture);
        NetHint.Text = _drawingMppt is int mppt
            ? $"Net MPPT {mppt}: clicca i pannelli in sequenza. Doppio clic sul pannello finale per terminare."
            : "Seleziona l’MPPT e avvia il disegno.";
        RenderWorkspace();
        UpdatePanelEditor();
        UpdatePanelCount();
        UpdateUndoButton();
        UpdateDeleteNetButton();
        UpdateStatus("Ultima modifica annullata.");
    }

    private void SerialRecordingButton_Click(object sender, RoutedEventArgs e)
    {
        if (_mpptSelectionIsNull)
        {
            UpdateStatus("Seleziona un MPPT prima di registrare i serial number.");
            return;
        }

        if (_serialRecording)
        {
            StopSerialRecording("Registrazione S/N interrotta.");
            return;
        }

        if (!_project.Nets.Any(net => net.Mppt == _selectedMppt))
        {
            UpdateSerialRecordingButton();
            UpdateStatus($"Disegna prima la net di MPPT {_selectedMppt} per registrare i serial number.");
            return;
        }

        if (_drawingMppt is not null)
        {
            ShowError("Termina o annulla il disegno della net prima di avviare la registrazione S/N.");
            return;
        }

        _serialRecording = true;
        _serialRecordingPanelId = null;
        UpdateSerialRecordingButton();
        UpdateStatus("Registrazione S/N attiva. Seleziona il pannello iniziale.");

        if (_selectedPanelIds.Count == 1)
        {
            var selectedPanel = GetSelectedPanel();
            if (selectedPanel is not null)
            {
                BeginSerialInput(selectedPanel);
            }
        }
    }

    private void UpdateSerialRecordingButton()
    {
        SerialRecordingButton.Content = _serialRecording ? "Stop Registrazione S/N" : "Registra S/N";
        SerialRecordingButton.IsEnabled =
            !_mpptSelectionIsNull &&
            (_serialRecording || _project.Nets.Any(net => net.Mppt == _selectedMppt));
    }

    private void StopSerialRecording(string message)
    {
        _serialRecording = false;
        _serialRecordingPanelId = null;
        UpdateSerialRecordingButton();
        UpdateStatus(message);
    }

    private void BeginSerialInput(PanelData panel)
    {
        _serialRecordingPanelId = panel.Id;
        SetPanelSelection([panel.Id]);
        PanelSerialNumberBox.Focus();
        PanelSerialNumberBox.SelectAll();
        Keyboard.Focus(PanelSerialNumberBox);
        UpdateStatus($"Scansiona o inserisci il S/N per {GetPanelDescription(panel)}, poi premi Invio.");
    }

    private void PanelSerialNumberBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_serialRecording || e.Key is not (Key.Enter or Key.Return))
        {
            return;
        }

        e.Handled = true;
        var panel = _serialRecordingPanelId is null
            ? null
            : _project.Panels.FirstOrDefault(item => item.Id == _serialRecordingPanelId);
        if (panel is null)
        {
            UpdateStatus("Seleziona un pannello prima di registrare il S/N.");
            return;
        }

        var serialNumber = PanelSerialNumberBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(serialNumber))
        {
            ShowError("Il Serial Number non può essere vuoto.");
            PanelSerialNumberBox.Focus();
            return;
        }

        var duplicateOwner = _project.Panels.FirstOrDefault(item =>
            item.Id != panel.Id &&
            string.Equals(item.SerialNumber.Trim(), serialNumber, StringComparison.OrdinalIgnoreCase));
        if (duplicateOwner is not null && !ShowDuplicateSerialBanner(duplicateOwner))
        {
            PanelSerialNumberBox.Focus();
            PanelSerialNumberBox.SelectAll();
            return;
        }

        if (serialNumber != panel.SerialNumber)
        {
            RecordUndoSnapshot();
            panel.SerialNumber = serialNumber;
        }

        var nextPanel = GetNextSerialRecordingPanel(panel);
        RenderWorkspace();
        if (nextPanel is null)
        {
            var completedMppt = panel.Mppt ?? _selectedMppt;
            StopSerialRecording($"Acquisizione S/N su MPPT {completedMppt} terminata.");
            UpdatePanelEditor();
            ShowSerialRecordingCompleteBanner(completedMppt);
            return;
        }

        BeginSerialInput(nextPanel);
    }

    private void ShowSerialRecordingCompleteBanner(int mppt)
    {
        SystemSounds.Asterisk.Play();
        var confirmation = new Window
        {
            Title = "Registrazione S/N completata",
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            FontFamily = new FontFamily("Arial"),
            Background = Brushes.White
        };

        var layout = new StackPanel { MinWidth = 380 };
        layout.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(37, 99, 160)),
            Padding = new Thickness(20, 14, 20, 14),
            Child = new TextBlock
            {
                Text = $"Acquisizione S/N su MPPT {mppt} terminata",
                Foreground = Brushes.White,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                TextWrapping = TextWrapping.Wrap
            }
        });

        var button = new Button
        {
            Content = "OK",
            IsDefault = true,
            MinWidth = 88,
            Padding = new Thickness(14, 7, 14, 7),
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(12)
        };
        button.Click += (_, _) => confirmation.Close();
        layout.Children.Add(button);
        confirmation.Content = layout;
        confirmation.ShowDialog();
    }

    private bool ShowDuplicateSerialBanner(PanelData ownerPanel)
    {
        SystemSounds.Exclamation.Play();
        var mppt = ownerPanel.Mppt?.ToString(CultureInfo.CurrentCulture) ?? "—";
        var panelNumber = GetPanelNumber(ownerPanel)?.ToString(CultureInfo.CurrentCulture) ?? "—";
        var confirmation = new Window
        {
            Title = "Serial Number già in uso",
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            FontFamily = new FontFamily("Arial"),
            Background = Brushes.White
        };

        var layout = new StackPanel { MinWidth = 500 };
        layout.Children.Add(new Border
        {
            Background = Brushes.Firebrick,
            Padding = new Thickness(20, 14, 20, 14),
            Child = new TextBlock
            {
                Text = $"S/N già in uso in MPPT {mppt} - PANNELLO {panelNumber} !",
                Foreground = Brushes.White,
                FontSize = 16,
                FontWeight = FontWeights.Bold,
                TextWrapping = TextWrapping.Wrap
            }
        });

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(12)
        };
        var repeatButton = new Button
        {
            Content = "Ripeti registrazione S/N",
            IsDefault = true,
            IsCancel = true,
            Padding = new Thickness(12, 7, 12, 7),
            Margin = new Thickness(0, 0, 8, 0)
        };
        repeatButton.Click += (_, _) => confirmation.DialogResult = false;
        var duplicateButton = new Button
        {
            Content = "Usa S/N duplicato",
            Padding = new Thickness(12, 7, 12, 7)
        };
        duplicateButton.Click += (_, _) => confirmation.DialogResult = true;
        buttons.Children.Add(repeatButton);
        buttons.Children.Add(duplicateButton);
        layout.Children.Add(buttons);
        confirmation.Content = layout;
        confirmation.Loaded += (_, _) => repeatButton.Focus();
        return confirmation.ShowDialog() == true;
    }

    private PanelData? GetNextSerialRecordingPanel(PanelData panel)
    {
        var net = _project.Nets.FirstOrDefault(item => item.PanelIds.Contains(panel.Id));
        if (net is not null)
        {
            var index = net.PanelIds.IndexOf(panel.Id);
            if (index + 1 < net.PanelIds.Count)
            {
                return _project.Panels.FirstOrDefault(item => item.Id == net.PanelIds[index + 1]);
            }

            return null;
        }

        if (panel.Mppt is not int mppt)
        {
            return null;
        }

        var mpptPanels = _project.Panels
            .Where(item => item.Mppt == mppt)
            .OrderBy(item => item.Y)
            .ThenBy(item => item.X)
            .ToList();
        var panelIndex = mpptPanels.FindIndex(item => item.Id == panel.Id);
        return panelIndex >= 0 && panelIndex + 1 < mpptPanels.Count
            ? mpptPanels[panelIndex + 1]
            : null;
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom + 0.1);

    private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom - 0.1);

    private void ZoomReset_Click(object sender, RoutedEventArgs e) => SetZoom(1);

    private void SetZoom(double zoom)
    {
        _zoom = Math.Clamp(Math.Round(zoom, 2), 0.25, 3);
        WorkspaceScaleTransform.ScaleX = _zoom;
        WorkspaceScaleTransform.ScaleY = _zoom;
        UpdateWorkspaceCanvasSize();
    }

    private void CanvasScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateWorkspaceCanvasSize();
    }

    private void ShowPanelDimensionsCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        var showDimensions = ShowPanelDimensionsMenuItem.IsChecked;
        RenderWorkspace();
        UpdateStatus(showDimensions
            ? "Dimensioni pannelli visibili."
            : "Dimensioni pannelli nascoste.");
    }

    private void ShowPanelSerialNumbersCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        RenderWorkspace();
        UpdateStatus(ShowPanelSerialNumbersMenuItem.IsChecked
            ? "Serial Number visibili sui pannelli."
            : "Serial Number nascosti sui pannelli.");
    }

    private void DisplayOptions_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
        {
            return;
        }

        RenderWorkspace();
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(
            this,
            $"FV Cad - Versione {AppVersion.Current.ToString(3)}\n" +
            "Progettazione di layout fotovoltaici.\n\n" +
            "Data di rilascio: 04/12/2026\n" +
            "Sviluppata da Flavio Carchedi per conto di TecNow Srl.",
            "Informazioni su FV Cad",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void UserManual_Click(object sender, RoutedEventArgs e)
    {
        new UserManualWindow { Owner = this }.ShowDialog();
    }

    private void ReportIssue_Click(object sender, RoutedEventArgs e)
    {
        new ReportIssueWindow { Owner = this }.ShowDialog();
    }

    private void MpptCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingMpptCombo || MpptCombo.SelectedItem is not ComboBoxItem item)
        {
            return;
        }

        if (!int.TryParse(item.Tag?.ToString(), out var mppt))
        {
            _mpptSelectionIsNull = true;
            UpdateDeleteNetButton();
            UpdateStatus("Nessun MPPT selezionato.");
            return;
        }

        _mpptSelectionIsNull = false;
        _selectedMppt = mppt;
        UpdateDeleteNetButton();
        UpdateStatus($"MPPT {mppt} selezionato.");
    }

    private void RebuildMpptControls()
    {
        _updatingMpptCombo = true;
        MpptCombo.Items.Clear();
        MpptCombo.Items.Add(new ComboBoxItem { Content = "-", Tag = "" });

        for (var mppt = 1; mppt <= _project.MpptCount; mppt++)
        {
            MpptCombo.Items.Add(new ComboBoxItem { Content = $"MPPT {mppt}", Tag = mppt });
        }

        _selectedMppt = Math.Clamp(_selectedMppt, 1, _project.MpptCount);
        MpptCombo.SelectedIndex = _mpptSelectionIsNull ? 0 : _selectedMppt;
        _updatingMpptCombo = false;
        MpptCountBox.Text = _project.MpptCount.ToString(CultureInfo.CurrentCulture);
        UpdateDeleteNetButton();
    }

    private void UpdateDeleteNetButton()
    {
        var hasSelectedMppt = !_mpptSelectionIsNull;
        var hasNet = hasSelectedMppt && _project.Nets.Any(net => net.Mppt == _selectedMppt);
        NetModeButton.IsEnabled =
            _drawingMppt is not null || (_project.Panels.Count > 0 && hasSelectedMppt);
        NetModeButton.Content = _drawingMppt is not null
            ? "Termina net"
            : hasNet
                ? "Elimina net MPPT selezionato"
                : "Disegna net MPPT selezionato";
        UpdateSerialRecordingButton();
    }

    private InverterData ActiveInverter => _project.Inverters[_project.ActiveInverterIndex];

    private static InverterData CreateInverter(int sequence) =>
        new() { Name = $"Inverter {sequence}" };

    private void RebuildInverterTabs()
    {
        _updatingInverterTabs = true;
        InverterTabs.Items.Clear();
        for (var index = 0; index < _project.Inverters.Count; index++)
        {
            InverterTabs.Items.Add(new TabItem
            {
                Header = string.IsNullOrWhiteSpace(_project.Inverters[index].Name)
                    ? $"Inverter {index + 1}"
                    : _project.Inverters[index].Name,
                Tag = index
            });
        }

        _project.ActiveInverterIndex = Math.Clamp(
            _project.ActiveInverterIndex, 0, Math.Max(0, _project.Inverters.Count - 1));
        InverterTabs.SelectedIndex = _project.ActiveInverterIndex;
        _updatingInverterTabs = false;
    }

    private void InverterTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingInverterTabs ||
            e.Source != InverterTabs ||
            InverterTabs.SelectedItem is not TabItem { Tag: int selectedIndex } ||
            selectedIndex == _project.ActiveInverterIndex)
        {
            return;
        }

        var previousIndex = _project.ActiveInverterIndex;
        if (_drawingMppt is not null)
        {
            ShowError("Termina o annulla il disegno della net prima di cambiare inverter.");
            _updatingInverterTabs = true;
            InverterTabs.SelectedIndex = previousIndex;
            _updatingInverterTabs = false;
            return;
        }

        if (_serialRecording)
        {
            StopSerialRecording("Registrazione S/N interrotta per cambio inverter.");
        }

        if (!TryApplyInverterEditor(showErrors: true))
        {
            _updatingInverterTabs = true;
            InverterTabs.SelectedIndex = previousIndex;
            _updatingInverterTabs = false;
            return;
        }

        if (!TryApplyPendingPanelChanges())
        {
            _updatingInverterTabs = true;
            InverterTabs.SelectedIndex = previousIndex;
            _updatingInverterTabs = false;
            return;
        }

        _project.ActiveInverterIndex = selectedIndex;
        _selectedPanelIds.Clear();
        _selectedPanelId = null;
        _selectedMppt = 1;
        _mpptSelectionIsNull = true;
        RebuildMpptControls();
        UpdateInverterEditor();
        RowsBox.Text = _project.Rows.ToString(CultureInfo.CurrentCulture);
        ColumnsBox.Text = _project.Columns.ToString(CultureInfo.CurrentCulture);
        DefaultWidthBox.Text = _project.DefaultWidth.ToString("0.##", CultureInfo.CurrentCulture);
        DefaultHeightBox.Text = _project.DefaultHeight.ToString("0.##", CultureInfo.CurrentCulture);
        DefaultPowerBox.Text = _project.DefaultPower.ToString("0.##", CultureInfo.CurrentCulture);
        RenderWorkspace();
        UpdatePanelEditor();
        UpdatePanelCount();
        UpdateStatus($"Aperta la pagina {ActiveInverter.Name}.");
    }

    private void UpdateInverterEditor()
    {
        _updatingInverterEditor = true;
        var inverter = ActiveInverter;
        InverterNameBox.Text = inverter.Name;
        InverterBrandBox.Text = inverter.Brand;
        InverterModelBox.Text = inverter.Model;
        InverterPowerBox.Text = inverter.NominalPowerKw > 0
            ? inverter.NominalPowerKw.ToString("0.##", CultureInfo.CurrentCulture)
            : "";
        InverterSerialNumberBox.Text = inverter.SerialNumber;
        HasAccumuloCheck.IsChecked = inverter.HasAccumulo;
        _updatingInverterEditor = false;
        UpdateInverterEditorButtons();
    }

    private void InverterEditor_Changed(object sender, RoutedEventArgs e)
    {
        if (!_updatingInverterEditor)
        {
            UpdateInverterEditorButtons();
        }
    }

    private void UpdateInverterEditorButtons()
    {
        if (_project.Inverters.Count == 0)
        {
            ApplyInverterChangesButton.IsEnabled = false;
            BatteryDetailsButton.IsEnabled = false;
            return;
        }

        var inverter = ActiveInverter;
        var powerChanged = !TryParseNonNegative(InverterPowerBox.Text.Trim(), out var power) ||
                           power != inverter.NominalPowerKw;
        var hasChanges =
            InverterNameBox.Text.Trim() != inverter.Name ||
            InverterBrandBox.Text.Trim() != inverter.Brand ||
            InverterModelBox.Text.Trim() != inverter.Model ||
            powerChanged ||
            InverterSerialNumberBox.Text.Trim() != inverter.SerialNumber ||
            HasAccumuloCheck.IsChecked != inverter.HasAccumulo;
        ApplyInverterChangesButton.IsEnabled = hasChanges;
        BatteryDetailsButton.IsEnabled = HasAccumuloCheck.IsChecked == true;
    }

    private static bool TryParseNonNegative(string text, out double value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = 0;
            return true;
        }

        return double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) &&
               double.IsFinite(value) && value >= 0;
    }

    private bool TryApplyInverterEditor(bool showErrors)
    {
        var inverter = ActiveInverter;
        var name = InverterNameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            if (showErrors)
            {
                ShowError("Il nome dell’inverter è obbligatorio.");
                InverterNameBox.Focus();
            }

            return false;
        }

        if (!TryParseNonNegative(InverterPowerBox.Text.Trim(), out var nominalPower))
        {
            if (showErrors)
            {
                ShowError("La Potenza Nominale deve essere un numero valido pari o superiore a zero.");
                InverterPowerBox.Focus();
                InverterPowerBox.SelectAll();
            }

            return false;
        }

        if (!ReadDefaultDimensions(out var defaultWidth, out var defaultHeight, out var defaultPower) ||
            !int.TryParse(RowsBox.Text, out var rows) || rows is < 1 or > 100 ||
            !int.TryParse(ColumnsBox.Text, out var columns) || columns is < 1 or > 100)
        {
            if (showErrors)
            {
                ShowError("Controlla righe, colonne e dimensioni predefinite prima di cambiare pagina inverter.");
            }

            return false;
        }

        var brand = InverterBrandBox.Text.Trim();
        var model = InverterModelBox.Text.Trim();
        var serialNumber = InverterSerialNumberBox.Text.Trim();
        var hasAccumulo = HasAccumuloCheck.IsChecked == true;
        var hasChanges = inverter.Name != name ||
                         inverter.Brand != brand ||
                         inverter.Model != model ||
                         inverter.NominalPowerKw != nominalPower ||
                         inverter.SerialNumber != serialNumber ||
                         inverter.HasAccumulo != hasAccumulo ||
                         inverter.DefaultWidth != defaultWidth ||
                         inverter.DefaultHeight != defaultHeight ||
                         inverter.DefaultPower != defaultPower ||
                         inverter.Rows != rows ||
                         inverter.Columns != columns;
        if (!hasChanges)
        {
            UpdateInverterEditorButtons();
            return true;
        }

        RecordUndoSnapshot();
        inverter.Name = name;
        inverter.Brand = brand;
        inverter.Model = model;
        inverter.NominalPowerKw = nominalPower;
        inverter.SerialNumber = serialNumber;
        inverter.HasAccumulo = hasAccumulo;
        inverter.DefaultWidth = defaultWidth;
        inverter.DefaultHeight = defaultHeight;
        inverter.DefaultPower = defaultPower;
        inverter.Rows = rows;
        inverter.Columns = columns;

        if (InverterTabs.SelectedItem is TabItem selectedTab)
        {
            selectedTab.Header = name;
        }

        UpdateInverterEditorButtons();
        UpdateStatus($"Dati di {name} aggiornati.");
        return true;
    }

    private static bool HasBatteryDetails(BatteryModuleData battery) =>
        !string.IsNullOrWhiteSpace(battery.Brand) ||
        !string.IsNullOrWhiteSpace(battery.Model) ||
        battery.PowerKw != 0 ||
        !string.IsNullOrWhiteSpace(battery.SerialNumber);

    private static bool HasBmsDetails(BmsData bms) =>
        !string.IsNullOrWhiteSpace(bms.Brand) ||
        !string.IsNullOrWhiteSpace(bms.Model) ||
        !string.IsNullOrWhiteSpace(bms.SerialNumber) ||
        bms.Batteries.Any(HasBatteryDetails);

    private void ApplyInverterChanges_Click(object sender, RoutedEventArgs e)
    {
        TryApplyInverterEditor(showErrors: true);
    }

    private void BatteryDetailsButton_Click(object sender, RoutedEventArgs e)
    {
        if (!TryApplyInverterEditor(showErrors: true))
        {
            return;
        }

        var inverter = ActiveInverter;
        if (!inverter.HasAccumulo)
        {
            UpdateInverterEditorButtons();
            return;
        }

        var dialog = new BatteryDetailsWindow(inverter.BmsList, inverter.BatteriesWithoutBms)
        {
            Owner = this
        };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        RecordUndoSnapshot();
        inverter.BmsList = dialog.BmsList;
        inverter.BatteriesWithoutBms = dialog.BatteriesWithoutBms;
        UpdateStatus($"Dettagli accumulo di {inverter.Name} salvati.");
    }

    private void ApplyMpptCount_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(MpptCountBox.Text, out var count) || count is < 1 or > 128)
        {
            ShowError("Inserisci un numero di MPPT compreso tra 1 e 128.");
            return;
        }

        var affectedPanels = _project.Panels.Where(panel => panel.Mppt > count).ToList();
        var affectedNets = _project.Nets.Where(net => net.Mppt > count).ToList();
        if ((affectedPanels.Count > 0 || affectedNets.Count > 0) &&
            MessageBox.Show(
                $"Riducendo il numero di MPPT, {affectedPanels.Count} pannelli perderanno l’assegnazione e {affectedNets.Count} net verranno eliminate. Continuare?",
                "Conferma modifica MPPT",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            MpptCountBox.Text = _project.MpptCount.ToString(CultureInfo.CurrentCulture);
            return;
        }

        if (count == _project.MpptCount)
        {
            UpdateStatus($"Il progetto è già configurato per {count} MPPT.");
            return;
        }

        RecordUndoSnapshot();
        foreach (var panel in affectedPanels)
        {
            panel.Mppt = null;
        }

        _project.Nets.RemoveAll(net => net.Mppt > count);
        _project.MpptCount = count;
        _selectedMppt = Math.Min(_selectedMppt, count);
        RebuildMpptControls();
        RenderWorkspace();
        UpdatePanelEditor();
        UpdateStatus($"Configurati {count} MPPT.");
    }

    private void AddGrid_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(ColumnsBox.Text, out var columns) || columns is < 1 or > 100 ||
            !int.TryParse(RowsBox.Text, out var rows) || rows is < 1 or > 100)
        {
            ShowError("Inserisci righe e colonne comprese tra 1 e 100.");
            return;
        }

        if ((long)columns * rows + _project.Panels.Count > 2000)
        {
            ShowError("Il progetto può contenere al massimo 2000 pannelli.");
            return;
        }

        if (!ReadDefaultDimensions(out var width, out var height, out var power))
        {
            return;
        }

        var origin = GetNextPanelRowOrigin(36);
        RecordUndoSnapshot();
        _project.Rows = rows;
        _project.Columns = columns;
        _project.DefaultWidth = width;
        _project.DefaultHeight = height;
        _project.DefaultPower = power;

        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                _project.Panels.Add(CreatePanel(
                    origin.X + column * (width + 24),
                    origin.Y + row * (height + 24),
                    width,
                    height,
                    power));
            }
        }

        RenderWorkspace();
        UpdatePanelCount();
        UpdateStatus($"Aggiunta griglia di {columns} colonne per {rows} righe.");
    }

    private void AddPanel_Click(object sender, RoutedEventArgs e)
    {
        if (_project.Panels.Count >= 2000)
        {
            ShowError("Il progetto può contenere al massimo 2000 pannelli.");
            return;
        }

        if (!ReadDefaultDimensions(out var width, out var height, out var power))
        {
            return;
        }

        var origin = GetNextPanelRowOrigin(28);
        var panel = CreatePanel(origin.X, origin.Y, width, height, power);
        RecordUndoSnapshot();
        _project.Panels.Add(panel);
        _project.DefaultWidth = width;
        _project.DefaultHeight = height;
        _project.DefaultPower = power;
        SelectPanel(panel);
        RenderWorkspace();
        UpdatePanelCount();
        UpdateStatus($"Aggiunto {GetPanelDescription(panel)}.");
    }

    private Point GetNextPanelRowOrigin(double verticalSpacing)
    {
        if (_project.Panels.Count == 0)
        {
            return new Point(40, 40);
        }

        return new Point(
            _project.Panels.Min(panel => panel.X),
            _project.Panels.Max(panel => panel.Y + panel.Height) + verticalSpacing);
    }

    private PanelData CreatePanel(double x, double y, double width, double height, double power)
    {
        return new PanelData
        {
            X = x,
            Y = y,
            Width = width,
            Height = height,
            Power = power
        };
    }

    private bool ReadDefaultDimensions(out double width, out double height, out double power)
    {
        width = 0;
        height = 0;
        power = 0;
        if (!TryReadPositive(DefaultWidthBox.Text, out width) ||
            !TryReadPositive(DefaultHeightBox.Text, out height) ||
            !double.TryParse(DefaultPowerBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out power) ||
            !double.IsFinite(power) || power < 0)
        {
            ShowError("Inserisci larghezza e altezza maggiori di zero e una potenza pari o superiore a zero.");
            return false;
        }

        return true;
    }

    private void NetModeButton_Click(object sender, RoutedEventArgs e)
    {
        if (_drawingMppt is not null)
        {
            FinishNet();
            return;
        }

        if (_mpptSelectionIsNull)
        {
            UpdateStatus("Seleziona un MPPT prima di disegnare una net.");
            return;
        }

        if (_project.Nets.Any(net => net.Mppt == _selectedMppt))
        {
            DeleteNet_Click(sender, e);
            return;
        }

        if (_serialRecording)
        {
            ShowError("Interrompi la registrazione S/N prima di iniziare una net.");
            return;
        }

        RecordUndoSnapshot();
        _drawingMppt = _selectedMppt;
        _drawingPanelIds.Clear();
        NetHint.Text = $"Net MPPT {_drawingMppt}: clicca i pannelli in sequenza. Doppio clic sul pannello finale per terminare.";
        UpdateDeleteNetButton();
        UpdateStatus($"Disegno net per MPPT {_drawingMppt}: seleziona almeno due pannelli.");
    }

    private void FinishNet()
    {
        if (_drawingMppt is null)
        {
            return;
        }

        if (_drawingPanelIds.Count < 2)
        {
            CancelNetDrawing();
            RenderWorkspace();
            UpdatePanelEditor();
            ShowError("Disegno net terminato senza salvare: una net deve collegare almeno due pannelli.");
            return;
        }

        if (_drawingPanelIds.Any(id =>
            {
                var panel = _project.Panels.FirstOrDefault(item => item.Id == id);
                return panel is null || panel.Mppt != _drawingMppt;
            }))
        {
            ShowError("La net contiene pannelli mancanti o assegnati a un MPPT diverso.");
            CancelNetDrawing();
            RenderWorkspace();
            return;
        }

        RecordUndoSnapshot();
        _project.Nets.Add(new NetData
        {
            Mppt = _drawingMppt.Value,
            PanelIds = [.. _drawingPanelIds]
        });

        var completedMppt = _drawingMppt.Value;
        CancelNetDrawing();
        RenderWorkspace();
        UpdatePanelEditor();
        UpdateStatus($"Net MPPT {completedMppt} salvata con {_project.Nets.Last(net => net.Mppt == completedMppt).PanelIds.Count} pannelli.");
        UpdateDeleteNetButton();
    }

    private void DeleteNet_Click(object sender, RoutedEventArgs e)
    {
        if (_mpptSelectionIsNull)
        {
            UpdateStatus("Seleziona un MPPT prima di eliminare una net.");
            return;
        }

        var net = _project.Nets.FirstOrDefault(item => item.Mppt == _selectedMppt);
        if (net is null)
        {
            UpdateStatus($"MPPT {_selectedMppt} non ha una net da eliminare.");
            return;
        }

        RecordUndoSnapshot();
        foreach (var panel in _project.Panels.Where(panel => net.PanelIds.Contains(panel.Id)))
        {
            panel.Mppt = null;
        }

        _project.Nets.Remove(net);
        RenderWorkspace();
        UpdatePanelEditor();
        UpdateDeleteNetButton();
        UpdateStatus($"Eliminata la net di MPPT {_selectedMppt} e azzerata l’assegnazione MPPT dei pannelli collegati.");
    }

    private void PanelEditor_Changed(object sender, RoutedEventArgs e)
    {
        if (!_updatingPanelEditor)
        {
            UpdateApplyPanelButton();
        }
    }

    private void UpdateApplyPanelButton()
    {
        var selectedPanels = GetSelectedPanels();
        ApplyPanelChangesButton.IsEnabled =
            selectedPanels.Count > 0 && HasUnsavedPanelChanges(selectedPanels);
    }

    private List<PanelData> GetSelectedPanels() =>
        _project.Panels.Where(panel => _selectedPanelIds.Contains(panel.Id)).ToList();

    private static string GetCommonSelectionText(
        IReadOnlyList<PanelData> panels,
        Func<PanelData, string?> getValue)
    {
        if (panels.Count == 0)
        {
            return "";
        }

        var commonValue = getValue(panels[0]);
        return panels.Skip(1).All(panel => getValue(panel) == commonValue)
            ? commonValue ?? ""
            : "-";
    }

    private bool HasUnsavedPanelChanges(IReadOnlyList<PanelData> panels)
    {
        var widthChanged = PanelWidthBox.Text != GetCommonSelectionText(
            panels, panel => panel.Width.ToString("0.##", CultureInfo.CurrentCulture));
        if (widthChanged &&
            (!TryReadPositive(PanelWidthBox.Text, out var width) ||
             panels.Any(panel => panel.Width != width)))
        {
            return true;
        }

        var heightChanged = PanelHeightBox.Text != GetCommonSelectionText(
            panels, panel => panel.Height.ToString("0.##", CultureInfo.CurrentCulture));
        if (heightChanged &&
            (!TryReadPositive(PanelHeightBox.Text, out var height) ||
             panels.Any(panel => panel.Height != height)))
        {
            return true;
        }

        var powerChanged = PanelPowerBox.Text != GetCommonSelectionText(
            panels, panel => panel.Power.ToString("0.##", CultureInfo.CurrentCulture));
        if (powerChanged &&
            (!double.TryParse(PanelPowerBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var power) ||
             !double.IsFinite(power) || power < 0 ||
             panels.Any(panel => panel.Power != power)))
        {
            return true;
        }

        var serialNumber = PanelSerialNumberBox.Text.Trim();
        var commonSerialNumber = GetCommonSelectionText(panels, panel => panel.SerialNumber);
        return serialNumber != commonSerialNumber &&
               panels.Any(panel => panel.SerialNumber != serialNumber);
    }

    private void CancelNetDrawing()
    {
        _drawingMppt = null;
        _drawingPanelIds.Clear();
        NetHint.Text = "Seleziona l’MPPT e avvia il disegno.";
        UpdateDeleteNetButton();
    }

    private void ApplyPanelChanges_Click(object sender, RoutedEventArgs e)
    {
        var selectedPanels = GetSelectedPanels();
        if (selectedPanels.Count == 0)
        {
            ShowError("Seleziona un pannello da modificare.");
            return;
        }

        var widthChanged = PanelWidthBox.Text != GetCommonSelectionText(
            selectedPanels, panel => panel.Width.ToString("0.##", CultureInfo.CurrentCulture));
        var heightChanged = PanelHeightBox.Text != GetCommonSelectionText(
            selectedPanels, panel => panel.Height.ToString("0.##", CultureInfo.CurrentCulture));
        var powerChanged = PanelPowerBox.Text != GetCommonSelectionText(
            selectedPanels, panel => panel.Power.ToString("0.##", CultureInfo.CurrentCulture));
        var serialNumber = PanelSerialNumberBox.Text.Trim();
        var serialNumberChanged = serialNumber != GetCommonSelectionText(
            selectedPanels, panel => panel.SerialNumber);

        double width = 0;
        double height = 0;
        double power = 0;
        if ((widthChanged && !TryReadPositive(PanelWidthBox.Text, out width)) ||
            (heightChanged && !TryReadPositive(PanelHeightBox.Text, out height)) ||
            (powerChanged &&
             (!double.TryParse(PanelPowerBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out power) ||
              !double.IsFinite(power) || power < 0)))
        {
            ShowError("Dimensioni e potenza devono essere numeri validi; le dimensioni devono essere maggiori di zero.");
            return;
        }

        var hasChanges = selectedPanels.Any(panel =>
            (widthChanged && panel.Width != width) ||
            (heightChanged && panel.Height != height) ||
            (powerChanged && panel.Power != power) ||
            (serialNumberChanged && panel.SerialNumber != serialNumber));
        if (hasChanges)
        {
            RecordUndoSnapshot();
        }

        foreach (var panel in selectedPanels)
        {
            if (widthChanged)
            {
                panel.Width = width;
            }

            if (heightChanged)
            {
                panel.Height = height;
            }

            if (powerChanged)
            {
                panel.Power = power;
            }

            if (serialNumberChanged)
            {
                panel.SerialNumber = serialNumber;
            }
        }

        RenderWorkspace();
        UpdatePanelEditor();
        UpdatePanelCount();
        UpdateStatus(selectedPanels.Count == 1
            ? $"Modifiche applicate a {GetPanelDescription(selectedPanels[0])}."
            : $"Modifiche applicate a {selectedPanels.Count} pannelli selezionati.");
    }

    private bool TryApplyPendingPanelChanges()
    {
        if (!ApplyPanelChangesButton.IsEnabled)
        {
            return true;
        }

        ApplyPanelChanges_Click(this, new RoutedEventArgs());
        return !ApplyPanelChangesButton.IsEnabled;
    }

    private void DeleteSelection_Click(object sender, RoutedEventArgs e)
    {
        var selectedPanels = GetSelectedPanels();
        if (selectedPanels.Count == 0)
        {
            return;
        }

        var selectedIds = selectedPanels.Select(panel => panel.Id).ToHashSet();
        RecordUndoSnapshot();
        _project.Panels.RemoveAll(panel => selectedIds.Contains(panel.Id));
        foreach (var id in selectedIds)
        {
            RemovePanelFromNets(id);
        }

        _selectedPanelIds.Clear();
        _selectedPanelId = null;
        RenderWorkspace();
        UpdatePanelCount();
        UpdatePanelEditor();
        UpdateStatus(selectedPanels.Count == 1
            ? $"Eliminato il pannello {selectedPanels[0].Label}."
            : $"Eliminati {selectedPanels.Count} pannelli selezionati.");
    }

    private void RemovePanelFromNets(string panelId)
    {
        _drawingPanelIds.RemoveAll(id => id == panelId);
        foreach (var net in _project.Nets)
        {
            net.PanelIds.RemoveAll(id => id == panelId);
        }

        _project.Nets.RemoveAll(net => net.PanelIds.Count < 2);
        UpdateDeleteNetButton();
    }

    private void RenderWorkspace()
    {
        RefreshPanelLabels();
        WorkspaceCanvas.Children.Clear();
        foreach (var net in _project.Nets)
        {
            DrawNet(net.Mppt, net.PanelIds);
        }

        if (_drawingMppt is not null)
        {
            DrawNet(_drawingMppt.Value, _drawingPanelIds);
        }

        foreach (var panel in _project.Panels)
        {
            var border = CreatePanelVisual(panel);
            WorkspaceCanvas.Children.Add(border);
            Canvas.SetLeft(border, panel.X);
            Canvas.SetTop(border, panel.Y);
        }

        UpdateWorkspaceCanvasSize();
    }

    private void UpdateWorkspaceCanvasSize(bool allowShrink = true)
    {
        var viewportWidth = GetLogicalViewportSize(CanvasScroll.ViewportWidth, CanvasScroll.ActualWidth);
        var viewportHeight = GetLogicalViewportSize(CanvasScroll.ViewportHeight, CanvasScroll.ActualHeight);
        var requiredWidth = _project.Panels.Count == 0
            ? 0
            : _project.Panels.Max(panel => panel.X + panel.Width) + 120;
        var requiredHeight = _project.Panels.Count == 0
            ? 0
            : _project.Panels.Max(panel => panel.Y + panel.Height) + 120;
        var width = Math.Max(viewportWidth, requiredWidth);
        var height = Math.Max(viewportHeight, requiredHeight);
        if (!allowShrink)
        {
            width = Math.Max(width, WorkspaceCanvas.Width);
            height = Math.Max(height, WorkspaceCanvas.Height);
        }

        WorkspaceCanvas.Width = width;
        WorkspaceCanvas.Height = height;
    }

    private double GetLogicalViewportSize(double viewportSize, double actualSize)
    {
        var availableSize = double.IsFinite(viewportSize) && viewportSize > 0
            ? viewportSize
            : actualSize;
        if (!double.IsFinite(availableSize) || availableSize <= 0)
        {
            availableSize = 800 * _zoom;
        }

        return availableSize / _zoom;
    }

    private Border CreatePanelVisual(PanelData panel)
    {
        var isSelected = _selectedPanelIds.Contains(panel.Id);
        var border = new Border
        {
            Width = panel.Width,
            Height = panel.Height,
            Background = new SolidColorBrush(Color.FromRgb(85, 85, 85)),
            BorderBrush = isSelected ? Brushes.LimeGreen : new SolidColorBrush(Color.FromRgb(111, 151, 190)),
            BorderThickness = new Thickness(isSelected ? 2 : 1),
            Tag = panel.Id,
            Cursor = _drawingMppt is null ? Cursors.SizeAll : Cursors.Hand,
            Child = BuildPanelContent(panel)
        };

        border.MouseLeftButtonDown += Panel_MouseLeftButtonDown;
        border.MouseMove += Panel_MouseMove;
        border.MouseLeftButtonUp += Panel_MouseLeftButtonUp;
        border.MouseRightButtonDown += Panel_MouseRightButtonDown;
        return border;
    }

    private UIElement BuildPanelContent(PanelData panel)
    {
        var contentGrid = new Grid();
        if (panel.Mppt is int assignedMppt)
        {
            var tint = GetMpptColor(assignedMppt).Clone();
            tint.Opacity = 0.3;
            contentGrid.Background = tint;
        }

        contentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        contentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var stack = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        Grid.SetRow(stack, 1);
        contentGrid.Children.Add(stack);

        if (ShowPanelLabelMenuItem.IsChecked)
        {
            stack.Children.Add(CreatePanelValue(
                string.IsNullOrWhiteSpace(panel.Label) ? "-" : panel.Label));
        }

        if (ShowMpptNumberMenuItem.IsChecked)
        {
            stack.Children.Add(CreatePanelValue(panel.Mppt is int mppt ? $"MPPT: {mppt}" : "MPPT: -"));
        }

        var panelNumber = GetPanelNumber(panel);
        if (ShowPanelNumberMenuItem.IsChecked)
        {
            stack.Children.Add(CreatePanelValue(panelNumber is int number ? $"PANNELLO: {number}" : "PANNELLO: -"));
        }

        if (GetPanelNetPosition(panel) is { } netPosition)
        {
            var marker = netPosition.IsStart && netPosition.IsEnd
                ? "START / STOP"
                : netPosition.IsStart
                    ? "START"
                    : netPosition.IsEnd
                        ? "STOP"
                        : null;
            if (marker is not null)
            {
                var markerText = new TextBlock
                {
                    Text = marker,
                    FontSize = 11,
                    FontWeight = FontWeights.Bold,
                    TextAlignment = TextAlignment.Center,
                    Foreground = Brushes.White,
                    Margin = new Thickness(0, 0, 0, 4)
                };
                Grid.SetRow(markerText, 0);
                contentGrid.Children.Add(markerText);
            }
        }

        if (ShowPanelSerialNumbersMenuItem.IsChecked &&
            !string.IsNullOrWhiteSpace(panel.SerialNumber))
        {
            stack.Children.Add(CreatePanelValue($"S/N: {panel.SerialNumber}"));
        }

        if (ShowPanelPowerMenuItem.IsChecked && panel.Power > 0)
        {
            stack.Children.Add(CreatePanelValue($"{panel.Power:0.##} W"));
        }

        if (ShowPanelDimensionsMenuItem.IsChecked)
        {
            stack.Children.Add(CreatePanelValue($"LARGHEZZA: {panel.Width:0.##}"));
            stack.Children.Add(CreatePanelValue($"ALTEZZA: {panel.Height:0.##}"));
        }

        return contentGrid;
    }

    private static TextBlock CreatePanelValue(string text) => new()
    {
        Text = text,
        FontSize = 12,
        TextAlignment = TextAlignment.Center,
        Foreground = Brushes.White,
        Margin = new Thickness(0, 1, 0, 1)
    };

    private void DrawNet(int mppt, IReadOnlyList<string> panelIds)
    {
        var panels = panelIds
            .Select(id => _project.Panels.FirstOrDefault(panel => panel.Id == id))
            .Where(panel => panel is not null)
            .Cast<PanelData>()
            .ToList();
        if (panels.Count < 2)
        {
            return;
        }

        for (var index = 0; index < panels.Count - 1; index++)
        {
            var first = panels[index];
            var second = panels[index + 1];
            var firstCenter = GetPanelCenter(first);
            var secondCenter = GetPanelCenter(second);
            var horizontal = Math.Abs(secondCenter.X - firstCenter.X) >= Math.Abs(secondCenter.Y - firstCenter.Y);
            var start = GetPanelEdge(first, secondCenter);
            var end = GetPanelEdge(second, firstCenter);
            var points = new PointCollection { start };

            if (horizontal)
            {
                var middleX = (start.X + end.X) / 2;
                points.Add(new Point(middleX, start.Y));
                points.Add(new Point(middleX, end.Y));
            }
            else
            {
                var middleY = (start.Y + end.Y) / 2;
                points.Add(new Point(start.X, middleY));
                points.Add(new Point(end.X, middleY));
            }

            points.Add(end);
            WorkspaceCanvas.Children.Add(new Polyline
            {
                Points = points,
                Stroke = GetMpptColor(mppt),
                StrokeThickness = 3,
                StrokeLineJoin = PenLineJoin.Round,
                IsHitTestVisible = false
            });
            DrawDirectionArrow(points, GetMpptColor(mppt));
        }
    }

    private void DrawDirectionArrow(PointCollection route, Brush color)
    {
        var totalLength = 0d;
        for (var index = 1; index < route.Count; index++)
        {
            totalLength += (route[index] - route[index - 1]).Length;
        }

        if (totalLength < 1)
        {
            return;
        }

        var targetLength = totalLength / 2;
        for (var index = 1; index < route.Count; index++)
        {
            var start = route[index - 1];
            var end = route[index];
            var vector = end - start;
            var segmentLength = vector.Length;
            if (segmentLength < 1)
            {
                continue;
            }

            if (targetLength <= segmentLength)
            {
                vector.Normalize();
                var tip = start + vector * targetLength;
                var baseCenter = tip - vector * 12;
                var perpendicular = new Vector(-vector.Y, vector.X) * 5;
                WorkspaceCanvas.Children.Add(new Polygon
                {
                    Points = new PointCollection
                    {
                        tip,
                        baseCenter + perpendicular,
                        baseCenter - perpendicular
                    },
                    Fill = color,
                    IsHitTestVisible = false
                });
                return;
            }

            targetLength -= segmentLength;
        }
    }

    private static Point GetPanelCenter(PanelData panel)
    {
        return new Point(panel.X + panel.Width / 2, panel.Y + panel.Height / 2);
    }

    private static Point GetPanelEdge(PanelData panel, Point toward)
    {
        var center = GetPanelCenter(panel);
        var dx = toward.X - center.X;
        var dy = toward.Y - center.Y;

        if (Math.Abs(dx) >= Math.Abs(dy))
        {
            return new Point(center.X + Math.Sign(dx) * panel.Width / 2, center.Y);
        }

        return new Point(center.X, center.Y + Math.Sign(dy) * panel.Height / 2);
    }

    private void Panel_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border border || border.Tag is not string panelId)
        {
            return;
        }

        var panel = _project.Panels.FirstOrDefault(item => item.Id == panelId);
        if (panel is null)
        {
            return;
        }

        if (_drawingMppt is int mppt)
        {
            var isNewInNet = !_drawingPanelIds.Contains(panel.Id);
            var changesAssignment = panel.Mppt != mppt;
            if (isNewInNet || changesAssignment)
            {
                RecordUndoSnapshot();
            }

            if (panel.Mppt != mppt)
            {
                RemovePanelFromNets(panel.Id);
                panel.Mppt = mppt;
            }

            if (!_drawingPanelIds.Contains(panel.Id))
            {
                _drawingPanelIds.Add(panel.Id);
            }

            SetPanelSelection([panel.Id]);
            UpdatePanelEditor();
            RenderWorkspace();
            UpdatePanelCount();
            UpdateStatus($"{GetPanelDescription(panel)} aggiunto alla net MPPT {mppt}.");
            if (e.ClickCount >= 2)
            {
                FinishNet();
            }

            e.Handled = true;
            return;
        }

        if (_serialRecording)
        {
            var currentTarget = _serialRecordingPanelId is null
                ? null
                : _project.Panels.FirstOrDefault(item => item.Id == _serialRecordingPanelId);
            if (currentTarget is not null &&
                currentTarget.Id != panel.Id &&
                PanelSerialNumberBox.Text.Trim() != currentTarget.SerialNumber)
            {
                UpdateStatus("Premi Invio per salvare il S/N corrente prima di selezionare un altro pannello.");
                PanelSerialNumberBox.Focus();
                e.Handled = true;
                return;
            }

            BeginSerialInput(panel);
            e.Handled = true;
            return;
        }

        var ctrlPressed = Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl);
        if (ctrlPressed)
        {
            TogglePanelSelection(panel);
            e.Handled = true;
            return;
        }

        if (!_selectedPanelIds.Contains(panel.Id))
        {
            SetPanelSelection([panel.Id]);
        }

        _draggedPanel = panel;
        _dragStartPointer = e.GetPosition(WorkspaceCanvas);
        _dragStartPositions.Clear();
        _dragUndoRecorded = false;
        IEnumerable<PanelData> panelsToMove = _selectedPanelIds.Count > 1 && _selectedPanelIds.Contains(panel.Id)
            ? _project.Panels.Where(item => _selectedPanelIds.Contains(item.Id))
            : [panel];
        foreach (var item in panelsToMove)
        {
            _dragStartPositions[item.Id] = new Point(item.X, item.Y);
        }

        border.CaptureMouse();
        e.Handled = true;
    }

    private void Panel_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Border border || border.Tag is not string panelId)
        {
            return;
        }

        if (_drawingMppt is not int drawingMppt)
        {
            UpdateStatus("Per modificare una net con il tasto destro, avvia prima il disegno della net.");
            e.Handled = true;
            return;
        }

        var drawingIndex = _drawingPanelIds.IndexOf(panelId);
        if (drawingIndex >= 0)
        {
            RecordUndoSnapshot();
            var removedPanelIds = _drawingPanelIds
                .Skip(drawingIndex)
                .ToHashSet();
            _drawingPanelIds.RemoveRange(drawingIndex, _drawingPanelIds.Count - drawingIndex);
            foreach (var panel in _project.Panels.Where(item => removedPanelIds.Contains(item.Id)))
            {
                panel.Mppt = null;
            }

            SetPanelSelection([panelId]);
            UpdatePanelEditor();
            RenderWorkspace();
            UpdateStatus($"Net in disegno MPPT {drawingMppt}: rimossi i collegamenti e l’assegnazione MPPT del pannello selezionato e dei successivi.");
            e.Handled = true;
            return;
        }

        UpdateStatus($"Il pannello non appartiene alla net in disegno MPPT {drawingMppt}.");
        e.Handled = true;
    }

    private void Panel_MouseMove(object sender, MouseEventArgs e)
    {
        if (_draggedPanel is null || sender is not Border border || !border.IsMouseCaptured)
        {
            return;
        }

        var position = e.GetPosition(WorkspaceCanvas);
        var deltaX = position.X - _dragStartPointer.X;
        var deltaY = position.Y - _dragStartPointer.Y;

        if (_dragStartPositions.Count > 0)
        {
            deltaX = Math.Max(deltaX, -_dragStartPositions.Values.Min(point => point.X));
            deltaY = Math.Max(deltaY, -_dragStartPositions.Values.Min(point => point.Y));
        }

        var hasPositionChange = _dragStartPositions.Any(item =>
        {
            var panel = _project.Panels.FirstOrDefault(candidate => candidate.Id == item.Key);
            return panel is not null &&
                   (panel.X != item.Value.X + deltaX || panel.Y != item.Value.Y + deltaY);
        });
        if (hasPositionChange && !_dragUndoRecorded)
        {
            RecordUndoSnapshot();
            _dragUndoRecorded = true;
        }

        foreach (var (id, start) in _dragStartPositions)
        {
            var panel = _project.Panels.FirstOrDefault(item => item.Id == id);
            if (panel is null)
            {
                continue;
            }

            panel.X = start.X + deltaX;
            panel.Y = start.Y + deltaY;
            var visual = WorkspaceCanvas.Children.OfType<Border>().FirstOrDefault(item => item.Tag as string == id);
            if (visual is not null)
            {
                Canvas.SetLeft(visual, panel.X);
                Canvas.SetTop(visual, panel.Y);
            }

        }

        UpdateWorkspaceCanvasSize(allowShrink: false);
    }

    private void Panel_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is Border border && border.IsMouseCaptured)
        {
            border.ReleaseMouseCapture();
        }

        if (_draggedPanel is not null)
        {
            UpdateStatus(_dragStartPositions.Count > 1
                ? $"Spostati {_dragStartPositions.Count} pannelli in blocco."
                : $"Spostato {_draggedPanel.Label} in X={_draggedPanel.X:0.##}, Y={_draggedPanel.Y:0.##}.");
        }

        _draggedPanel = null;
        _dragStartPositions.Clear();
        RenderWorkspace();
        UpdatePanelEditor();
        e.Handled = true;
    }

    private void WorkspaceCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == WorkspaceCanvas && _drawingMppt is null)
        {
            _isMarqueeSelecting = true;
            _marqueeStart = e.GetPosition(WorkspaceCanvas);
            var ctrlPressed = Keyboard.IsKeyDown(Key.LeftCtrl) || Keyboard.IsKeyDown(Key.RightCtrl);
            _marqueeBaseSelection = ctrlPressed ? [.. _selectedPanelIds] : [];
            _selectionRectangle = new Rectangle
            {
                Stroke = Brushes.DodgerBlue,
                StrokeThickness = 1,
                Fill = new SolidColorBrush(Color.FromArgb(45, 30, 144, 255)),
                IsHitTestVisible = false
            };
            WorkspaceCanvas.Children.Add(_selectionRectangle);
            Canvas.SetLeft(_selectionRectangle, _marqueeStart.X);
            Canvas.SetTop(_selectionRectangle, _marqueeStart.Y);
            WorkspaceCanvas.CaptureMouse();
            e.Handled = true;
        }
    }

    private void WorkspaceCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_isMarqueeSelecting || _selectionRectangle is null)
        {
            return;
        }

        var current = e.GetPosition(WorkspaceCanvas);
        var rect = MakeRect(_marqueeStart, current);
        Canvas.SetLeft(_selectionRectangle, rect.Left);
        Canvas.SetTop(_selectionRectangle, rect.Top);
        _selectionRectangle.Width = rect.Width;
        _selectionRectangle.Height = rect.Height;
    }

    private void WorkspaceCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isMarqueeSelecting)
        {
            return;
        }

        var current = e.GetPosition(WorkspaceCanvas);
        var selectionBounds = MakeRect(_marqueeStart, current);
        if (_selectionRectangle is not null)
        {
            WorkspaceCanvas.Children.Remove(_selectionRectangle);
            _selectionRectangle = null;
        }

        if (WorkspaceCanvas.IsMouseCaptured)
        {
            WorkspaceCanvas.ReleaseMouseCapture();
        }

        _isMarqueeSelecting = false;
        var selectedIds = new HashSet<string>(_marqueeBaseSelection);
        foreach (var panel in _project.Panels)
        {
            var panelBounds = new Rect(panel.X, panel.Y, panel.Width, panel.Height);
            if (selectionBounds.IntersectsWith(panelBounds))
            {
                selectedIds.Add(panel.Id);
            }
        }

        SetPanelSelection(selectedIds);
        UpdateStatus(selectedIds.Count > 0
            ? $"Selezionati {selectedIds.Count} pannelli."
            : "Selezione pannelli annullata.");
        e.Handled = true;
    }

    private void SelectPanel(PanelData panel)
    {
        SetPanelSelection([panel.Id]);
        UpdateStatus($"Selezionato {GetPanelDescription(panel)}.");
    }

    private void TogglePanelSelection(PanelData panel)
    {
        if (!_selectedPanelIds.Add(panel.Id))
        {
            _selectedPanelIds.Remove(panel.Id);
        }

        UpdateSelectionUi();
        UpdatePanelSelectionVisuals();
        UpdateStatus($"Selezionati {_selectedPanelIds.Count} pannelli.");
    }

    private void SetPanelSelection(IEnumerable<string> panelIds)
    {
        _selectedPanelIds.Clear();
        foreach (var id in panelIds)
        {
            if (_project.Panels.Any(panel => panel.Id == id))
            {
                _selectedPanelIds.Add(id);
            }
        }

        _selectedPanelId = _selectedPanelIds.Count == 1 ? _selectedPanelIds.Single() : null;
        UpdateSelectionUi();
        UpdatePanelSelectionVisuals();
    }

    private void UpdateSelectionUi()
    {
        _selectedPanelId = _selectedPanelIds.Count == 1 ? _selectedPanelIds.Single() : null;
        if (_selectedPanelId is not null && GetSelectedPanel() is { } selectedPanel)
        {
            _updatingMpptCombo = true;
            if (selectedPanel.Mppt is int mppt)
            {
                _mpptSelectionIsNull = false;
                _selectedMppt = mppt;
                MpptCombo.SelectedIndex = mppt;
            }
            else
            {
                _mpptSelectionIsNull = true;
                MpptCombo.SelectedIndex = 0;
            }

            _updatingMpptCombo = false;
            UpdateDeleteNetButton();
        }

        UpdatePanelEditor();
    }

    private void UpdatePanelSelectionVisuals()
    {
        foreach (var border in WorkspaceCanvas.Children.OfType<Border>())
        {
            var selected = border.Tag is string id && _selectedPanelIds.Contains(id);
            border.BorderBrush = selected ? Brushes.LimeGreen : new SolidColorBrush(Color.FromRgb(111, 151, 190));
            border.BorderThickness = new Thickness(selected ? 2 : 1);
        }
    }

    private static Rect MakeRect(Point first, Point second) =>
        new(Math.Min(first.X, second.X), Math.Min(first.Y, second.Y),
            Math.Abs(second.X - first.X), Math.Abs(second.Y - first.Y));

    private void UpdatePanelEditor()
    {
        _updatingPanelEditor = true;
        var selectedPanels = GetSelectedPanels();
        var hasSelection = selectedPanels.Count > 0;
        DeleteSelectionButton.IsEnabled = hasSelection;
        PanelLabelBox.IsEnabled = hasSelection;
        PanelWidthBox.IsEnabled = hasSelection;
        PanelHeightBox.IsEnabled = hasSelection;
        PanelPowerBox.IsEnabled = hasSelection;
        PanelSerialNumberBox.IsEnabled = hasSelection;

        if (selectedPanels.Count == 0)
        {
            SelectedPanelTitle.Text = "Nessun pannello selezionato";
            PanelLabelBox.Text = "";
            PanelWidthBox.Text = "";
            PanelHeightBox.Text = "";
            PanelPowerBox.Text = "";
            PanelSerialNumberBox.Text = "";
            _updatingPanelEditor = false;
            UpdateApplyPanelButton();
            return;
        }

        if (selectedPanels.Count == 1)
        {
            var panel = selectedPanels[0];
            var panelNumber = GetPanelNumber(panel);
            SelectedPanelTitle.Text = panelNumber is int number
                ? $"MPPT {panel.Mppt}: pannello {number}  ·  X={panel.X:0.##}, Y={panel.Y:0.##}"
                : panel.Mppt is int mppt
                    ? $"MPPT {mppt}: pannello non collegato  ·  X={panel.X:0.##}, Y={panel.Y:0.##}"
                    : $"Pannello non assegnato  ·  X={panel.X:0.##}, Y={panel.Y:0.##}";
        }
        else
        {
            SelectedPanelTitle.Text = $"{selectedPanels.Count} pannelli selezionati";
        }

        PanelLabelBox.Text = GetCommonSelectionText(selectedPanels, panel => GetGeneratedPanelLabel(panel) ?? "-");
        PanelWidthBox.Text = GetCommonSelectionText(
            selectedPanels, panel => panel.Width.ToString("0.##", CultureInfo.CurrentCulture));
        PanelHeightBox.Text = GetCommonSelectionText(
            selectedPanels, panel => panel.Height.ToString("0.##", CultureInfo.CurrentCulture));
        PanelPowerBox.Text = GetCommonSelectionText(
            selectedPanels, panel => panel.Power.ToString("0.##", CultureInfo.CurrentCulture));
        PanelSerialNumberBox.Text = GetCommonSelectionText(selectedPanels, panel => panel.SerialNumber);
        _updatingPanelEditor = false;
        UpdateApplyPanelButton();
    }

    private void RefreshPanelLabels()
    {
        foreach (var panel in _project.Panels)
        {
            panel.Label = GetGeneratedPanelLabel(panel) ?? "";
        }
    }

    private string? GetGeneratedPanelLabel(PanelData panel)
    {
        if (panel.Mppt is not int mppt)
        {
            return null;
        }

        var net = _project.Nets.FirstOrDefault(item =>
            item.Mppt == mppt && item.PanelIds.Contains(panel.Id));
        if (net is null)
        {
            return null;
        }

        var panelNumber = net.PanelIds.IndexOf(panel.Id) + 1;
        return $"M{mppt:000}{panelNumber:000}";
    }

    private PanelData? GetSelectedPanel() =>
        _selectedPanelId is null ? null : _project.Panels.FirstOrDefault(panel => panel.Id == _selectedPanelId);

    private int? GetPanelNumber(PanelData panel)
    {
        return GetPanelNetPosition(panel)?.Number;
    }

    private (int Number, bool IsStart, bool IsEnd)? GetPanelNetPosition(PanelData panel)
    {
        if (_drawingMppt is int drawingMppt)
        {
            var drawingIndex = _drawingPanelIds.IndexOf(panel.Id);
            if (drawingIndex >= 0)
            {
                return (drawingIndex + 1, drawingIndex == 0, drawingIndex == _drawingPanelIds.Count - 1);
            }

            if (panel.Mppt == drawingMppt)
            {
                return null;
            }
        }

        var net = _project.Nets.FirstOrDefault(item => item.PanelIds.Contains(panel.Id));
        if (net is null)
        {
            return null;
        }

        var index = net.PanelIds.IndexOf(panel.Id);
        return (index + 1, index == 0, index == net.PanelIds.Count - 1);
    }

    private string GetPanelDescription(PanelData panel)
    {
        var number = GetPanelNumber(panel);
        var description = number is int value
            ? $"Pannello {value}"
            : panel.Mppt is int mppt
                ? $"Pannello MPPT {mppt} non collegato"
                : "Pannello non assegnato";
        return string.IsNullOrWhiteSpace(panel.Label) ? description : $"{description} ({panel.Label})";
    }

    private void UpdatePanelCount()
    {
        PanelCountText.Text = $"{_project.Panels.Count} pannelli";
        UpdateDeleteNetButton();
    }

    private void UpdateStatus(string message)
    {
        StatusText.Text = message;
    }

    private static bool TryReadPositive(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value) &&
        double.IsFinite(value) && value > 0;

    private static void ShowError(string message) =>
        MessageBox.Show(message, "FV Cad", MessageBoxButton.OK, MessageBoxImage.Warning);

    private void SaveProject_Click(object sender, RoutedEventArgs e)
    {
        SaveProject();
    }

    private bool SaveProject()
    {
        if (_drawingMppt is not null)
        {
            ShowError("Termina o annulla il disegno della net prima di salvare.");
            return false;
        }

        if (!TryApplyPendingPanelChanges())
        {
            return false;
        }

        if (!TryApplyInverterEditor(showErrors: true))
        {
            return false;
        }

        if (!ReadDefaultDimensions(out var width, out var height, out var power) ||
            !int.TryParse(RowsBox.Text, out var rows) || rows is < 1 or > 100 ||
            !int.TryParse(ColumnsBox.Text, out var columns) || columns is < 1 or > 100)
        {
            ShowError("Controlla le righe, le colonne e le dimensioni predefinite prima di salvare.");
            return false;
        }

        var targetPath = _projectPath;
        if (targetPath is null)
        {
            var dialog = new SaveFileDialog
            {
                Title = "Salva progetto FV Cad",
                Filter = "Progetto FV Cad (*.fvcad)|*.fvcad",
                DefaultExt = ".fvcad",
                AddExtension = true,
                FileName = $"{GetProjectFileBaseName()}.fvcad"
            };
            if (dialog.ShowDialog(this) != true)
            {
                return false;
            }

            targetPath = dialog.FileName;
        }

        try
        {
            if (_project.DefaultWidth != width || _project.DefaultHeight != height || _project.DefaultPower != power ||
                _project.Rows != rows || _project.Columns != columns)
            {
                RecordUndoSnapshot();
            }

            _project.DefaultWidth = width;
            _project.DefaultHeight = height;
            _project.DefaultPower = power;
            _project.Rows = rows;
            _project.Columns = columns;
            RefreshPanelLabels();
            var previousSavedVersion = _project.LastSavedWithVersion;
            _project.LastSavedWithVersion = AppVersion.Current.ToString(3);
            try
            {
                File.WriteAllText(targetPath, JsonSerializer.Serialize(_project, JsonOptions));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _project.LastSavedWithVersion = previousSavedVersion;
                throw;
            }
            _projectPath = targetPath;
            _savedProjectState = SerializeCurrentProjectState();
            UpdateWindowTitle();
            UpdateStatus($"Progetto salvato: {System.IO.Path.GetFileName(_projectPath)}.");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ShowError($"Impossibile salvare il progetto: {ex.Message}");
            return false;
        }
    }

    private void MainWindow_Closing(object? sender, CancelEventArgs e)
    {
        if (_skipCloseConfirmation)
        {
            return;
        }

        if (!HasUnsavedChanges())
        {
            return;
        }

        var choice = MessageBox.Show(
            this,
            "Ci sono modifiche non salvate.\n\nSì: salva il progetto e chiude.\nNo: esce senza salvare.\nAnnulla: torna all’app.",
            "Modifiche non salvate",
            MessageBoxButton.YesNoCancel,
            MessageBoxImage.Warning);
        if (choice == MessageBoxResult.Yes)
        {
            e.Cancel = !SaveProject();
        }
        else if (choice != MessageBoxResult.No)
        {
            e.Cancel = true;
        }
    }

    private async Task CheckForUpdatesAsync()
    {
        var userRequestedUpdate = false;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var update = await UpdateService.CheckAsync(timeout.Token);
            if (update is null || !IsVisible)
            {
                return;
            }

            var automatic = UpdateService.IsSingleFile && update.AssetUri is not null;
            var message = automatic
                ? $"È disponibile FV Cad {update.Version}. L'aggiornamento verrà copiato sul Desktop, l'app verrà riavviata e l'eseguibile precedente verrà eliminato. Continuare?"
                : $"È disponibile FV Cad {update.Version}. Aprire la pagina GitHub per scaricarlo?";
            if (MessageBox.Show(this, message, "Aggiornamento disponibile",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            {
                return;
            }

            userRequestedUpdate = true;
            if (!automatic)
            {
                UpdateService.OpenRelease(update.ReleaseUri);
                return;
            }

            UpdateStatus("Download dell'aggiornamento in corso...");
            var installerPath = await UpdateService.DownloadAsync(update);
            if (!IsVisible)
            {
                DeleteDownloadedUpdate(installerPath);
                return;
            }

            var closing = new CancelEventArgs();
            MainWindow_Closing(this, closing);
            if (closing.Cancel)
            {
                DeleteDownloadedUpdate(installerPath);
                UpdateStatus("Aggiornamento annullato.");
                return;
            }

            var currentPath = Environment.ProcessPath ?? throw new InvalidOperationException("Eseguibile corrente non disponibile.");
            var desktop = UpdateInstaller.GetDesktopDirectory();
            var targetPath = System.IO.Path.Combine(desktop, System.IO.Path.GetFileName(installerPath));
            if (File.Exists(targetPath))
            {
                DeleteDownloadedUpdate(installerPath);
                throw new IOException($"Il file \"{targetPath}\" esiste già e non verrà sovrascritto.");
            }

            var id = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(installerPath)!);
            using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, $@"Local\FvCadUpdate-{id}");
            var start = new ProcessStartInfo(installerPath) { UseShellExecute = false };
            start.ArgumentList.Add("--install-update");
            start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            start.ArgumentList.Add(currentPath);
            Process.Start(start);
            if (!ready.WaitOne(TimeSpan.FromSeconds(15)))
            {
                throw new InvalidOperationException("Impossibile avviare il programma di aggiornamento.");
            }

            _skipCloseConfirmation = true;
            Close();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidDataException or
                                   UnauthorizedAccessException or InvalidOperationException or JsonException or
                                   ArgumentException or Win32Exception or NotSupportedException or KeyNotFoundException)
        {
            if (IsVisible)
            {
                UpdateStatus($"Controllo aggiornamenti non completato: {ex.Message}");
                if (userRequestedUpdate)
                {
                    ShowError($"Impossibile completare l'aggiornamento: {ex.Message}");
                }
            }
        }
    }

    private static void DeleteDownloadedUpdate(string installerPath)
    {
        Directory.Delete(System.IO.Path.GetDirectoryName(installerPath)!, recursive: true);
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        await CheckForUpdatesAsync();
        if (!IsVisible)
        {
            return;
        }

        while (true)
        {
            var dialog = new ProjectDetailsWindow { Owner = this };
            if (dialog.ShowDialog() != true)
            {
                _skipCloseConfirmation = true;
                Close();
                return;
            }

            if (dialog.OpenProjectRequested)
            {
                if (OpenProjectInteractive(confirmReplace: false))
                {
                    return;
                }

                continue;
            }

            if (TryBuildProjectDetails(dialog, out var projectDetails))
            {
                InitializeNewProject(projectDetails);
                return;
            }
        }
    }

    private bool HasUnsavedChanges()
    {
        if (ApplyPanelChangesButton.IsEnabled || ApplyInverterChangesButton.IsEnabled)
        {
            return true;
        }

        return !string.Equals(SerializeCurrentProjectState(), _savedProjectState, StringComparison.Ordinal);
    }

    private string SerializeCurrentProjectState()
    {
        var projectSnapshot = JsonSerializer.Deserialize<ProjectData>(
            JsonSerializer.Serialize(_project, JsonOptions))
            ?? throw new InvalidOperationException("Impossibile confrontare lo stato del progetto.");
        projectSnapshot.ActiveInverterIndex = _project.ActiveInverterIndex;

        if (TryReadPositive(DefaultWidthBox.Text, out var width) &&
            TryReadPositive(DefaultHeightBox.Text, out var height) &&
            double.TryParse(DefaultPowerBox.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var power) &&
            double.IsFinite(power) && power >= 0 &&
            int.TryParse(RowsBox.Text, out var rows) && rows is >= 1 and <= 100 &&
            int.TryParse(ColumnsBox.Text, out var columns) && columns is >= 1 and <= 100)
        {
            projectSnapshot.DefaultWidth = width;
            projectSnapshot.DefaultHeight = height;
            projectSnapshot.DefaultPower = power;
            projectSnapshot.Rows = rows;
            projectSnapshot.Columns = columns;
        }
        else
        {
            return string.Join(
                "|",
                JsonSerializer.Serialize(projectSnapshot, JsonOptions),
                DefaultWidthBox.Text,
                DefaultHeightBox.Text,
                DefaultPowerBox.Text,
                RowsBox.Text,
                ColumnsBox.Text);
        }

        return JsonSerializer.Serialize(projectSnapshot, JsonOptions);
    }

    private void NewProject_Click(object sender, RoutedEventArgs e)
    {
        if ((HasUnsavedChanges() || _project.Panels.Count > 0 || _project.Nets.Count > 0) &&
            MessageBox.Show(
                "Creare un nuovo progetto e sostituire il layout attuale?",
                "Nuovo progetto",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        var dialog = new ProjectDetailsWindow { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (dialog.OpenProjectRequested)
        {
            OpenProjectInteractive(confirmReplace: false);
            return;
        }

        if (TryBuildProjectDetails(dialog, out var projectDetails))
        {
            InitializeNewProject(projectDetails);
        }
    }

    private bool TryBuildProjectDetails(ProjectDetailsWindow dialog, out ProjectData projectDetails)
    {
        if (dialog.DataProgetto is not DateTime projectDate)
        {
            ShowError("La Data Progetto è obbligatoria.");
            projectDetails = new ProjectData();
            return false;
        }

        projectDetails = new ProjectData
        {
            CreatedWithVersion = AppVersion.Current.ToString(3),
            NomeProgetto = dialog.NomeProgetto,
            DataProgetto = projectDate,
            NumeroInverter = 1,
            Inverters = [CreateInverter(1)]
        };
        return true;
    }

    private void EditProjectDetails_Click(object sender, RoutedEventArgs e)
    {
        if (!TryApplyPendingPanelChanges())
        {
            return;
        }

        if (!TryApplyInverterEditor(showErrors: true))
        {
            return;
        }

        var dialog = new ProjectDetailsWindow(_project) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (dialog.DataProgetto is not DateTime projectDate)
        {
            ShowError("La Data Progetto è obbligatoria.");
            return;
        }

        var metadataChanged = _project.NomeProgetto != dialog.NomeProgetto ||
                              _project.DataProgetto != projectDate;
        if (!metadataChanged)
        {
            UpdateStatus("I dati del progetto non sono cambiati.");
            return;
        }

        RecordUndoSnapshot();
        _project.NomeProgetto = dialog.NomeProgetto;
        _project.DataProgetto = projectDate;
        UpdateStatus("Dati del progetto aggiornati.");
    }

    private void CustomerData_Click(object sender, RoutedEventArgs e)
    {
        if (!TryApplyPendingPanelChanges())
        {
            return;
        }

        if (!TryApplyInverterEditor(showErrors: true))
        {
            return;
        }

        var dialog = new CustomerDataWindow(_project) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var metadataChanged = _project.CommittenteCliente != dialog.CommittenteCliente ||
                              _project.IndirizzoCantiere != dialog.IndirizzoCantiere ||
                              _project.Referente != dialog.Referente ||
                              _project.ContattoReferente != dialog.ContattoReferente ||
                              _project.CodicePod != dialog.CodicePod;
        if (!metadataChanged)
        {
            UpdateStatus("I dati cliente non sono cambiati.");
            return;
        }

        RecordUndoSnapshot();
        _project.CommittenteCliente = dialog.CommittenteCliente;
        _project.IndirizzoCantiere = dialog.IndirizzoCantiere;
        _project.Referente = dialog.Referente;
        _project.ContattoReferente = dialog.ContattoReferente;
        _project.CodicePod = dialog.CodicePod;
        UpdateStatus("Dati cliente aggiornati.");
    }

    private void AdditionalData_Click(object sender, RoutedEventArgs e)
    {
        if (!TryApplyPendingPanelChanges() || !TryApplyInverterEditor(showErrors: true))
        {
            return;
        }

        var dialog = new AdditionalDataWindow(_project.AdditionalData) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (_project.AdditionalData.SequenceEqual(dialog.AdditionalData))
        {
            UpdateStatus("I dati aggiuntivi non sono cambiati.");
            return;
        }

        RecordUndoSnapshot();
        _project.AdditionalData = dialog.AdditionalData;
        UpdateStatus("Dati aggiuntivi aggiornati.");
    }

    private void PlantData_Click(object sender, RoutedEventArgs e)
    {
        if (!TryApplyPendingPanelChanges())
        {
            return;
        }

        if (!TryApplyInverterEditor(showErrors: true))
        {
            return;
        }

        var dialog = new PlantDataWindow(_project) { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        if (dialog.NumeroInverter is not int inverterCount)
        {
            ShowError("Il numero di inverter non è valido.");
            return;
        }

        if (inverterCount < _project.Inverters.Count &&
            _project.Inverters
                .Select((inverter, index) => (inverter, index))
                .Skip(inverterCount)
                .Any(item => HasInverterContent(item.inverter, item.index + 1)) &&
            MessageBox.Show(
                this,
                "Uno o più inverter da rimuovere contengono dati o pannelli. Rimuovendoli perderai tutte le relative informazioni e layout. Continuare?",
                "Conferma rimozione inverter",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning) != MessageBoxResult.Yes)
        {
            return;
        }

        var metadataChanged = _project.NumeroInverter != inverterCount ||
                              _project.TipologiaImpianto != dialog.TipologiaImpianto ||
                              _project.DataInizioLavori != dialog.DataInizioLavori ||
                              _project.DataFineLavori != dialog.DataFineLavori;
        if (!metadataChanged)
        {
            UpdateStatus("I dati impianto non sono cambiati.");
            return;
        }

        RecordUndoSnapshot();
        _project.TipologiaImpianto = dialog.TipologiaImpianto;
        _project.DataInizioLavori = dialog.DataInizioLavori;
        _project.DataFineLavori = dialog.DataFineLavori;
        if (inverterCount < _project.Inverters.Count)
        {
            _project.Inverters.RemoveRange(inverterCount, _project.Inverters.Count - inverterCount);
        }
        else
        {
            for (var index = _project.Inverters.Count + 1; index <= inverterCount; index++)
            {
                _project.Inverters.Add(CreateInverter(index));
            }
        }

        _project.NumeroInverter = inverterCount;
        if (_project.ActiveInverterIndex >= inverterCount)
        {
            _project.ActiveInverterIndex = inverterCount - 1;
            _selectedPanelIds.Clear();
            _selectedPanelId = null;
            _selectedMppt = 1;
            _mpptSelectionIsNull = true;
            RebuildMpptControls();
            UpdateInverterEditor();
            RowsBox.Text = _project.Rows.ToString(CultureInfo.CurrentCulture);
            ColumnsBox.Text = _project.Columns.ToString(CultureInfo.CurrentCulture);
            DefaultWidthBox.Text = _project.DefaultWidth.ToString("0.##", CultureInfo.CurrentCulture);
            DefaultHeightBox.Text = _project.DefaultHeight.ToString("0.##", CultureInfo.CurrentCulture);
            DefaultPowerBox.Text = _project.DefaultPower.ToString("0.##", CultureInfo.CurrentCulture);
        }

        RebuildInverterTabs();
        RenderWorkspace();
        UpdatePanelEditor();
        UpdatePanelCount();
        UpdateStatus("Dati impianto aggiornati.");
    }

    private static bool HasInverterContent(InverterData inverter, int sequence) =>
        inverter.Name != $"Inverter {sequence}" ||
        !string.IsNullOrWhiteSpace(inverter.Brand) ||
        !string.IsNullOrWhiteSpace(inverter.Model) ||
        inverter.NominalPowerKw != 0 ||
        !string.IsNullOrWhiteSpace(inverter.SerialNumber) ||
        inverter.HasAccumulo ||
        inverter.BmsList.Any(bms => HasBmsDetails(bms)) ||
        inverter.BatteriesWithoutBms.Any(HasBatteryDetails) ||
        inverter.Panels.Count > 0 ||
        inverter.Nets.Count > 0;

    private void InitializeNewProject(ProjectData projectDetails)
    {
        _project = projectDetails;
        _project.ActiveInverterIndex = 0;
        _projectPath = null;
        UpdateWindowTitle();
        _undoHistory.Clear();
        UpdateUndoButton();
        _selectedPanelIds.Clear();
        _selectedPanelId = null;
        _selectedMppt = 1;
        _mpptSelectionIsNull = true;
        _serialRecording = false;
        _serialRecordingPanelId = null;
        CancelNetDrawing();
        RebuildInverterTabs();
        UpdateInverterEditor();
        RebuildMpptControls();
        RowsBox.Text = _project.Rows.ToString(CultureInfo.CurrentCulture);
        ColumnsBox.Text = _project.Columns.ToString(CultureInfo.CurrentCulture);
        DefaultWidthBox.Text = _project.DefaultWidth.ToString("0.##", CultureInfo.CurrentCulture);
        DefaultHeightBox.Text = _project.DefaultHeight.ToString("0.##", CultureInfo.CurrentCulture);
        DefaultPowerBox.Text = _project.DefaultPower.ToString("0.##", CultureInfo.CurrentCulture);
        UpdatePanelEditor();
        RenderWorkspace();
        UpdatePanelCount();
        UpdateStatus("Nuovo progetto creato.");
        _savedProjectState = "";
    }

    private void OpenProject_Click(object sender, RoutedEventArgs e)
    {
        OpenProjectInteractive(confirmReplace: true);
    }

    private bool OpenProjectInteractive(bool confirmReplace)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Apri progetto FV Cad",
            Filter = "Progetto FV Cad (*.fvcad)|*.fvcad|Tutti i file (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(this) != true)
        {
            return false;
        }

        if (confirmReplace &&
            (HasUnsavedChanges() || _project.Panels.Count > 0 || _project.Nets.Count > 0) &&
            MessageBox.Show(
                "Aprire il progetto selezionato e sostituire il layout attuale?",
                "Apri progetto",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return false;
        }

        try
        {
            var loaded = JsonSerializer.Deserialize<ProjectData>(File.ReadAllText(dialog.FileName));
            if (loaded is null)
            {
                ShowError("Il file non contiene un progetto FV Cad valido.");
                return false;
            }

            if (!IsValidProject(loaded, out var reason))
            {
                ShowError($"Il file non è un progetto FV Cad valido. {reason}");
                return false;
            }

            _project = loaded;
            _project.ActiveInverterIndex = 0;
            _projectPath = dialog.FileName;
            UpdateWindowTitle();
            _undoHistory.Clear();
            UpdateUndoButton();
            _selectedPanelIds.Clear();
            _selectedPanelId = null;
            _selectedMppt = 1;
            _mpptSelectionIsNull = false;
            CancelNetDrawing();
            _serialRecording = false;
            _serialRecordingPanelId = null;
            UpdateSerialRecordingButton();
            RebuildInverterTabs();
            UpdateInverterEditor();
            RebuildMpptControls();
            RowsBox.Text = _project.Rows.ToString(CultureInfo.CurrentCulture);
            ColumnsBox.Text = _project.Columns.ToString(CultureInfo.CurrentCulture);
            DefaultWidthBox.Text = _project.DefaultWidth.ToString("0.##", CultureInfo.CurrentCulture);
            DefaultHeightBox.Text = _project.DefaultHeight.ToString("0.##", CultureInfo.CurrentCulture);
            DefaultPowerBox.Text = _project.DefaultPower.ToString("0.##", CultureInfo.CurrentCulture);
            UpdatePanelEditor();
            RenderWorkspace();
            UpdatePanelCount();
            UpdateStatus($"Aperto progetto: {System.IO.Path.GetFileName(_projectPath)}. " +
                         $"Creato con: {_project.CreatedWithVersion ?? "versione non registrata"}; " +
                         $"ultimo salvataggio: {_project.LastSavedWithVersion ?? "versione non registrata"}.");
            _savedProjectState = SerializeCurrentProjectState();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            ShowError($"Impossibile aprire il progetto: {ex.Message}");
            return false;
        }
    }

    private static bool IsValidProject(ProjectData project, out string reason)
    {
        if (project.NumeroInverter is < 1 or > 128 ||
            project.Inverters is null ||
            project.Inverters.Count != project.NumeroInverter)
        {
            reason = "Il file non contiene il numero di inverter richiesto e i dati separati per ciascun inverter.";
            return false;
        }

        foreach (var inverter in project.Inverters)
        {
            if (inverter is null ||
                string.IsNullOrWhiteSpace(inverter.Name) ||
                inverter.MpptCount is < 1 or > 128 ||
                inverter.Panels is null || inverter.Panels.Count > 2000 ||
                inverter.Nets is null ||
                inverter.BmsList is null ||
                !double.IsFinite(inverter.NominalPowerKw) || inverter.NominalPowerKw < 0 ||
                !double.IsFinite(inverter.DefaultWidth) || inverter.DefaultWidth <= 0 ||
                !double.IsFinite(inverter.DefaultHeight) || inverter.DefaultHeight <= 0 ||
                !double.IsFinite(inverter.DefaultPower) || inverter.DefaultPower < 0)
            {
                reason = "I dati di uno o più inverter non sono validi.";
                return false;
            }

            var panelIds = new HashSet<string>();
            foreach (var panel in inverter.Panels)
            {
                if (panel is null ||
                    string.IsNullOrWhiteSpace(panel.Id) || !panelIds.Add(panel.Id) ||
                    !double.IsFinite(panel.X) || !double.IsFinite(panel.Y) ||
                    !double.IsFinite(panel.Width) || panel.Width <= 0 ||
                    !double.IsFinite(panel.Height) || panel.Height <= 0 ||
                    !double.IsFinite(panel.Power) || panel.Power < 0 ||
                    (panel.Mppt is int mppt && (mppt < 1 || mppt > inverter.MpptCount)))
                {
                    reason = "Uno o più pannelli contengono dati non validi.";
                    return false;
                }
            }

            var netMppts = new HashSet<int>();
            foreach (var net in inverter.Nets)
            {
                if (net is null ||
                    net.Mppt < 1 || net.Mppt > inverter.MpptCount || !netMppts.Add(net.Mppt) ||
                    net.PanelIds is null || net.PanelIds.Count < 2 ||
                    net.PanelIds.Distinct().Count() != net.PanelIds.Count ||
                    net.PanelIds.Any(id =>
                    {
                        var member = inverter.Panels.FirstOrDefault(panel => panel.Id == id);
                        return member is null || member.Mppt != net.Mppt;
                    }))
                {
                    reason = "Una o più net contengono riferimenti non validi.";
                    return false;
                }
            }

            foreach (var bms in inverter.BmsList)
            {
                if (bms is null || bms.Batteries is null)
                {
                    reason = "I dati di uno o più BMS non sono validi.";
                    return false;
                }

                foreach (var battery in bms.Batteries)
                {
                    if (battery is null ||
                        !double.IsFinite(battery.PowerKw) || battery.PowerKw < 0)
                    {
                        reason = "I dati di uno o più moduli batteria non sono validi.";
                        return false;
                    }
                }
            }

            foreach (var battery in inverter.BatteriesWithoutBms)
            {
                if (battery is null ||
                    !double.IsFinite(battery.PowerKw) || battery.PowerKw < 0)
                {
                    reason = "I dati di uno o più moduli batteria non sono validi.";
                    return false;
                }
            }
        }

        if (project.AdditionalData is null ||
            project.AdditionalData.Any(entry => entry is null || entry.Dato is null || entry.Valore is null))
        {
            reason = "Uno o più dati aggiuntivi non sono validi.";
            return false;
        }

        if (project.Attachments is null ||
            project.Attachments.Any(attachment =>
                attachment is null ||
                string.IsNullOrWhiteSpace(attachment.FileName) ||
                string.IsNullOrWhiteSpace(attachment.ContentBase64)))
        {
            reason = "Uno o più allegati non sono validi.";
            return false;
        }

        reason = "";
        return true;
    }

    private List<PanelExportRow> GetPanelExportRows(int inverterIndex)
    {
        var inverter = _project.Inverters[inverterIndex];
        var netPositions = new Dictionary<string, (int Mppt, int Number)>();
        foreach (var net in inverter.Nets)
        {
            for (var index = 0; index < net.PanelIds.Count; index++)
            {
                netPositions[net.PanelIds[index]] = (net.Mppt, index + 1);
            }
        }

        var exportRows = new List<PanelExportRow>();
        var assignedPanels = inverter.Panels
            .Where(panel => panel.Mppt is not null)
            .GroupBy(panel => panel.Mppt!.Value)
            .OrderBy(group => group.Key);

        foreach (var mpptGroup in assignedPanels)
        {
            var panels = mpptGroup
                .OrderBy(panel => netPositions.GetValueOrDefault(panel.Id).Number == 0
                    ? int.MaxValue
                    : netPositions.GetValueOrDefault(panel.Id).Number)
                .ThenBy(panel => panel.Y)
                .ThenBy(panel => panel.X)
                .ToList();

            foreach (var panel in panels)
            {
                var netPosition = netPositions.GetValueOrDefault(panel.Id);
                var label = netPosition.Number == 0
                    ? "-"
                    : $"M{mpptGroup.Key:000}{netPosition.Number:000}";
                exportRows.Add(new PanelExportRow(
                    label,
                    mpptGroup.Key,
                    netPosition.Number == 0 ? null : netPosition.Number,
                    panel.SerialNumber,
                    panel.Power));
            }

            exportRows.Add(new PanelExportRow("", null, null, "", null, IsBlank: true));
        }

        var unassignedPanels = inverter.Panels
            .Where(panel => panel.Mppt is null)
            .OrderBy(panel => panel.Y)
            .ThenBy(panel => panel.X);
        foreach (var panel in unassignedPanels)
        {
            exportRows.Add(new PanelExportRow("-", null, null, panel.SerialNumber, panel.Power));
        }

        return exportRows;
    }

    private static readonly string[] PanelExportHeaders =
    [
        "ETICHETTA",
        "N° MPPT",
        "N° PANNELLO",
        "SERIAL NUMBER",
        "POTENZA (W)"
    ];

    private static double GetFvPowerW(InverterData inverter) =>
        inverter.Panels
            .Where(panel => panel.Mppt is not null)
            .Sum(panel => panel.Power);

    private (string Heading, (string Label, string Value)[] Fields)[] GetStandardDataSections()
    {
        return
        [
            ("DATI PROGETTO",
            [
                ("NOME PROGETTO", string.IsNullOrWhiteSpace(_project.NomeProgetto) ? "-" : _project.NomeProgetto),
                ("DATA PROGETTO", _project.DataProgetto.ToString("d", CultureInfo.CurrentCulture))
            ]),
            ("DATI CLIENTE",
            [
                ("COMMITTENTE / CLIENTE", string.IsNullOrWhiteSpace(_project.CommittenteCliente) ? "-" : _project.CommittenteCliente),
                ("INDIRIZZO CANTIERE", string.IsNullOrWhiteSpace(_project.IndirizzoCantiere) ? "-" : _project.IndirizzoCantiere),
                ("REFERENTE", string.IsNullOrWhiteSpace(_project.Referente) ? "-" : _project.Referente),
                ("CONTATTO REFERENTE", string.IsNullOrWhiteSpace(_project.ContattoReferente) ? "-" : _project.ContattoReferente),
                ("CODICE POD", string.IsNullOrWhiteSpace(_project.CodicePod) ? "-" : _project.CodicePod)
            ]),
            ("DATI IMPIANTO",
            [
                ("N° INVERTER", _project.NumeroInverter.ToString(CultureInfo.CurrentCulture)),
                ("TIPOLOGIA IMPIANTO", _project.TipologiaImpianto),
                ("DATA INIZIO LAVORI", _project.DataInizioLavori?.ToString("d", CultureInfo.CurrentCulture) ?? "-"),
                ("DATA FINE LAVORI", _project.DataFineLavori?.ToString("d", CultureInfo.CurrentCulture) ?? "-")
            ])
        ];
    }

    private (string Label, string Value)[] GetProjectMetadata(int inverterIndex)
    {
        var inverter = _project.Inverters[inverterIndex];
        var metadata = GetStandardDataSections().SelectMany(section => section.Fields).ToList();
        metadata.AddRange(
        [
            ("INVERTER", inverter.Name),
            ("MARCA", string.IsNullOrWhiteSpace(inverter.Brand) ? "-" : inverter.Brand),
            ("MODELLO", string.IsNullOrWhiteSpace(inverter.Model) ? "-" : inverter.Model),
            ("POTENZA NOMINALE (KW)", inverter.NominalPowerKw > 0
                ? inverter.NominalPowerKw.ToString("0.##", CultureInfo.CurrentCulture)
                : "-"),
            ("POTENZA FV (KW)", (GetFvPowerW(inverter) / 1000).ToString("0.##", CultureInfo.CurrentCulture)),
            ("SERIAL NUMBER", string.IsNullOrWhiteSpace(inverter.SerialNumber) ? "-" : inverter.SerialNumber),
            ("ACCUMULO", inverter.HasAccumulo ? "Presente" : "Assente")
        ]);
        var totalBatteries = inverter.BmsList.Sum(bms => bms.Batteries.Count) + inverter.BatteriesWithoutBms.Count;
        if (totalBatteries > 0)
        {
            if (inverter.BmsList.Count > 0)
            {
                metadata.Add(("N° BMS", inverter.BmsList.Count.ToString(CultureInfo.CurrentCulture)));
            }
            metadata.Add(("N° MODULI BATTERIA", totalBatteries.ToString(CultureInfo.CurrentCulture)));
            metadata.Add(("POTENZA ACCUMULO TOTALE (KW)",
                (inverter.BmsList.Sum(bms => bms.Batteries.Sum(battery => battery.PowerKw)) +
                 inverter.BatteriesWithoutBms.Sum(b => b.PowerKw)).ToString("0.##", CultureInfo.CurrentCulture)));
        }

        return [.. metadata];
    }

    private (string Label, string Value)[] GetCartoucheMetadata(int inverterIndex)
    {
        var inverter = _project.Inverters[inverterIndex];
        var brandModel = (string.IsNullOrWhiteSpace(inverter.Brand), string.IsNullOrWhiteSpace(inverter.Model)) switch
        {
            (true, true) => "-",
            (false, true) => inverter.Brand,
            (true, false) => inverter.Model,
            _ => $"{inverter.Brand} / {inverter.Model}"
        };
        var totalBatteries = inverter.BmsList.Sum(bms => bms.Batteries.Count) + inverter.BatteriesWithoutBms.Count;
        var batteries = inverter.HasAccumulo ? "Presente" : "Assente";
        if (totalBatteries > 0)
        {
            var totalPower = inverter.BmsList.Sum(bms => bms.Batteries.Sum(battery => battery.PowerKw)) +
                            inverter.BatteriesWithoutBms.Sum(b => b.PowerKw);
            if (inverter.BmsList.Count > 0)
            {
                batteries += $" ({inverter.BmsList.Count} BMS, {totalBatteries} moduli, {totalPower:0.##} kW)";
            }
            else
            {
                batteries += $" ({totalBatteries} moduli, {totalPower:0.##} kW)";
            }
        }

        return
        [
            ("NOME PROGETTO", string.IsNullOrWhiteSpace(_project.NomeProgetto) ? "-" : _project.NomeProgetto),
            ("INVERTER", inverter.Name),
            ("DATA PROGETTO", _project.DataProgetto.ToString("d", CultureInfo.CurrentCulture)),
            ("MARCA / MODELLO", brandModel),
            ("COMMITTENTE / CLIENTE", string.IsNullOrWhiteSpace(_project.CommittenteCliente) ? "-" : _project.CommittenteCliente),
            ("POTENZA NOMINALE (KW)", inverter.NominalPowerKw > 0
                ? inverter.NominalPowerKw.ToString("0.##", CultureInfo.CurrentCulture)
                : "-"),
            ("INDIRIZZO CANTIERE", string.IsNullOrWhiteSpace(_project.IndirizzoCantiere) ? "-" : _project.IndirizzoCantiere),
            ("POTENZA FV (KW)", (GetFvPowerW(inverter) / 1000).ToString("0.##", CultureInfo.CurrentCulture)),
            ("CODICE POD", string.IsNullOrWhiteSpace(_project.CodicePod) ? "-" : _project.CodicePod),
            ("SERIAL NUMBER", string.IsNullOrWhiteSpace(inverter.SerialNumber) ? "-" : inverter.SerialNumber),
            ("N° INVERTER", _project.NumeroInverter.ToString(CultureInfo.CurrentCulture)),
            ("TIPOLOGIA IMPIANTO", _project.TipologiaImpianto),
            ("ACCUMULO", batteries)
        ];
    }

    private List<string> GetBatteryDetailLines(int inverterIndex)
    {
        var inverter = _project.Inverters[inverterIndex];
        var lines = new List<string>();

        if (inverter.BmsList.Count > 0)
        {
            for (var bmsIndex = 0; bmsIndex < inverter.BmsList.Count; bmsIndex++)
            {
                var bms = inverter.BmsList[bmsIndex];
                lines.Add($"BMS {bmsIndex + 1}: {bms.Brand} {bms.Model} - S/N {bms.SerialNumber}");
                for (var batteryIndex = 0; batteryIndex < bms.Batteries.Count; batteryIndex++)
                {
                    var battery = bms.Batteries[batteryIndex];
                    lines.Add(
                        $"  Modulo {batteryIndex + 1}: {battery.Brand} {battery.Model} - " +
                        $"{battery.PowerKw.ToString("0.##", CultureInfo.CurrentCulture)} kW - S/N {battery.SerialNumber}");
                }
            }
        }
        else if (inverter.BatteriesWithoutBms.Count > 0)
        {
            for (var index = 0; index < inverter.BatteriesWithoutBms.Count; index++)
            {
                var battery = inverter.BatteriesWithoutBms[index];
                lines.Add(
                    $"Modulo {index + 1}: {battery.Brand} {battery.Model} - " +
                    $"{battery.PowerKw.ToString("0.##", CultureInfo.CurrentCulture)} kW - S/N {battery.SerialNumber}");
            }
        }

        if (lines.Count > 0)
        {
            var totalPower = inverter.BmsList.Sum(bms => bms.Batteries.Sum(battery => battery.PowerKw)) +
                            inverter.BatteriesWithoutBms.Sum(b => b.PowerKw);
            lines.Add(
                $"Potenza accumulo totale: " +
                $"{totalPower.ToString("0.##", CultureInfo.CurrentCulture)} kW");
        }

        return lines;
    }

    private List<string> GetMpptSummaryLines(int inverterIndex)
    {
        var inverter = _project.Inverters[inverterIndex];
        var lines = new List<string>();
        var assignedPanels = inverter.Panels
            .Where(panel => panel.Mppt is not null)
            .GroupBy(panel => panel.Mppt!.Value)
            .OrderBy(group => group.Key);
        foreach (var mpptGroup in assignedPanels)
        {
            var panels = mpptGroup.ToList();
            var totalPower = panels.Sum(panel => panel.Power);
            var commonPower = panels.All(panel => panel.Power == panels[0].Power)
                ? $"da {panels[0].Power:0.##} W"
                : "con potenze diverse";
            lines.Add(
                $"MPPT {mpptGroup.Key} composto da {panels.Count} PANNELLI {commonPower} " +
                $"per un totale di {totalPower:0.##} W");
        }

        return lines;
    }

    private static string GetUniqueWorksheetName(string proposedName, HashSet<string> existingNames)
    {
        var invalidCharacters = new[] { ':', '\\', '/', '?', '*', '[', ']' };
        var baseName = new string(proposedName
            .Select(character => invalidCharacters.Contains(character) ? '_' : character)
            .ToArray())
            .Trim('\'', ' ');
        if (string.IsNullOrWhiteSpace(baseName))
        {
            baseName = "Inverter";
        }

        baseName = baseName[..Math.Min(baseName.Length, 31)];
        var name = baseName;
        var suffix = 2;
        while (!existingNames.Add(name))
        {
            var suffixText = $" ({suffix++})";
            name = $"{baseName[..Math.Min(baseName.Length, 31 - suffixText.Length)]}{suffixText}";
        }

        return name;
    }

    private static void AddPanelExportRows(IXLWorksheet worksheet, int headerRowNumber, List<PanelExportRow> rows)
    {
        for (var column = 0; column < PanelExportHeaders.Length; column++)
        {
            var headerCell = worksheet.Cell(headerRowNumber, column + 1);
            headerCell.Value = PanelExportHeaders[column];
            headerCell.Style.Font.Bold = true;
            headerCell.Style.Font.FontColor = XLColor.White;
            headerCell.Style.Fill.BackgroundColor = XLColor.FromHtml("#2563A0");
        }

        var rowNumber = headerRowNumber + 1;
        foreach (var row in rows)
        {
            if (row.IsBlank)
            {
                rowNumber++;
                continue;
            }

            worksheet.Cell(rowNumber, 1).Value = row.Label;
            if (row.Mppt is int mppt)
            {
                worksheet.Cell(rowNumber, 2).Value = mppt;
            }

            if (row.PanelNumber is int panelNumber)
            {
                worksheet.Cell(rowNumber, 3).Value = panelNumber;
            }

            worksheet.Cell(rowNumber, 4).Value = row.SerialNumber;
            if (row.Power is double power)
            {
                worksheet.Cell(rowNumber, 5).Value = power;
            }

            rowNumber++;
        }

        worksheet.Range(headerRowNumber, 1, headerRowNumber, PanelExportHeaders.Length).SetAutoFilter();
        worksheet.Columns().AdjustToContents();
        worksheet.SheetView.FreezeRows(headerRowNumber);
    }

    private void ImportDatasheet_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Importa datasheet in PDF",
            Filter = "Documento PDF (*.pdf)|*.pdf",
            CheckFileExists = true,
            Multiselect = true
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var imported = 0;
        foreach (var filePath in dialog.FileNames)
        {
            try
            {
                var content = File.ReadAllBytes(filePath);
                try
                {
                    PdfReader.TestPdfFile(content);
                }
                catch (PdfReaderException)
                {
                    ShowError($"Il file \"{System.IO.Path.GetFileName(filePath)}\" non è un PDF valido.");
                    continue;
                }

                var fileName = System.IO.Path.GetFileName(filePath);
                var existing = _project.Attachments.FindIndex(attachment =>
                    string.Equals(attachment.FileName, fileName, StringComparison.OrdinalIgnoreCase));
                var attachment = new AttachmentData
                {
                    FileName = fileName,
                    ContentBase64 = Convert.ToBase64String(content)
                };
                if (existing >= 0)
                {
                    _project.Attachments[existing] = attachment;
                }
                else
                {
                    _project.Attachments.Add(attachment);
                }

                imported++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ShowError($"Impossibile leggere \"{System.IO.Path.GetFileName(filePath)}\": {ex.Message}");
            }
        }

        if (imported > 0)
        {
            RecordUndoSnapshot();
            UpdateStatus(imported == 1
                ? "Datasheet importato e allegato al progetto."
                : $"{imported} datasheet importati e allegati al progetto.");
        }
    }

    private void OpenAttachments_Click(object sender, RoutedEventArgs e)
    {
        var window = new AttachmentsWindow(_project.Attachments) { Owner = this };
        window.ShowDialog();
    }

    private static bool IsImageAttachment(string fileName) =>
        System.IO.Path.GetExtension(fileName).ToLowerInvariant() is
            ".jpg" or ".jpeg" or ".png" or ".bmp" or ".gif" or ".tif" or ".tiff";

    private static BitmapDecoder DecodeAttachmentImage(byte[] content)
    {
        using var stream = new MemoryStream(content, writable: false);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (decoder is not (JpegBitmapDecoder or PngBitmapDecoder or BmpBitmapDecoder or GifBitmapDecoder or TiffBitmapDecoder))
        {
            throw new NotSupportedException("Formato immagine non supportato.");
        }

        return decoder;
    }

    private static void EncodeAttachmentFrame(BitmapFrame frame, Stream stream)
    {
        var bitmap = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(stream);
    }

    private void ImportImage_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Importa immagini",
            Filter = "Immagini (*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff)|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff",
            CheckFileExists = true,
            Multiselect = true
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var imported = 0;
        foreach (var filePath in dialog.FileNames)
        {
            try
            {
                var fileName = System.IO.Path.GetFileName(filePath);
                if (!IsImageAttachment(fileName))
                {
                    throw new NotSupportedException("Estensione immagine non supportata.");
                }

                var content = File.ReadAllBytes(filePath);
                var decoder = DecodeAttachmentImage(content);
                var frames = decoder is TiffBitmapDecoder ? decoder.Frames : decoder.Frames.Take(1);
                foreach (var frame in frames)
                {
                    using var validationStream = new MemoryStream();
                    EncodeAttachmentFrame(frame, validationStream);
                    validationStream.Position = 0;
                    using var image = XImage.FromStream(validationStream);
                }

                if (imported == 0)
                {
                    RecordUndoSnapshot();
                }

                var existing = _project.Attachments.FindIndex(attachment =>
                    string.Equals(attachment.FileName, fileName, StringComparison.OrdinalIgnoreCase));
                var attachment = new AttachmentData
                {
                    FileName = fileName,
                    ContentBase64 = Convert.ToBase64String(content)
                };
                if (existing >= 0)
                {
                    _project.Attachments[existing] = attachment;
                }
                else
                {
                    _project.Attachments.Add(attachment);
                }

                imported++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or
                                       NotSupportedException or ArgumentException or InvalidOperationException or
                                       PdfSharpException or System.Runtime.InteropServices.COMException)
            {
                ShowError($"Impossibile importare \"{System.IO.Path.GetFileName(filePath)}\": {ex.Message}");
            }
        }

        if (imported > 0)
        {
            UpdateStatus(imported == 1
                ? "Immagine importata e allegata al progetto."
                : $"{imported} immagini importate e allegate al progetto.");
        }
    }

    private static void AppendImageAttachment(
        PdfDocument document,
        byte[] content,
        List<(MemoryStream Stream, XImage Image)> images)
    {
        var decoder = DecodeAttachmentImage(content);
        var frames = decoder is TiffBitmapDecoder ? decoder.Frames : decoder.Frames.Take(1);
        foreach (var frame in frames)
        {
            var stream = new MemoryStream();
            var retained = false;
            try
            {
                EncodeAttachmentFrame(frame, stream);
                stream.Position = 0;
                var image = XImage.FromStream(stream);
                images.Add((stream, image));
                retained = true;
                var landscape = frame.PixelWidth > frame.PixelHeight;
                var width = landscape ? A4HeightPoints : A4WidthPoints;
                var height = landscape ? A4WidthPoints : A4HeightPoints;
                const double margin = 36;
                var scale = Math.Min((width - 2 * margin) / frame.PixelWidth, (height - 2 * margin) / frame.PixelHeight);
                var imageWidth = frame.PixelWidth * scale;
                var imageHeight = frame.PixelHeight * scale;
                var page = document.AddPage();
                page.Width = XUnit.FromPoint(width);
                page.Height = XUnit.FromPoint(height);
                using var graphics = XGraphics.FromPdfPage(page);
                graphics.DrawImage(image, (width - imageWidth) / 2, (height - imageHeight) / 2, imageWidth, imageHeight);
            }
            finally
            {
                if (!retained)
                {
                    stream.Dispose();
                }
            }
        }
    }

    private void AppendAttachments(PdfDocument document, List<(MemoryStream Stream, XImage Image)> images)
    {
        foreach (var attachment in _project.Attachments)
        {
            if (IsImageAttachment(attachment.FileName))
            {
                try
                {
                    AppendImageAttachment(document, Convert.FromBase64String(attachment.ContentBase64), images);
                }
                catch (Exception ex) when (ex is IOException or FormatException or NotSupportedException or
                                           ArgumentException or InvalidOperationException or PdfSharpException or
                                           System.Runtime.InteropServices.COMException)
                {
                    throw new InvalidOperationException($"Impossibile allegare \"{attachment.FileName}\": {ex.Message}", ex);
                }

                continue;
            }

            try
            {
                using var stream = new MemoryStream(Convert.FromBase64String(attachment.ContentBase64), writable: false);
                using var source = PdfReader.Open(stream, PdfDocumentOpenMode.Import);
                for (var pageIndex = 0; pageIndex < source.PageCount; pageIndex++)
                {
                    document.AddPage(source.Pages[pageIndex]);
                }
            }
            catch (Exception ex) when (ex is PdfSharpException or InvalidOperationException or FormatException)
            {
                ShowError($"Impossibile allegare \"{attachment.FileName}\": {ex.Message}");
            }
        }
    }

    private void ExportDetailsXlsx_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Esporta dettagli in XLSX",
            Filter = "Cartella di lavoro Excel (*.xlsx)|*.xlsx",
            DefaultExt = ".xlsx",
            AddExtension = true,
            FileName = $"{GetProjectFileBaseName()}.xlsx"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            using var workbook = new XLWorkbook();
            var worksheetNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var inverterIndex = 0; inverterIndex < _project.Inverters.Count; inverterIndex++)
            {
                var inverter = _project.Inverters[inverterIndex];
                var worksheet = workbook.Worksheets.Add(
                    GetUniqueWorksheetName(inverter.Name, worksheetNames));
                var metadata = GetProjectMetadata(inverterIndex);
                var rowNumber = 1;
                foreach (var (label, value) in metadata)
                {
                    worksheet.Cell(rowNumber, 1).Value = label;
                    worksheet.Cell(rowNumber, 1).Style.Font.Bold = true;
                    worksheet.Range(rowNumber, 2, rowNumber, PanelExportHeaders.Length).Merge();
                    worksheet.Cell(rowNumber, 2).Value = value;
                    rowNumber++;
                }

                var batteryLines = GetBatteryDetailLines(inverterIndex);
                if (batteryLines.Count > 0)
                {
                    rowNumber++;
                    worksheet.Cell(rowNumber, 1).Value = "ACCUMULO";
                    worksheet.Cell(rowNumber, 1).Style.Font.Bold = true;
                    rowNumber++;
                    foreach (var line in batteryLines)
                    {
                        worksheet.Range(rowNumber, 1, rowNumber, PanelExportHeaders.Length).Merge();
                        worksheet.Cell(rowNumber, 1).Value = line;
                        rowNumber++;
                    }
                }

                var summaryLines = GetMpptSummaryLines(inverterIndex);
                if (summaryLines.Count > 0)
                {
                    rowNumber++;
                    worksheet.Cell(rowNumber, 1).Value = "RIEPILOGO MPPT";
                    worksheet.Cell(rowNumber, 1).Style.Font.Bold = true;
                    rowNumber++;
                    foreach (var line in summaryLines)
                    {
                        worksheet.Range(rowNumber, 1, rowNumber, PanelExportHeaders.Length).Merge();
                        worksheet.Cell(rowNumber, 1).Value = line;
                        worksheet.Cell(rowNumber, 1).Style.Font.Bold = true;
                        rowNumber++;
                    }
                }

                AddPanelExportRows(
                    worksheet,
                    rowNumber + 1,
                    GetPanelExportRows(inverterIndex));
            }
            workbook.SaveAs(dialog.FileName);
            UpdateStatus($"Dettagli esportati in {System.IO.Path.GetFileName(dialog.FileName)}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ShowError($"Impossibile esportare il file XLSX: {ex.Message}");
        }
    }

    private static byte[] RenderVisualToJpeg(Visual visual, double width, double height)
    {
        var pixelWidth = (int)Math.Ceiling(width * PdfRenderDpi / WpfDipsPerInch);
        var pixelHeight = (int)Math.Ceiling(height * PdfRenderDpi / WpfDipsPerInch);
        var bitmap = new RenderTargetBitmap(
            pixelWidth,
            pixelHeight,
            PdfRenderDpi,
            PdfRenderDpi,
            PixelFormats.Pbgra32);
        bitmap.Render(visual);

        var encoder = new JpegBitmapEncoder { QualityLevel = 95 };
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static void DrawPdfLogo(DrawingContext drawingContext, double pageWidth)
    {
        var logo = (BitmapSource)Application.Current.FindResource("TecNowLogo");
        var logoHeight = PdfLogoWidth * logo.PixelHeight / logo.PixelWidth;
        drawingContext.DrawImage(logo, new Rect(pageWidth - 32 - PdfLogoWidth, 12, PdfLogoWidth, logoHeight));
    }

    private static void AddJpegPage(
        PdfDocument document,
        byte[] jpeg,
        double widthPoints,
        double heightPoints,
        List<(MemoryStream Stream, XImage Image)> images)
    {
        var page = document.AddPage();
        page.Width = XUnit.FromPoint(widthPoints);
        page.Height = XUnit.FromPoint(heightPoints);
        var stream = new MemoryStream(jpeg, writable: false);
        var image = XImage.FromStream(stream);
        images.Add((stream, image));
        using var graphics = XGraphics.FromPdfPage(page);
        graphics.DrawImage(image, 0, 0, widthPoints, heightPoints);
    }

    private static void DisposePdfImages(List<(MemoryStream Stream, XImage Image)> images)
    {
        foreach (var (stream, image) in images)
        {
            image.Dispose();
            stream.Dispose();
        }

        images.Clear();
    }

    private static void SavePdf(PdfDocument document, List<(MemoryStream Stream, XImage Image)> images, string path)
    {
        try
        {
            document.Save(path);
        }
        finally
        {
            DisposePdfImages(images);
        }
    }

    private static void AppendFlowDocumentPages(
        PdfDocument pdfDocument,
        FlowDocument document,
        List<(MemoryStream Stream, XImage Image)> images)
    {
        var pageWidth = A4WidthPoints / PdfPointsPerInch * WpfDipsPerInch;
        var pageHeight = A4HeightPoints / PdfPointsPerInch * WpfDipsPerInch;
        var paginator = ((IDocumentPaginatorSource)document).DocumentPaginator;
        paginator.PageSize = new Size(pageWidth, pageHeight);
        paginator.ComputePageCount();
        for (var pageIndex = 0; pageIndex < paginator.PageCount; pageIndex++)
        {
            var pageVisual = paginator.GetPage(pageIndex).Visual;
            var pageDrawing = new DrawingVisual();
            using (var drawingContext = pageDrawing.RenderOpen())
            {
                var pageBounds = new Rect(0, 0, pageWidth, pageHeight);
                drawingContext.DrawRectangle(Brushes.White, null, pageBounds);
                drawingContext.DrawRectangle(
                    new VisualBrush(pageVisual) { Stretch = Stretch.Fill },
                    null,
                    pageBounds);
                DrawPdfLogo(drawingContext, pageWidth);
            }

            AddJpegPage(
                pdfDocument,
                RenderVisualToJpeg(pageDrawing, pageWidth, pageHeight),
                A4WidthPoints,
                A4HeightPoints,
                images);
        }
    }

    private void AppendDataSummary(PdfDocument pdfDocument, List<(MemoryStream Stream, XImage Image)> images)
    {
        var pageWidth = A4WidthPoints / PdfPointsPerInch * WpfDipsPerInch;
        var pageHeight = A4HeightPoints / PdfPointsPerInch * WpfDipsPerInch;
        var document = new FlowDocument
        {
            FontFamily = new FontFamily("Arial"),
            FontSize = 10,
            PageWidth = pageWidth,
            PageHeight = pageHeight,
            PagePadding = new Thickness(32, PdfHeaderHeight, 32, 32),
            ColumnWidth = pageWidth - 64
        };
        document.Blocks.Add(new Paragraph(new Run("Riepilogo dati"))
        {
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 14),
            KeepWithNext = true
        });

        var sections = GetStandardDataSections().Append(
            ("DATI AGGIUNTIVI", _project.AdditionalData
                .Select(entry => (entry.Dato, entry.Valore)).ToArray()));
        foreach (var (heading, fields) in sections)
        {
            document.Blocks.Add(new Paragraph(new Run(heading))
            {
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 8, 0, 4),
                KeepWithNext = true
            });
            if (fields.Length == 0)
            {
                document.Blocks.Add(new Paragraph(new Run("Nessun dato aggiuntivo."))
                {
                    Margin = new Thickness(0, 0, 0, 4)
                });
                continue;
            }

            foreach (var (label, value) in fields)
            {
                var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 4) };
                paragraph.Inlines.Add(new Run($"{(string.IsNullOrWhiteSpace(label) ? "-" : label)}: ")
                {
                    FontWeight = FontWeights.Bold
                });
                paragraph.Inlines.Add(new Run(string.IsNullOrWhiteSpace(value) ? "-" : value));
                document.Blocks.Add(paragraph);
            }
        }

        AppendFlowDocumentPages(pdfDocument, document, images);
    }

    private void ExportDetailsPdf_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Esporta dettagli in PDF",
            Filter = "Documento PDF (*.pdf)|*.pdf",
            DefaultExt = ".pdf",
            AddExtension = true,
            FileName = $"{GetProjectFileBaseName()}.pdf"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var images = new List<(MemoryStream Stream, XImage Image)>();
        try
        {
            var pageWidth = A4WidthPoints / PdfPointsPerInch * WpfDipsPerInch;
            var pageHeight = A4HeightPoints / PdfPointsPerInch * WpfDipsPerInch;
            var document = new FlowDocument
            {
                FontFamily = new FontFamily("Arial"),
                FontSize = 10,
                PageWidth = pageWidth,
                PageHeight = pageHeight,
                PagePadding = new Thickness(32, PdfHeaderHeight, 32, 32),
                ColumnWidth = pageWidth - 64
            };
            var availableWidth = pageWidth - document.PagePadding.Left - document.PagePadding.Right;
            var columnWidths = new[] { 0.18, 0.12, 0.15, 0.35, 0.2 };
            for (var inverterIndex = 0; inverterIndex < _project.Inverters.Count; inverterIndex++)
            {
                var inverter = _project.Inverters[inverterIndex];
                var title = new Paragraph(new Run($"Dettagli pannelli FV Cad - {inverter.Name}"))
                {
                    FontSize = 16,
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 0, 0, 14),
                    BreakPageBefore = inverterIndex > 0
                };
                document.Blocks.Add(title);

                var metadataParagraph = new Paragraph
                {
                    Margin = new Thickness(0, 0, 0, 14),
                    LineHeight = 16
                };
                foreach (var (label, value) in GetProjectMetadata(inverterIndex))
                {
                    metadataParagraph.Inlines.Add(new Run($"{label}: ") { FontWeight = FontWeights.Bold });
                    metadataParagraph.Inlines.Add(new Run(value));
                    metadataParagraph.Inlines.Add(new LineBreak());
                }

                document.Blocks.Add(metadataParagraph);

                var batteryLines = GetBatteryDetailLines(inverterIndex);
                if (batteryLines.Count > 0)
                {
                    document.Blocks.Add(new Paragraph(new Run("ACCUMULO"))
                    {
                        FontWeight = FontWeights.Bold,
                        Margin = new Thickness(0, 0, 0, 6)
                    });
                    var batteryParagraph = new Paragraph
                    {
                        Margin = new Thickness(0, 0, 0, 14),
                        LineHeight = 16
                    };
                    foreach (var line in batteryLines)
                    {
                        batteryParagraph.Inlines.Add(new Run(line));
                        batteryParagraph.Inlines.Add(new LineBreak());
                    }

                    document.Blocks.Add(batteryParagraph);
                }

                var summaryLines = GetMpptSummaryLines(inverterIndex);
                if (summaryLines.Count > 0)
                {
                    document.Blocks.Add(new Paragraph(new Run("RIEPILOGO MPPT"))
                    {
                        FontWeight = FontWeights.Bold,
                        Margin = new Thickness(0, 0, 0, 6)
                    });
                    var summaryParagraph = new Paragraph
                    {
                        Margin = new Thickness(0, 0, 0, 14),
                        LineHeight = 16
                    };
                    foreach (var line in summaryLines)
                    {
                        summaryParagraph.Inlines.Add(new Run(line) { FontWeight = FontWeights.Bold });
                        summaryParagraph.Inlines.Add(new LineBreak());
                    }

                    document.Blocks.Add(summaryParagraph);
                }

                var table = new Table
                {
                    CellSpacing = 0,
                    BorderBrush = Brushes.LightGray,
                    BorderThickness = new Thickness(0.5)
                };
                foreach (var width in columnWidths)
                {
                    table.Columns.Add(new TableColumn { Width = new GridLength(availableWidth * width) });
                }

                var headerGroup = new TableRowGroup();
                var headerRow = new TableRow();
                foreach (var header in PanelExportHeaders)
                {
                    headerRow.Cells.Add(new TableCell(new Paragraph(new Run(header)))
                    {
                        Background = new SolidColorBrush(Color.FromRgb(37, 99, 160)),
                        Foreground = Brushes.White,
                        FontWeight = FontWeights.Bold,
                        Padding = new Thickness(6, 5, 6, 5),
                        BorderBrush = Brushes.LightGray,
                        BorderThickness = new Thickness(0.5)
                    });
                }

                headerGroup.Rows.Add(headerRow);
                table.RowGroups.Add(headerGroup);
                var bodyGroup = new TableRowGroup();
                foreach (var row in GetPanelExportRows(inverterIndex))
                {
                    var tableRow = new TableRow();
                    if (row.IsBlank)
                    {
                        tableRow.Cells.Add(new TableCell(new Paragraph(new Run(" ")))
                        {
                            Padding = new Thickness(0, 4, 0, 4),
                            BorderThickness = new Thickness(0)
                        });
                        tableRow.Cells[0].ColumnSpan = PanelExportHeaders.Length;
                        bodyGroup.Rows.Add(tableRow);
                        continue;
                    }

                    var cells = new[]
                    {
                        row.Label,
                        row.Mppt?.ToString(CultureInfo.CurrentCulture) ?? "",
                        row.PanelNumber?.ToString(CultureInfo.CurrentCulture) ?? "",
                        row.SerialNumber,
                        row.Power?.ToString("0.##", CultureInfo.CurrentCulture) ?? ""
                    };
                    for (var column = 0; column < cells.Length; column++)
                    {
                        tableRow.Cells.Add(new TableCell(new Paragraph(new Run(cells[column])))
                        {
                            Padding = new Thickness(6, 4, 6, 4),
                            BorderBrush = Brushes.LightGray,
                            BorderThickness = new Thickness(0.5),
                            Background = bodyGroup.Rows.Count % 2 == 0
                                ? Brushes.White
                                : new SolidColorBrush(Color.FromRgb(242, 246, 250))
                        });
                    }

                    bodyGroup.Rows.Add(tableRow);
                }

                table.RowGroups.Add(bodyGroup);
                document.Blocks.Add(table);
            }

            using var pdfDocument = new PdfDocument();
            pdfDocument.Info.Title = $"{GetProjectFileBaseName()} - Dettagli";
            AppendFlowDocumentPages(pdfDocument, document, images);
            AppendAttachments(pdfDocument, images);
            AppendDataSummary(pdfDocument, images);
            SavePdf(pdfDocument, images, dialog.FileName);
            UpdateStatus($"Dettagli esportati in {System.IO.Path.GetFileName(dialog.FileName)}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or PdfSharpException)
        {
            DisposePdfImages(images);
            ShowError($"Impossibile esportare i dettagli in PDF: {ex.Message}");
        }
    }

    private void ExportPdf_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Esporta layout in PDF",
            Filter = "Documento PDF (*.pdf)|*.pdf",
            DefaultExt = ".pdf",
            AddExtension = true,
            FileName = $"{GetProjectFileBaseName()}_Layout.pdf"
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var images = new List<(MemoryStream Stream, XImage Image)>();
        try
        {
            var pageWidth = A4HeightPoints / PdfPointsPerInch * WpfDipsPerInch;
            var pageHeight = A4WidthPoints / PdfPointsPerInch * WpfDipsPerInch;
            using var pdfDocument = new PdfDocument();
            pdfDocument.Info.Title = $"{GetProjectFileBaseName()}_Layout";
            var previousInverterIndex = _project.ActiveInverterIndex;
            var previousSelection = _selectedPanelIds.ToArray();
            try
            {
                _selectedPanelIds.Clear();
                for (var inverterIndex = 0; inverterIndex < _project.Inverters.Count; inverterIndex++)
                {
                    _project.ActiveInverterIndex = inverterIndex;
                    RenderWorkspace();
                    WorkspaceCanvas.UpdateLayout();
                    var drawingAreaWidth = WorkspaceCanvas.Width;
                    var drawingAreaHeight = WorkspaceCanvas.Height;
                    var printVisual = new DrawingVisual();
                    using (var drawingContext = printVisual.RenderOpen())
                    {
                        var pageRect = new Rect(0, 0, pageWidth, pageHeight);
                        drawingContext.DrawRectangle(Brushes.White, null, pageRect);
                        var cartoucheWidth = Math.Min(560, pageWidth - 16);
                        var cartoucheHeight = 174;
                        var cartoucheLeft = pageWidth - cartoucheWidth - 8;
                        var cartoucheTop = pageHeight - cartoucheHeight - 8;
                        var layoutRect = new Rect(0, PdfHeaderHeight, pageWidth, Math.Max(1, cartoucheTop - PdfHeaderHeight - 8));
                        drawingContext.DrawRectangle(
                            new VisualBrush(WorkspaceCanvas)
                            {
                                Viewbox = new Rect(0, 0, drawingAreaWidth, drawingAreaHeight),
                                ViewboxUnits = BrushMappingMode.Absolute,
                                Stretch = Stretch.Uniform,
                                AlignmentX = AlignmentX.Center,
                                AlignmentY = AlignmentY.Center
                            },
                            null,
                            layoutRect);
                        DrawPdfLogo(drawingContext, pageWidth);
                        DrawProjectCartouche(
                            drawingContext,
                            cartoucheLeft,
                            cartoucheTop,
                            cartoucheWidth,
                            cartoucheHeight,
                            inverterIndex);
                    }

                    AddJpegPage(
                        pdfDocument,
                        RenderVisualToJpeg(printVisual, pageWidth, pageHeight),
                        A4HeightPoints,
                        A4WidthPoints,
                        images);
                }
            }
            finally
            {
                _project.ActiveInverterIndex = previousInverterIndex;
                _selectedPanelIds.Clear();
                foreach (var panelId in previousSelection)
                {
                    _selectedPanelIds.Add(panelId);
                }

                RenderWorkspace();
            }

            AppendAttachments(pdfDocument, images);
            AppendDataSummary(pdfDocument, images);
            SavePdf(pdfDocument, images, dialog.FileName);
            UpdateStatus($"Layout esportato in {System.IO.Path.GetFileName(dialog.FileName)}.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or PdfSharpException)
        {
            DisposePdfImages(images);
            ShowError($"Impossibile esportare il layout in PDF: {ex.Message}");
        }
    }

    private void DrawProjectCartouche(
        DrawingContext drawingContext,
        double left,
        double top,
        double width,
        double height,
        int inverterIndex)
    {
        var metadata = GetCartoucheMetadata(inverterIndex);
        var rowCount = (metadata.Length + 1) / 2;
        var borderPen = new Pen(Brushes.Black, 1);
        drawingContext.DrawRectangle(Brushes.White, borderPen, new Rect(left, top, width, height));
        drawingContext.DrawLine(borderPen, new Point(left + width / 2, top), new Point(left + width / 2, top + height));
        for (var row = 1; row < rowCount; row++)
        {
            drawingContext.DrawLine(
                borderPen,
                new Point(left, top + height * row / rowCount),
                new Point(left + width, top + height * row / rowCount));
        }

        var cellWidth = width / 2;
        var cellHeight = height / rowCount;

        for (var index = 0; index < metadata.Length; index++)
        {
            var cellLeft = left + index % 2 * cellWidth;
            var cellTop = top + index / 2 * cellHeight;
            var label = new FormattedText(
                metadata[index].Label,
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                new Typeface("Arial"),
                7,
                Brushes.DimGray,
                1)
            {
                MaxTextWidth = cellWidth - 8,
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis
            };
            var value = new FormattedText(
                metadata[index].Value,
                CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                new Typeface("Arial"),
                9,
                Brushes.Black,
                1)
            {
                MaxTextWidth = cellWidth - 8,
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis
            };
            drawingContext.DrawText(label, new Point(cellLeft + 4, cellTop + 3));
            drawingContext.DrawText(value, new Point(cellLeft + 4, cellTop + 15));
        }
    }
}
