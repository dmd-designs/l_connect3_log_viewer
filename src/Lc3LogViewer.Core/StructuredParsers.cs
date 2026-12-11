using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace Lc3LogViewer.Core;

public static class EvtxLogReader
{
    public static IReadOnlyList<LogEntry> Read(string path, string relative)
    {
        var entries = new List<LogEntry>();
        using var reader = new EventLogReader(path, PathType.FilePath);
        while (reader.ReadEvent() is { } record)
        {
            using (record)
            {
                string message;
                try
                {
                    message = record.FormatDescription() ?? "";
                }
                catch (EventLogException)
                {
                    message = "";
                }

                message = message.Trim().Trim('\0');
                if (message.Length == 0)
                    message = $"(event {record.Id})";

                var level = TextUtil.NormalizeLevel(record.LevelDisplayName);
                if (string.IsNullOrWhiteSpace(record.LevelDisplayName))
                    level = LevelFromNumber(record.Level);

                entries.Add(new LogEntry
                {
                    Timestamp = record.TimeCreated == null
                        ? null
                        : new DateTimeOffset(DateTime.SpecifyKind(record.TimeCreated.Value, DateTimeKind.Local)),
                    Level = level,
                    LevelRank = TextUtil.LevelRank(level),
                    Source = "Event log",
                    Logger = record.ProviderName,
                    ProcessId = record.ProcessId == null ? null : (int)record.ProcessId.Value,
                    ThreadId = record.ThreadId == null ? null : (int)record.ThreadId.Value,
                    Message = message,
                    Details = $"Event {record.Id} · {record.LogName} · {record.MachineName}",
                    File = relative
                });
            }
        }

        return entries;
    }

    private static string LevelFromNumber(byte? level) => level switch
    {
        1 => "Fatal",
        2 => "Error",
        3 => "Warning",
        5 => "Verbose",
        _ => "Information"
    };
}

public static class HwInfoParser
{
    public static (ComputerInfo Computer, IReadOnlyList<ReportRow> Rows) ReadReport(string path)
    {
        var xml = File.ReadAllText(path).Replace("\0", "");
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            CheckCharacters = false
        };
        using var reader = XmlReader.Create(new StringReader(xml), settings);
        var document = XDocument.Load(reader);
        var rows = new List<ReportRow>();
        if (document.Root != null)
            Walk(document.Root, "", rows);

        string? Find(string entry) => rows.FirstOrDefault(row => row.Name == entry)?.Value;
        var bios = Find("BIOS Version");
        var biosDate = Find("BIOS Date");
        var drives = rows.Where(row => row.Name == "Drive Model").Select(row => row.Value).Distinct().ToList();

