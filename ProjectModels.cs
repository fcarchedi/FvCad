using System.Text.Json.Serialization;

namespace FvCad;

public sealed class ProjectData
{
    public string? CreatedWithVersion { get; set; }
    public string? LastSavedWithVersion { get; set; }
    public string NomeProgetto { get; set; } = "";
    public DateTime DataProgetto { get; set; } = DateTime.Today;
    public string CommittenteCliente { get; set; } = "";
    public string IndirizzoCantiere { get; set; } = "";
    public string Referente { get; set; } = "";
    public string ContattoReferente { get; set; } = "";
    public string CodicePod { get; set; } = "";
    public int NumeroInverter { get; set; } = 1;
    public string TipologiaImpianto { get; set; } = "Nuovo";
    public DateTime? DataInizioLavori { get; set; }
    public DateTime? DataFineLavori { get; set; }
    public List<InverterData> Inverters { get; set; } = [];
    public List<AttachmentData> Attachments { get; set; } = [];
    public List<AdditionalDataEntry> AdditionalData { get; set; } = [];

    [JsonIgnore]
    public int ActiveInverterIndex { get; set; }

    [JsonIgnore]
    private InverterData ActiveInverter => Inverters[ActiveInverterIndex];

    [JsonIgnore]
    public int MpptCount { get => ActiveInverter.MpptCount; set => ActiveInverter.MpptCount = value; }
    [JsonIgnore]
    public int Rows { get => ActiveInverter.Rows; set => ActiveInverter.Rows = value; }
    [JsonIgnore]
    public int Columns { get => ActiveInverter.Columns; set => ActiveInverter.Columns = value; }
    [JsonIgnore]
    public double DefaultWidth { get => ActiveInverter.DefaultWidth; set => ActiveInverter.DefaultWidth = value; }
    [JsonIgnore]
    public double DefaultHeight { get => ActiveInverter.DefaultHeight; set => ActiveInverter.DefaultHeight = value; }
    [JsonIgnore]
    public double DefaultPower { get => ActiveInverter.DefaultPower; set => ActiveInverter.DefaultPower = value; }
    [JsonIgnore]
    public List<PanelData> Panels { get => ActiveInverter.Panels; set => ActiveInverter.Panels = value; }
    [JsonIgnore]
    public List<NetData> Nets { get => ActiveInverter.Nets; set => ActiveInverter.Nets = value; }
}

public sealed record AdditionalDataEntry
{
    public string Dato { get; set; } = "";
    public string Valore { get; set; } = "";
}

public sealed class InverterData
{
    public string Name { get; set; } = "";
    public string Brand { get; set; } = "";
    public string Model { get; set; } = "";
    public double NominalPowerKw { get; set; }
    public string SerialNumber { get; set; } = "";
    public bool HasAccumulo { get; set; }
    public List<BmsData> BmsList { get; set; } = [];
    public List<BatteryModuleData> BatteriesWithoutBms { get; set; } = [];
    public int MpptCount { get; set; } = 2;
    public int Rows { get; set; } = 2;
    public int Columns { get; set; } = 4;
    public double DefaultWidth { get; set; } = 113;
    public double DefaultHeight { get; set; } = 210;
    public double DefaultPower { get; set; } = 500;
    public List<PanelData> Panels { get; set; } = [];
    public List<NetData> Nets { get; set; } = [];
}

public sealed class BmsData
{
    public string Brand { get; set; } = "";
    public string Model { get; set; } = "";
    public string SerialNumber { get; set; } = "";
    public List<BatteryModuleData> Batteries { get; set; } = [];
}

public sealed class BatteryModuleData
{
    public string Brand { get; set; } = "";
    public string Model { get; set; } = "";
    public double PowerKw { get; set; }
    public string SerialNumber { get; set; } = "";
}

public sealed class PanelData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Label { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 113;
    public double Height { get; set; } = 210;
    public int? Mppt { get; set; }
    public double Power { get; set; }
    public string SerialNumber { get; set; } = "";
}

public sealed class NetData
{
    public int Mppt { get; set; }
    public List<string> PanelIds { get; set; } = [];
}

public sealed class AttachmentData
{
    public string FileName { get; set; } = "";
    public string ContentBase64 { get; set; } = "";
}
