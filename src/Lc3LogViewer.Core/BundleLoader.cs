using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Lc3LogViewer.Core;

public static class BundleLoader
{
    private static readonly Regex VersionLine = new(@"L-Connect 3 version:\s*(?<v>\S+)", RegexOptions.Compiled);
    private static readonly Regex LocaleLine = new(@"^Locale:\s*(?<l>[^,]+)", RegexOptions.Compiled);
    private static readonly Regex SensorLine = new(@"\[HWiNFO\] Set sensor setting '(?<role>[^']+)':\s*(?<sensor>.+)$", RegexOptions.Compiled);
    private static readonly Regex ClockLine = new(@"\[HWiNFO\] CPUMaxClock:\s*(?<v>.+)$", RegexOptions.Compiled);

    public static Task<LogBundle> LoadAsync(string path, IProgress<LoadProgress>? progress = null, CancellationToken cancellationToken = default) =>
        Task.Run(() => Load(path, progress, cancellationToken), cancellationToken);

    public static LogBundle Load(string path, IProgress<LoadProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Choose an L-Connect 3 log folder or zip.", nameof(path));

        var source = Path.GetFullPath(path);
        string root;
        if (File.Exists(source) && source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            progress?.Report(new LoadProgress("Extracting zip…"));
            root = ExtractZip(source);
        }
        else if (Directory.Exists(source))
        {
            root = FindRoot(source);
        }
        else
        {
            throw new FileNotFoundException("That path is not a folder or a zip export.", source);
        }

        var warnings = new List<string>();
        var software = new SoftwareInfoBuilder();
        var controllers = new List<ControllerInfo>();
        var usb = new List<UsbDeviceInfo>();
        var pnp = new List<PnpDeviceInfo>();
        var temperatureUnit = -1;

        var metadataPath = Path.Combine(root, "metadata.json");
        if (File.Exists(metadataPath))
        {
            progress?.Report(new LoadProgress("Reading system metadata…"));
            try
            {
                StructuredReader.ReadMetadata(File.ReadAllText(metadataPath), software, controllers, usb, pnp);
            }
            catch (Exception ex)
            {
                warnings.Add($"metadata.json: {ex.Message}");
            }
        }
        else
        {
            warnings.Add("metadata.json was not in this export.");
        }

        var zone = ResolveZone(software.TimeZoneId);
        var (common, appSettings, serviceSettings, sensorIds, unit) = ReadSettingFiles(root, software, warnings);
        temperatureUnit = unit;

        ComputerInfo computer = new();
        IReadOnlyList<ReportRow> report = [];
        var reportPath = Path.Combine(root, "hwinfo-report.xml");
        if (File.Exists(reportPath))
        {
            progress?.Report(new LoadProgress("Reading HWiNFO report…"));
            try
            {
                (computer, report) = HwInfoParser.ReadReport(reportPath);
            }
            catch (Exception ex)
            {
                warnings.Add($"hwinfo-report.xml: {ex.Message}");
            }
        }

        IReadOnlyList<SensorReading> sensors = [];
        var sensorPath = Path.Combine(root, "hwinfo-sensors.json");
        if (File.Exists(sensorPath))
        {
            progress?.Report(new LoadProgress("Reading HWiNFO sensors…"));
            try
            {
                sensors = HwInfoParser.ReadSensors(File.ReadAllText(sensorPath));
            }
            catch (Exception ex)
            {
                warnings.Add($"hwinfo-sensors.json: {ex.Message}");
            }
        }

        var deviceGroups = ReadDevices(root, controllers, temperatureUnit, progress, warnings);
        var profiles = ReadProfiles(root, controllers, temperatureUnit, progress, warnings);
        var entries = ReadLogs(root, zone, software, progress, warnings, cancellationToken);

        var assignments = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var sensorMatch = SensorLine.Match(entry.Message);
            if (sensorMatch.Success)
                assignments[sensorMatch.Groups["role"].Value] = sensorMatch.Groups["sensor"].Value.Trim();
            var clockMatch = ClockLine.Match(entry.Message);
            if (clockMatch.Success)
                software.CpuMaxClock = clockMatch.Groups["v"].Value.Trim();
            var versionMatch = VersionLine.Match(entry.Message);
            if (versionMatch.Success)
                software.DetailedVersion = versionMatch.Groups["v"].Value;
            var localeMatch = LocaleLine.Match(entry.Message);
            if (localeMatch.Success)
                software.Locale = localeMatch.Groups["l"].Value.Trim();
        }

