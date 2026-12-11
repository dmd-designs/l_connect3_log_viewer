namespace Lc3LogViewer.Core;

public sealed class LogBundle
{
    public required string RootPath { get; init; }
    public required string SourcePath { get; init; }
    public SoftwareInfo Software { get; init; } = new();
    public ComputerInfo Computer { get; init; } = new();
    public IReadOnlyList<ControllerInfo> Controllers { get; init; } = [];
    public IReadOnlyList<UsbDeviceInfo> UsbDevices { get; init; } = [];
    public IReadOnlyList<PnpDeviceInfo> PnpDevices { get; init; } = [];
    public IReadOnlyList<SettingItem> CommonSettings { get; init; } = [];
    public IReadOnlyList<SettingItem> AppSettings { get; init; } = [];
    public IReadOnlyList<SettingItem> ServiceSettings { get; init; } = [];
    public IReadOnlyList<SettingItem> StoredSensorIds { get; init; } = [];
    public IReadOnlyList<SensorAssignment> SensorAssignments { get; init; } = [];
    public IReadOnlyList<SensorReading> Sensors { get; init; } = [];
    public IReadOnlyList<ReportRow> ReportRows { get; init; } = [];
    public IReadOnlyList<DeviceGroup> DeviceGroups { get; init; } = [];
    public IReadOnlyList<ProfileDocument> Profiles { get; init; } = [];
    public IReadOnlyList<LogEntry> Entries { get; init; } = [];
    public IReadOnlyList<string> Warnings { get; init; } = [];
    public int TemperatureUnit { get; init; } = -1;
}

public sealed class SoftwareInfo
{
    public string? Version { get; init; }
    public string? DetailedVersion { get; init; }
    public string? Locale { get; init; }
    public string? TimeZoneId { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public string? OsName { get; init; }
    public string? OsVersion { get; init; }
    public string? DotNet { get; init; }
    public int? ServicePort { get; init; }
    public DateTimeOffset? FirstLog { get; init; }
    public DateTimeOffset? LastLog { get; init; }
}

public sealed class ComputerInfo
{
    public string? Name { get; init; }
    public string? OperatingSystem { get; init; }
    public string? Cpu { get; init; }
    public string? Motherboard { get; init; }
    public string? Chipset { get; init; }
    public string? Bios { get; init; }
    public string? Memory { get; init; }
    public string? Gpu { get; init; }
    public string? GpuCard { get; init; }
    public string? VideoMemory { get; init; }
    public string? CpuMaxClock { get; init; }
    public IReadOnlyList<string> Drives { get; init; } = [];
}

public sealed class ControllerInfo
{
    public required string Type { get; init; }
    public required string DisplayName { get; init; }
    public required string Version { get; init; }
    public required string DevicePath { get; init; }
    public string? FolderId { get; init; }
}

public sealed class UsbDeviceInfo
{
    public required string Name { get; init; }
    public required string DeviceId { get; init; }
    public string? Description { get; init; }
    public string? Manufacturer { get; init; }
}

public sealed class PnpDeviceInfo
{
    public required string InstanceId { get; init; }
    public string DisplayName { get; init; } = "";
    public int Number { get; init; }
    public int? Parent { get; init; }
    public IReadOnlyList<Fact> Properties { get; init; } = [];
}

public sealed class Fact
{
    public required string Label { get; init; }
    public required string Value { get; init; }
}

public sealed class SettingItem
{
    public required string Label { get; init; }
    public required string Value { get; init; }
}

public sealed class SensorAssignment
{
    public required string Role { get; init; }
    public required string Sensor { get; init; }
}

public sealed class SensorReading
{
    public required string Group { get; init; }
    public required string Category { get; init; }
    public required string Name { get; init; }
    public string ValueText { get; init; } = "";
    public string Unit { get; init; } = "";
    public bool IsValid { get; init; }
}

public sealed class ReportRow
{
    public required string Section { get; init; }
    public required string Name { get; init; }
    public required string Value { get; init; }
}

public sealed class DeviceGroup
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string Subtitle { get; init; } = "";
    public IReadOnlyList<DeviceRecord> Records { get; init; } = [];
}

public sealed class DeviceRecord
{
    public required string Title { get; init; }
    public string? DeviceId { get; init; }
    public IReadOnlyList<Fact> Facts { get; init; } = [];
    public IReadOnlyList<CurveTable> Curves { get; init; } = [];
    public IReadOnlyList<ColorChip> Colors { get; init; } = [];
    public string PrettyJson { get; init; } = "";
}

public sealed class CurveTable
{
    public required string Title { get; init; }
    public string Subtitle { get; init; } = "";
    public string TemperatureHeader { get; init; } = "Temperature";
    public string SpeedHeader { get; init; } = "Speed";
    public IReadOnlyList<CurvePoint> Points { get; init; } = [];
}

public sealed class CurvePoint
{
    public string TemperatureText { get; init; } = "";
    public string SpeedText { get; init; } = "";
}

public sealed class ColorChip
{
    public required string Label { get; init; }
    public required string Hex { get; init; }
}

public sealed class ProfileDocument
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public string Subtitle { get; init; } = "";
    public IReadOnlyList<Fact> Facts { get; init; } = [];
    public IReadOnlyList<ProfileGroup> Groups { get; init; } = [];
    public IReadOnlyList<EffectSetting> Effects { get; init; } = [];
    public string PrettyJson { get; init; } = "";
}

public sealed class ProfileGroup
{
    public required string Title { get; init; }
    public string SelectedPreset { get; init; } = "";
    public string Presets { get; init; } = "";
    public IReadOnlyList<Fact> Facts { get; init; } = [];
    public IReadOnlyList<CurveTable> ActiveCurves { get; init; } = [];
    public IReadOnlyList<CurveTable> AllCurves { get; init; } = [];
}

public sealed class EffectSetting
{
    public required string Name { get; init; }
    public bool IsSelected { get; init; }
    public IReadOnlyList<Fact> Facts { get; init; } = [];
    public IReadOnlyList<ColorChip> Colors { get; init; } = [];
}

public sealed class LogEntry
{
    public DateTimeOffset? Timestamp { get; init; }
    public required string Level { get; init; }
    public required string Source { get; init; }
    public string? Logger { get; init; }
    public int? ProcessId { get; init; }
    public int? ThreadId { get; init; }
    public required string Message { get; init; }
    public string? Exception { get; init; }
    public string? Details { get; init; }
    public required string File { get; init; }
    public int LevelRank { get; init; }
}

public readonly record struct LoadProgress(string Message);