        var computer = new ComputerInfo
        {
            Name = Find("Computer Name"),
            OperatingSystem = Find("Operating System"),
            Cpu = Find("CPU Brand Name") ?? Find("Processor Name"),
            Motherboard = Find("Motherboard Model"),
            Chipset = Find("Motherboard Chipset"),
            Bios = bios == null ? biosDate : biosDate == null ? bios : $"{bios} ({biosDate})",
            Memory = Find("Total Memory Size"),
            Gpu = Find("Video Chipset"),
            GpuCard = Find("Video Card"),
            VideoMemory = Find("Video Memory"),
            Drives = drives
        };
        return (computer, rows);
    }

    public static IReadOnlyList<SensorReading> ReadSensors(string json)
    {
        using var document = JsonDocument.Parse(json);
        var readings = new List<SensorReading>();
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            return readings;

        foreach (var sensor in document.RootElement.EnumerateArray())
        {
            var group = sensor.TryGetProperty("Name", out var name) ? name.GetString() ?? "Sensor" : "Sensor";
            if (!sensor.TryGetProperty("SensorValues", out var values) || values.ValueKind != JsonValueKind.Object)
                continue;

            foreach (var category in values.EnumerateObject())
            {
                if (category.Value.ValueKind != JsonValueKind.Array)
                    continue;
                var categoryName = CategoryLabel(category.Name);
                foreach (var reading in category.Value.EnumerateArray())
                {
                    var readingName = reading.TryGetProperty("ReadingLocationName", out var rn)
                        ? rn.GetString() ?? ""
                        : "";
                    if (readingName.Length == 0)
                        continue;
                    var valid = reading.TryGetProperty("IsValid", out var validElement) &&
                                validElement.ValueKind == JsonValueKind.Number &&
                                validElement.TryGetInt32(out var validNumber) &&
                                validNumber == 1;
                    var number = reading.TryGetProperty("Value", out var valueElement) &&
                                 valueElement.ValueKind == JsonValueKind.Number
                        ? valueElement.GetDouble()
                        : 0;
                    var unit = reading.TryGetProperty("Unit", out var unitElement) ? unitElement.GetString() ?? "" : "";
                    readings.Add(new SensorReading
                    {
                        Group = group,
                        Category = categoryName,
                        Name = readingName,
                        ValueText = TextUtil.FormatNumber(number),
                        Unit = unit,
                        IsValid = valid
                    });
                }
            }
        }

        return readings;
    }

    private static string CategoryLabel(string raw)
    {
        var text = raw.StartsWith("READING_", StringComparison.Ordinal) ? raw["READING_".Length..] : raw;
        return text.Replace('_', ' ');
    }

    private static void Walk(XElement element, string path, List<ReportRow> rows)
    {
        var nodeName = element.Element("NodeName")?.Value?.Trim();
        var here = string.IsNullOrEmpty(nodeName)
            ? path
            : path.Length == 0 ? nodeName : path + " / " + nodeName;

        foreach (var property in element.Elements("Property"))
        {
            var entry = property.Element("Entry")?.Value?.Trim();
            var description = property.Element("Description")?.Value?.Trim();
            if (string.IsNullOrEmpty(entry) || string.IsNullOrEmpty(description))
                continue;
            rows.Add(new ReportRow { Section = here.Length == 0 ? "System" : here, Name = entry, Value = description });
        }

        foreach (var child in element.Elements())
        {
            var local = child.Name.LocalName;
            if (local is "Property" or "NodeName" or "Entry" or "Description" or "PropertyType")
                continue;
            if (local == "SubNodes")
            {
                foreach (var inner in child.Elements())
                    Walk(inner, here, rows);
                continue;
            }

            Walk(child, here, rows);
        }
    }
}

public static class StructuredReader
{
    public static void ReadMetadata(string json, SoftwareInfoBuilder software, List<ControllerInfo> controllers, List<UsbDeviceInfo> usb, List<PnpDeviceInfo> pnp)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        software.Version = StringProp(root, "Version");
        software.Locale ??= StringProp(root, "CurrentLocale");
        software.TimeZoneId = StringProp(root, "TimeZoneId");
        software.OsName = StringProp(root, "OSName");
        software.OsVersion = StringProp(root, "OSVersionString") ?? StringProp(root, "OSVersion");
        software.CreatedAt = root.TryGetProperty("CreatedAt", out var created) && created.ValueKind == JsonValueKind.String &&
                              DateTimeOffset.TryParse(created.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var createdAt)
            ? createdAt
            : null;
        if (root.TryGetProperty("DotNetFrameworkVersions", out var dotnet) && dotnet.ValueKind == JsonValueKind.Array)
            software.DotNet = string.Join("; ", dotnet.EnumerateArray().Select(item => item.GetString()).Where(item => !string.IsNullOrWhiteSpace(item)));

        if (root.TryGetProperty("Controllers", out var controllerArray))
        {
            foreach (var controller in controllerArray.EnumerateArray())
            {
                var type = StringProp(controller, "Type") ?? "Controller";
                var path = StringProp(controller, "DevicePath") ?? "";
                controllers.Add(new ControllerInfo
                {
                    Type = type,
                    DisplayName = TextUtil.SplitWords(type),
                    Version = StringProp(controller, "Version") ?? "",
                    DevicePath = path,
                    FolderId = path.Length == 0 ? null : TextUtil.Md5Hex(path)
                });
            }
        }

        if (root.TryGetProperty("Devices", out var devices))
        {
            foreach (var device in devices.EnumerateArray())
            {
                usb.Add(new UsbDeviceInfo
                {
                    Name = StringProp(device, "Name") ?? "USB device",
                    DeviceId = StringProp(device, "DeviceID") ?? "",
                    Description = StringProp(device, "Description"),
                    Manufacturer = StringProp(device, "Manufacturer")
                });
            }
        }

        if (!root.TryGetProperty("RawDeviceInfos", out var raw) || raw.ValueKind != JsonValueKind.Array)
            return;