        DateTimeOffset? first = null;
        DateTimeOffset? last = null;
        foreach (var entry in entries)
        {
            if (entry.Timestamp == null)
                continue;
            if (first == null || entry.Timestamp < first)
                first = entry.Timestamp;
            if (last == null || entry.Timestamp > last)
                last = entry.Timestamp;
        }

        software.FirstLog = first;
        software.LastLog = last;
        computer = new ComputerInfo
        {
            Name = computer.Name,
            OperatingSystem = computer.OperatingSystem ?? software.OsName,
            Cpu = computer.Cpu,
            Motherboard = computer.Motherboard,
            Chipset = computer.Chipset,
            Bios = computer.Bios,
            Memory = computer.Memory,
            Gpu = computer.Gpu,
            GpuCard = computer.GpuCard,
            VideoMemory = computer.VideoMemory,
            CpuMaxClock = software.CpuMaxClock,
            Drives = computer.Drives
        };

        return new LogBundle
        {
            RootPath = root,
            SourcePath = source,
            Software = software.Build(),
            Computer = computer,
            Controllers = controllers,
            UsbDevices = usb,
            PnpDevices = pnp,
            CommonSettings = common,
            AppSettings = appSettings,
            ServiceSettings = serviceSettings,
            StoredSensorIds = sensorIds,
            SensorAssignments = assignments
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => new SensorAssignment { Role = TextUtil.SplitWords(pair.Key), Sensor = CleanSensor(pair.Value) })
                .ToList(),
            Sensors = sensors,
            ReportRows = report,
            DeviceGroups = deviceGroups,
            Profiles = profiles,
            Entries = entries,
            Warnings = warnings,
            TemperatureUnit = temperatureUnit
        };
    }

    private static (List<SettingItem> Common, List<SettingItem> App, List<SettingItem> Service, List<SettingItem> SensorIds, int TemperatureUnit) ReadSettingFiles(
        string root,
        SoftwareInfoBuilder software,
        List<string> warnings)
    {
        List<SettingItem> common = [];
        List<SettingItem> app = [];
        List<SettingItem> service = [];
        List<SettingItem> sensorIds = [];
        var temperatureUnit = -1;

        void Read(string name, Action<List<SettingItem>, List<SettingItem>, int?, int?> apply)
        {
            var path = Path.Combine(root, name);
            if (!File.Exists(path))
                return;
            try
            {
                var (settings, ids, temperature, port) = StructuredReader.ReadSettings(TextUtil.ReadGzipOrText(path));
                apply(settings, ids, temperature, port);
            }
            catch (Exception ex)
            {
                warnings.Add($"{name}: {ex.Message}");
            }
        }

        Read("common", (settings, _, _, port) =>
        {
            common = settings;
            if (port != null)
                software.ServicePort = port;
            var locale = settings.FirstOrDefault(item => item.Label == "Current Locale");
            if (locale != null)
                software.Locale ??= locale.Value;
        });
        Read("L-Connect 3", (settings, _, temperature, _) =>
        {
            app = settings;
            if (temperature != null)
                temperatureUnit = temperature.Value;
        });
        Read("L-Connect-Service", (settings, ids, _, _) =>
        {
            service = settings;
            sensorIds = ids;
        });
        return (common, app, service, sensorIds, temperatureUnit);
    }

    private static List<DeviceGroup> ReadDevices(
        string root,
        List<ControllerInfo> controllers,
        int temperatureUnit,
        IProgress<LoadProgress>? progress,
        List<string> warnings)
    {
        var directory = Path.Combine(root, "device");
        if (!Directory.Exists(directory))
            return [];

        progress?.Report(new LoadProgress("Reading saved device state…"));
        var numeric = Enumerable.Range(0, 32).ToDictionary(index => TextUtil.Md5Hex(index.ToString()), index => index);
        var groups = new List<DeviceGroup>();
        foreach (var folder in Directory.EnumerateDirectories(directory))
        {
            var id = Path.GetFileName(folder);
            var records = new List<DeviceRecord>();
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                try
                {
                    records.Add(DeviceProfileReader.ReadDevice(TextUtil.ReadGzipOrText(file), temperatureUnit));
                }
                catch (Exception ex)
                {
                    warnings.Add($"{Path.GetFileName(file)}: {ex.Message}");
                }
            }

            var controller = controllers.FirstOrDefault(item => item.FolderId == id);
            string title;
            string subtitle;
            if (controller != null)
            {
                title = controller.Version.Length == 0 ? controller.DisplayName : $"{controller.DisplayName} {controller.Version}";
                subtitle = "Controller saved state";
            }
            else if (numeric.TryGetValue(id, out var slot))
            {
                title = $"OpenRGB device {slot}";
                subtitle = "Saved lighting state";
            }
            else
            {
                title = "Saved state " + id[..Math.Min(8, id.Length)];
                subtitle = string.Join(", ", records.Select(record => record.Title).Distinct().Take(4));
            }

            groups.Add(new DeviceGroup
            {
                Id = id,
                Title = title,
                Subtitle = subtitle,
                Records = records
                    .OrderBy(record => record.Title, StringComparer.OrdinalIgnoreCase)
                    .ToList()
            });
        }

        return groups
            .OrderBy(group => group.Subtitle.Contains("Controller", StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(group => group.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<ProfileDocument> ReadProfiles(
        string root,
        List<ControllerInfo> controllers,
        int temperatureUnit,
        IProgress<LoadProgress>? progress,
        List<string> warnings)
    {
        var directory = Path.Combine(root, "profile");
        if (!Directory.Exists(directory))
            return [];

        progress?.Report(new LoadProgress("Reading fan and lighting profiles…"));
        var profiles = new List<ProfileDocument>();
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            try
            {
                var json = TextUtil.ReadGzipOrText(file);
                var id = Path.GetFileName(file);
                var title = DeviceProfileReader.ProfileTitle(id, json, controllers);
                profiles.Add(DeviceProfileReader.ReadProfile(id, title, json, temperatureUnit));
            }
            catch (Exception ex)
            {
                warnings.Add($"profile {Path.GetFileName(file)}: {ex.Message}");
            }
        }

        return profiles.OrderBy(profile => profile.Title, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static List<LogEntry> ReadLogs(
        string root,
        TimeZoneInfo? zone,
        SoftwareInfoBuilder software,
        IProgress<LoadProgress>? progress,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        var entries = new List<LogEntry>();
        foreach (var file in EnumerateLogFiles(root))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(root, file);
            progress?.Report(new LoadProgress($"Reading {relative}"));
            try
            {
                if (file.EndsWith(".evtx", StringComparison.OrdinalIgnoreCase))
                {
                    entries.AddRange(EvtxLogReader.Read(file, relative));
                    continue;
                }

                var source = Classify(relative);
                if (source == "OpenRGB")
                {
                    ReadOpenRgb(file, relative, zone, entries);
                    continue;
                }

                var year = software.CreatedAt?.Year ?? DateTime.Now.Year;
                foreach (var line in ReadLines(file))
                {
                    if (line.Length == 0)
                        continue;
                    if (source == "SLV3")
                    {
                        var parsed = TextLogParser.ParseSlv3(line, relative, zone);
                        entries.Add(parsed ?? ClefParser.Parse(line, source, relative, zone));
                        continue;
                    }

                    if (source == "CefSharp")
                    {
                        var parsed = TextLogParser.ParseCef(line, relative, year, zone);
                        if (parsed != null)
                            entries.Add(parsed);
                        continue;
                    }

                    entries.Add(ClefParser.Parse(line, source, relative, zone));
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"{relative}: {ex.Message}");
            }
        }

        progress?.Report(new LoadProgress("Sorting log entries…"));
        entries.Sort(static (left, right) =>
        {
            var leftTime = left.Timestamp ?? DateTimeOffset.MaxValue;
            var rightTime = right.Timestamp ?? DateTimeOffset.MaxValue;
            var compared = leftTime.CompareTo(rightTime);
            return compared != 0 ? compared : string.Compare(left.Source, right.Source, StringComparison.Ordinal);
        });
        return entries;
    }

    private static void ReadOpenRgb(string file, string relative, TimeZoneInfo? zone, List<LogEntry> entries)
    {
        var launched = TextLogParser.OpenRgbLaunchTime(file, zone) ?? DateTimeOffset.MinValue;
        foreach (var line in ReadLines(file))
        {
            if (TextLogParser.TryParseOpenRgb(line, launched, relative, out var entry, out _) && entry != null)
                entries.Add(entry);
        }
    }

    private static IEnumerable<string> ReadLines(string path)
    {
        using var stream = File.OpenRead(path);
        using var reader = new StreamReader(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false));
        while (reader.ReadLine() is { } line)
            yield return line;
    }

    private static IEnumerable<string> EnumerateLogFiles(string root)
    {
        foreach (var folder in new[] { "logs", "CefSharp", "OpenRGBSystemLog", "OpenRGBUserLog" })
        {
            var directory = Path.Combine(root, folder);
            if (!Directory.Exists(directory))
                continue;
            foreach (var file in Directory.EnumerateFiles(directory, "*.log", SearchOption.AllDirectories))
                yield return file;
        }

        foreach (var file in Directory.EnumerateFiles(root, "*.evtx", SearchOption.TopDirectoryOnly))
            yield return file;

        var export = Path.Combine(root, "export.log");
        if (File.Exists(export))
            yield return export;
    }

    private static string Classify(string relative)
    {
        var name = Path.GetFileName(relative);
        if (relative.Contains("CefSharp", StringComparison.OrdinalIgnoreCase))
            return "CefSharp";
        if (relative.Contains("OpenRGB", StringComparison.OrdinalIgnoreCase))
            return "OpenRGB";
        if (name.StartsWith("L-Connect-Service-Watcher", StringComparison.OrdinalIgnoreCase))
            return "Watcher";
        if (name.StartsWith("L-Connect-Service", StringComparison.OrdinalIgnoreCase))
            return "Service";
        if (name.StartsWith("L-Connect 3", StringComparison.OrdinalIgnoreCase))
            return "Application";
        if (name.StartsWith("L-Connect Editor", StringComparison.OrdinalIgnoreCase))
            return "Editor";
        if (name.Equals("Slv3.log", StringComparison.OrdinalIgnoreCase))
            return "SLV3";
        if (name.Equals("export.log", StringComparison.OrdinalIgnoreCase))
            return "Export";
        if (name.EndsWith(".evtx", StringComparison.OrdinalIgnoreCase))
            return "Event log";
        return "Other";
    }

    private static string FindRoot(string directory)
    {
        if (LooksLikeExport(directory))
            return directory;
        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            if (LooksLikeExport(child))
                return child;
        }

        return directory;
    }

    private static bool LooksLikeExport(string directory) =>
        File.Exists(Path.Combine(directory, "metadata.json")) || Directory.Exists(Path.Combine(directory, "logs"));

    private static string ExtractZip(string zipPath)
    {
        CleanupOldExtracts();
        var destination = Path.Combine(Path.GetTempPath(), "Lc3LogViewer", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(destination);
        ZipFile.ExtractToDirectory(zipPath, destination);
        return FindRoot(destination);
    }

    private static void CleanupOldExtracts()
    {
        var root = Path.Combine(Path.GetTempPath(), "Lc3LogViewer");
        if (!Directory.Exists(root))
            return;
        foreach (var directory in Directory.EnumerateDirectories(root))
        {
            try
            {
                if (Directory.GetLastWriteTimeUtc(directory) < DateTime.UtcNow.AddDays(-2))
                    Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private static TimeZoneInfo? ResolveZone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (TimeZoneNotFoundException)
        {
            return null;
        }
        catch (InvalidTimeZoneException)
        {
            return null;
        }
    }

    private static string CleanSensor(string sensor)
    {
        const string suffix = " (Default)";
        return sensor.EndsWith(suffix, StringComparison.Ordinal) ? sensor[..^suffix.Length] : sensor;
    }
}