        foreach (var device in raw.EnumerateArray())
        {
            var properties = new List<Fact>();
            string? friendly = null;
            if (device.TryGetProperty("Properties", out var props))
            {
                var index = 0;
                foreach (var property in props.EnumerateArray())
                {
                    var encoded = StringProp(property, "Value");
                    if (string.IsNullOrWhiteSpace(encoded))
                        continue;
                    var decoded = TextUtil.TryDecodeUtf16Base64(encoded) ?? encoded;
                    if (friendly == null && decoded.Length is > 1 and < 120 && !decoded.Contains("VID_", StringComparison.OrdinalIgnoreCase) && !decoded.Contains('\\'))
                        friendly = decoded;
                    properties.Add(new Fact { Label = $"Property {index}", Value = decoded });
                    index++;
                }
            }

            var instance = StringProp(device, "InstanceId") ?? "";
            int? parent = device.TryGetProperty("Parent", out var parentElement) && parentElement.ValueKind == JsonValueKind.Number && parentElement.TryGetInt32(out var parentNumber) && parentNumber >= 0
                ? parentNumber
                : null;
            pnp.Add(new PnpDeviceInfo
            {
                InstanceId = instance,
                DisplayName = friendly ?? instance,
                Number = device.TryGetProperty("Number", out var number) && number.TryGetInt32(out var n) ? n : 0,
                Parent = parent,
                Properties = properties
            });
        }
    }

    public static (List<SettingItem> Settings, List<SettingItem> SensorIds, int? TemperatureUnit, int? ServicePort) ReadSettings(string json)
    {
        using var document = JsonDocument.Parse(json);
        var settings = new List<SettingItem>();
        var sensorIds = new List<SettingItem>();
        int? temperature = null;
        int? port = null;
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            return (settings, sensorIds, temperature, port);

        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (property.NameEquals("SensorMapping") && property.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (var sensor in property.Value.EnumerateObject())
                    sensorIds.Add(new SettingItem { Label = TextUtil.SplitWords(sensor.Name), Value = Scalar(sensor.Value) });
                continue;
            }

            if (property.NameEquals("TemperatureUnit") && property.Value.TryGetInt32(out var unit))
                temperature = unit;
            if (property.NameEquals("ServicePort") && property.Value.TryGetInt32(out var servicePort))
                port = servicePort;

            settings.Add(new SettingItem
            {
                Label = TextUtil.SplitWords(property.Name),
                Value = FormatSetting(property.Name, property.Value)
            });
        }

        return (settings, sensorIds, temperature, port);
    }

    private static string FormatSetting(string name, JsonElement value)
    {
        if (name == "TemperatureUnit" && value.TryGetInt32(out var unit))
            return unit switch { 0 => "Celsius", 1 => "Fahrenheit", _ => unit.ToString(CultureInfo.InvariantCulture) };
        if (value.ValueKind is JsonValueKind.True)
            return "Yes";
        if (value.ValueKind is JsonValueKind.False)
            return "No";
        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString() ?? "";
            return text.Length == 0 ? "—" : text;
        }

        if (value.ValueKind == JsonValueKind.Array)
            return string.Join(", ", value.EnumerateArray().Select(Scalar));
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("X", out var x) && value.TryGetProperty("Y", out var y))
            return $"{Scalar(x)}, {Scalar(y)}";
        return Scalar(value);
    }

    private static string Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.True => "Yes",
        JsonValueKind.False => "No",
        JsonValueKind.Null => "—",
        JsonValueKind.Number => value.GetRawText(),
        _ => value.GetRawText()
    };

    private static string? StringProp(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

public sealed class SoftwareInfoBuilder
{
    public string? Version { get; set; }
    public string? DetailedVersion { get; set; }
    public string? Locale { get; set; }
    public string? TimeZoneId { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public string? OsName { get; set; }
    public string? OsVersion { get; set; }
    public string? DotNet { get; set; }
    public int? ServicePort { get; set; }
    public DateTimeOffset? FirstLog { get; set; }
    public DateTimeOffset? LastLog { get; set; }
    public string? CpuMaxClock { get; set; }

    public SoftwareInfo Build() => new()
    {
        Version = Version,
        DetailedVersion = DetailedVersion,
        Locale = Locale,
        TimeZoneId = TimeZoneId,
        CreatedAt = CreatedAt,
        OsName = OsName,
        OsVersion = OsVersion,
        DotNet = DotNet,
        ServicePort = ServicePort,
        FirstLog = FirstLog,
        LastLog = LastLog
    };
}
