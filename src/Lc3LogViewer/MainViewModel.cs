using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Threading;
using Lc3LogViewer.Core;

namespace Lc3LogViewer;

public sealed class OverviewCard
{
    public required string Title { get; init; }
    public string Subtitle { get; init; } = "";
    public IReadOnlyList<Fact> Facts { get; init; } = [];
    public IReadOnlyList<string> Lines { get; init; } = [];
}

public sealed class LogRow
{
    public LogRow(LogEntry entry, int repeatCount, DateTimeOffset? lastSeen)
    {
        Entry = entry;
        RepeatCount = repeatCount;
        Time = entry.Timestamp?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff") ?? "";
        Level = entry.Level;
        Source = entry.Source;
        Pid = entry.ProcessId?.ToString() ?? "";
        Message = repeatCount > 1 ? $"{entry.Message}    ×{repeatCount:N0}" : entry.Message;
        Detail = BuildDetail(entry, repeatCount, lastSeen);
    }

    public LogEntry Entry { get; }
    public int RepeatCount { get; }
    public string Time { get; }
    public string Level { get; }
    public string Source { get; }
    public string Pid { get; }
    public string Message { get; }
    public string Detail { get; }

    private static string BuildDetail(LogEntry entry, int repeatCount, DateTimeOffset? lastSeen)
    {
        var lines = new List<string> { entry.Message, "" };
        if (entry.Timestamp != null)
            lines.Add(entry.Timestamp.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff zzz"));
        lines.Add($"Level: {entry.Level}");
        lines.Add($"Source: {entry.Source}");
        if (!string.IsNullOrWhiteSpace(entry.Logger))
            lines.Add($"Logger: {entry.Logger}");
        if (entry.ProcessId != null)
            lines.Add($"PID: {entry.ProcessId}");
        if (entry.ThreadId != null)
            lines.Add($"Thread: {entry.ThreadId}");
        lines.Add($"File: {entry.File}");
        if (repeatCount > 1)
        {
            var through = lastSeen?.ToLocalTime().ToString("HH:mm:ss.fff");
            lines.Add(through == null
                ? $"Repeated {repeatCount:N0} times."
                : $"Repeated {repeatCount:N0} times, through {through}.");
        }

        if (!string.IsNullOrWhiteSpace(entry.Details))
        {
            lines.Add("");
            lines.Add(entry.Details);
        }

        if (!string.IsNullOrWhiteSpace(entry.Exception))
        {
            lines.Add("");
            lines.Add(entry.Exception);
        }

        return string.Join(Environment.NewLine, lines);
    }
}

public sealed class MainViewModel : INotifyPropertyChanged
{
    private readonly DispatcherTimer _searchTimer;
    private CancellationTokenSource? _loadCancellation;
    private int _filterGeneration;
    private LogBundle? _bundle;
    private List<LogEntry> _entries = [];
    private string _section = "Overview";
    private string _devicePage = "Saved";
    private string _status = "Open an L-Connect 3 log folder or a zip export.";
    private string _windowTitle = "L-Connect 3 Log Viewer";
    private string _pathText = "";
    private string _searchText = "";
    private string _sourceFilter = "All";
    private string _levelFilter = "All";
    private string _logCountText = "";
    private string _sensorSearch = "";
    private string _reportSearch = "";
    private string _hardwareSearch = "";
    private bool _isLoading;
    private bool _hasBundle;
    private bool _collapseRepeats = true;
    private bool _showAllCurves;
    private bool _validSensorsOnly = true;
    private bool _hasLastPath;
    private string? _lastPath;
    private DeviceGroup? _selectedDeviceGroup;
    private DeviceRecord? _selectedDeviceRecord;
    private ProfileDocument? _selectedProfile;
    private ProfileGroup? _selectedGroup;
    private LogRow? _selectedLog;
    private PnpDeviceInfo? _selectedHardware;

    public MainViewModel()
    {
        _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            RefreshLogs();
        };
        LoadRememberedPath();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<string> Sections { get; } =
        ["Overview", "Devices", "Profiles", "Sensors", "Settings", "System report", "Logs"];

    public IReadOnlyList<string> DevicePages { get; } = ["Saved", "USB", "Hardware"];
    public IReadOnlyList<string> LevelOptions { get; } = ["All", "Problems", "Errors"];

    public string Section
    {
        get => _section;
        set => Set(ref _section, value);
    }

    public string DevicePage
    {
        get => _devicePage;
        set => Set(ref _devicePage, value);
    }

    public string Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    public string WindowTitle
    {
        get => _windowTitle;
        set => Set(ref _windowTitle, value);
    }

    public string PathText
    {
        get => _pathText;
        set => Set(ref _pathText, value);
    }

    public bool IsLoading
    {
        get => _isLoading;
        private set => Set(ref _isLoading, value);
    }

    public bool HasBundle
    {
        get => _hasBundle;
        private set => Set(ref _hasBundle, value);
    }

    public bool HasLastPath
    {
        get => _hasLastPath;
        private set => Set(ref _hasLastPath, value);
    }

    public string? LastPath
    {
        get => _lastPath;
        private set => Set(ref _lastPath, value);
    }

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!Set(ref _searchText, value))
                return;
            _searchTimer.Stop();
            _searchTimer.Start();
        }
    }

    public string SourceFilter
    {
        get => _sourceFilter;
        set
        {
            if (string.IsNullOrWhiteSpace(value))
                value = "All";
            if (!Set(ref _sourceFilter, value))
                return;
            RefreshLogs();
        }
    }

    public string LevelFilter
    {
        get => _levelFilter;
        set
        {
            if (string.IsNullOrWhiteSpace(value))
                value = "All";
            if (!Set(ref _levelFilter, value))
                return;
            RefreshLogs();
        }
    }

    public bool CollapseRepeats
    {
        get => _collapseRepeats;
        set
        {
            if (!Set(ref _collapseRepeats, value))
                return;
            RefreshLogs();
        }
    }

    public bool ShowAllCurves
    {
        get => _showAllCurves;
        set
        {
            if (!Set(ref _showAllCurves, value))
                return;
            Raise(nameof(SelectedCurves));
        }
    }

    public bool ValidSensorsOnly
    {
        get => _validSensorsOnly;
        set
        {
            if (!Set(ref _validSensorsOnly, value))
                return;
            RefreshSensors();
        }
    }

    public string SensorSearch
    {
        get => _sensorSearch;
        set
        {
            if (!Set(ref _sensorSearch, value))
                return;
            RefreshSensors();
        }
    }

    public string ReportSearch
    {
        get => _reportSearch;
        set
        {
            if (!Set(ref _reportSearch, value))
                return;
            RefreshReport();
        }
    }

    public string HardwareSearch
    {
        get => _hardwareSearch;
        set
        {
            if (!Set(ref _hardwareSearch, value))
                return;
            RefreshHardware();
        }
    }

    public string LogCountText
    {
        get => _logCountText;
        private set => Set(ref _logCountText, value);
    }

    public IReadOnlyList<string> SourceOptions { get; private set; } = ["All"];
    public IReadOnlyList<OverviewCard> OverviewCards { get; private set; } = [];
    public IReadOnlyList<DeviceGroup> DeviceGroups { get; private set; } = [];
    public IReadOnlyList<UsbDeviceInfo> UsbDevices { get; private set; } = [];
    public IReadOnlyList<PnpDeviceInfo> HardwareDevices { get; private set; } = [];
    public IReadOnlyList<ProfileDocument> Profiles { get; private set; } = [];
    public IReadOnlyList<SettingItem> CommonSettings { get; private set; } = [];
    public IReadOnlyList<SettingItem> AppSettings { get; private set; } = [];
    public IReadOnlyList<SettingItem> ServiceSettings { get; private set; } = [];
    public IReadOnlyList<SettingItem> StoredSensorIds { get; private set; } = [];
    public IReadOnlyList<SensorAssignment> SensorAssignments { get; private set; } = [];
    public IReadOnlyList<SensorReading> DisplayedSensors { get; private set; } = [];
    public IReadOnlyList<ReportRow> DisplayedReport { get; private set; } = [];
    public IReadOnlyList<LogRow> DisplayedLogs { get; private set; } = [];

    public DeviceGroup? SelectedDeviceGroup
    {
        get => _selectedDeviceGroup;
        set
        {
            if (!Set(ref _selectedDeviceGroup, value))
                return;
            SelectedDeviceRecord = value?.Records.FirstOrDefault();
        }
    }

    public DeviceRecord? SelectedDeviceRecord
    {
        get => _selectedDeviceRecord;
        set => Set(ref _selectedDeviceRecord, value);
    }

    public ProfileDocument? SelectedProfile
    {
        get => _selectedProfile;
        set
        {
            if (!Set(ref _selectedProfile, value))
                return;
            SelectedGroup = value?.Groups.FirstOrDefault();
        }
    }

    public ProfileGroup? SelectedGroup
    {
        get => _selectedGroup;
        set
        {
            if (!Set(ref _selectedGroup, value))
                return;
            Raise(nameof(SelectedCurves));
        }
    }

    public IReadOnlyList<CurveTable> SelectedCurves =>
        SelectedGroup == null ? [] : ShowAllCurves ? SelectedGroup.AllCurves : SelectedGroup.ActiveCurves;

    public LogRow? SelectedLog
    {
        get => _selectedLog;
        set => Set(ref _selectedLog, value);
    }

    public PnpDeviceInfo? SelectedHardware
    {
        get => _selectedHardware;
        set => Set(ref _selectedHardware, value);
    }

    public async Task OpenAsync(string path)
    {
        _loadCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _loadCancellation = cancellation;
        IsLoading = true;
        Status = "Opening…";
        try
        {
            var progress = new Progress<LoadProgress>(update => Status = update.Message);
            var bundle = await BundleLoader.LoadAsync(path, progress, cancellation.Token);
            if (cancellation.IsCancellationRequested)
                return;
            Apply(bundle);
            Remember(path);
            Status = $"{bundle.Entries.Count:N0} log lines · {bundle.Sensors.Count:N0} sensor readings · {bundle.ReportRows.Count:N0} report fields";
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Status = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_loadCancellation, cancellation))
                IsLoading = false;
        }
    }

    private void Apply(LogBundle bundle)
    {
        _bundle = bundle;
        _entries = bundle.Entries.ToList();
        HasBundle = true;
        PathText = bundle.SourcePath;
        WindowTitle = "L-Connect 3 Log Viewer — " + Path.GetFileName(bundle.SourcePath.TrimEnd(Path.DirectorySeparatorChar));
        OverviewCards = BuildCards(bundle);
        DeviceGroups = bundle.DeviceGroups;
        UsbDevices = bundle.UsbDevices;
        Profiles = bundle.Profiles;
        CommonSettings = bundle.CommonSettings;
        AppSettings = bundle.AppSettings;
        ServiceSettings = bundle.ServiceSettings;
        StoredSensorIds = bundle.StoredSensorIds;
        SensorAssignments = bundle.SensorAssignments;
        SourceOptions = BuildSources(bundle.Entries);
        Raise(nameof(OverviewCards));
        Raise(nameof(DeviceGroups));
        Raise(nameof(UsbDevices));
        Raise(nameof(Profiles));
        Raise(nameof(CommonSettings));
        Raise(nameof(AppSettings));
        Raise(nameof(ServiceSettings));
        Raise(nameof(StoredSensorIds));
        Raise(nameof(SensorAssignments));
        Raise(nameof(SourceOptions));
        SelectedDeviceGroup = bundle.DeviceGroups.FirstOrDefault();
        SelectedProfile = bundle.Profiles.FirstOrDefault();
        if (SourceFilter != "All")
            SourceFilter = "All";
        else
            RefreshLogs();
        RefreshSensors();
        RefreshReport();
        RefreshHardware();
    }

    private static IReadOnlyList<string> BuildSources(IReadOnlyList<LogEntry> entries)
    {
        var present = entries.Select(entry => entry.Source).ToHashSet(StringComparer.Ordinal);
        var preferred = new[] { "Application", "Service", "Watcher", "Editor", "SLV3", "CefSharp", "OpenRGB", "Event log", "Export", "Other" };
        var options = new List<string> { "All" };
        options.AddRange(preferred.Where(present.Contains));
        options.AddRange(present.Where(source => !preferred.Contains(source)).Order(StringComparer.Ordinal));
        return options;
    }

    private static IReadOnlyList<OverviewCard> BuildCards(LogBundle bundle)
    {
        var cards = new List<OverviewCard>();
        var software = bundle.Software;
        var computer = bundle.Computer;
        cards.Add(new OverviewCard
        {
            Title = "This export",
            Subtitle = software.DetailedVersion ?? software.Version ?? "",
            Facts =
            [
                Fact("Version", software.Version),
                Fact("Build", software.DetailedVersion),
                Fact("Exported", When(software.CreatedAt)),
                Fact("Time zone", software.TimeZoneId),
                Fact("Locale", software.Locale),
                Fact("Service port", software.ServicePort?.ToString()),
                Fact(".NET", software.DotNet),
                Fact("First log", When(software.FirstLog)),
                Fact("Last log", When(software.LastLog)),
                Fact("Log lines", bundle.Entries.Count.ToString("N0"))
            ]
        });

        var computerFacts = new List<Fact>
        {
            Fact("Computer", computer.Name),
            Fact("Operating system", computer.OperatingSystem ?? software.OsName),
            Fact("OS version", software.OsVersion),
            Fact("Processor", computer.Cpu),
            Fact("Max clock", computer.CpuMaxClock),
            Fact("Motherboard", computer.Motherboard),
            Fact("Chipset", computer.Chipset),
            Fact("BIOS", computer.Bios),
            Fact("Memory", computer.Memory),
            Fact("Graphics", computer.GpuCard ?? computer.Gpu),
            Fact("Video memory", computer.VideoMemory)
        };
        computerFacts.AddRange(computer.Drives.Select((drive, index) => new Fact { Label = index == 0 ? "Drives" : "", Value = drive }));
        cards.Add(new OverviewCard { Title = "Computer", Facts = computerFacts.Where(fact => fact.Value.Length > 0).ToList() });

        cards.Add(new OverviewCard
        {
            Title = "Lian Li devices",
            Subtitle = $"{bundle.Controllers.Count} controller{(bundle.Controllers.Count == 1 ? "" : "s")}, {bundle.UsbDevices.Count} USB device{(bundle.UsbDevices.Count == 1 ? "" : "s")}",
            Lines = bundle.Controllers
                .Select(controller => $"{controller.DisplayName}  ·  firmware {controller.Version}")
                .Concat(bundle.UsbDevices.Select(device => device.Name))
                .ToList()
        });

        if (bundle.SensorAssignments.Count > 0)
        {
            cards.Add(new OverviewCard
            {
                Title = "Sensors L-Connect is using",
                Facts = bundle.SensorAssignments.Select(item => new Fact { Label = item.Role, Value = item.Sensor }).ToList()
            });
        }

        var levels = bundle.Entries
            .GroupBy(entry => entry.Level)
            .OrderBy(group => TextUtil.LevelRank(group.Key))
            .Select(group => $"{group.Key}  {group.Count():N0}");
        var sources = bundle.Entries
            .GroupBy(entry => entry.Source)
            .OrderByDescending(group => group.Count())
            .Select(group => $"{group.Key}  {group.Count():N0}");
        cards.Add(new OverviewCard
        {
            Title = "Log activity",
            Lines = levels.Concat(sources).ToList()
        });

        var problems = bundle.Entries
            .Where(entry => entry.LevelRank <= 1)
            .GroupBy(entry => entry.Message.Length > 160 ? entry.Message[..160] : entry.Message)
            .OrderByDescending(group => group.Count())
            .Take(8)
            .Select(group => $"{group.Count():N0} ×  {group.Key}")
            .ToList();
        if (problems.Count > 0)
            cards.Add(new OverviewCard { Title = "Errors", Lines = problems });

        if (bundle.Warnings.Count > 0)
            cards.Add(new OverviewCard { Title = "Could not read", Lines = bundle.Warnings });

        return cards;
    }

    private void RefreshLogs()
    {
        var generation = Interlocked.Increment(ref _filterGeneration);
        var entries = _entries;
        var source = SourceFilter;
        var level = LevelFilter;
        var search = SearchText.Trim();
        var collapse = CollapseRepeats;
        _ = Task.Run(() => FilterLogs(entries, source, level, search, collapse)).ContinueWith(task =>
        {
            if (task.IsFaulted || generation != Volatile.Read(ref _filterGeneration))
                return;
            var rows = task.Result;
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                if (generation != Volatile.Read(ref _filterGeneration))
                    return;
                DisplayedLogs = rows;
                Raise(nameof(DisplayedLogs));
                var repeats = rows.Sum(row => Math.Max(0, row.RepeatCount - 1));
                LogCountText = repeats > 0
                    ? $"{rows.Count:N0} shown · {repeats:N0} repeats folded · {entries.Count:N0} lines"
                    : $"{rows.Count:N0} shown · {entries.Count:N0} lines";
            });
        });
    }

    private static List<LogRow> FilterLogs(List<LogEntry> entries, string source, string level, string search, bool collapse)
    {
        var rows = new List<LogRow>();
        LogEntry? previous = null;
        DateTimeOffset? last = null;
        var count = 0;

        void Flush()
        {
            if (previous == null)
                return;
            rows.Add(new LogRow(previous, count, last));
        }

        foreach (var entry in entries)
        {
            if (source != "All" && entry.Source != source)
                continue;
            if (level == "Problems" && entry.LevelRank > 2)
                continue;
            if (level == "Errors" && entry.LevelRank > 1)
                continue;
            if (search.Length > 0 && !Matches(entry, search))
                continue;

            if (collapse && previous != null && CanMerge(previous, entry))
            {
                count++;
                last = entry.Timestamp ?? last;
                continue;
            }

            Flush();
            previous = entry;
            count = 1;
            last = entry.Timestamp;
        }

        Flush();
        return rows;
    }

    private static bool CanMerge(LogEntry previous, LogEntry next)
    {
        if (previous.Level != next.Level || previous.Source != next.Source || previous.File != next.File || previous.Message != next.Message)
            return false;
        if (previous.Timestamp == null || next.Timestamp == null)
            return true;
        return next.Timestamp.Value - previous.Timestamp.Value <= TimeSpan.FromSeconds(5);
    }

    private static bool Matches(LogEntry entry, string search) =>
        entry.Message.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        (entry.Exception?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
        (entry.Details?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
        entry.File.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        (entry.Logger?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false);

    private void RefreshSensors()
    {
        if (_bundle == null)
        {
            DisplayedSensors = [];
            Raise(nameof(DisplayedSensors));
            return;
        }

        IEnumerable<SensorReading> rows = _bundle.Sensors;
        if (ValidSensorsOnly)
            rows = rows.Where(reading => reading.IsValid);
        var search = SensorSearch.Trim();
        if (search.Length > 0)
        {
            rows = rows.Where(reading =>
                reading.Group.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                reading.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                reading.Category.Contains(search, StringComparison.OrdinalIgnoreCase));
        }

        DisplayedSensors = rows.ToList();
        Raise(nameof(DisplayedSensors));
    }

    private void RefreshReport()
    {
        if (_bundle == null)
        {
            DisplayedReport = [];
            Raise(nameof(DisplayedReport));
            return;
        }

        var search = ReportSearch.Trim();
        DisplayedReport = search.Length == 0
            ? _bundle.ReportRows
            : _bundle.ReportRows.Where(row =>
                row.Section.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                row.Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                row.Value.Contains(search, StringComparison.OrdinalIgnoreCase)).ToList();
        Raise(nameof(DisplayedReport));
    }

    private void RefreshHardware()
    {
        if (_bundle == null)
        {
            HardwareDevices = [];
            Raise(nameof(HardwareDevices));
            return;
        }

        var search = HardwareSearch.Trim();
        HardwareDevices = search.Length == 0
            ? _bundle.PnpDevices
            : _bundle.PnpDevices.Where(device =>
                device.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                device.InstanceId.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                device.Properties.Any(property => property.Value.Contains(search, StringComparison.OrdinalIgnoreCase))).ToList();
        Raise(nameof(HardwareDevices));
        SelectedHardware = HardwareDevices.FirstOrDefault();
    }

    private void LoadRememberedPath()
    {
        try
        {
            if (!File.Exists(LastPathFile))
                return;
            var path = File.ReadAllText(LastPathFile).Trim();
            if (path.Length == 0 || (!Directory.Exists(path) && !File.Exists(path)))
                return;
            LastPath = path;
            HasLastPath = true;
        }
        catch (IOException)
        {
        }
    }

    private void Remember(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LastPathFile)!);
            File.WriteAllText(LastPathFile, path);
            LastPath = path;
            HasLastPath = true;
        }
        catch (IOException)
        {
        }
    }

    private static string LastPathFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lc3LogViewer", "last-path.txt");

    private static Fact Fact(string label, string? value) => new() { Label = label, Value = string.IsNullOrWhiteSpace(value) ? "" : value };

    private static string When(DateTimeOffset? time) =>
        time == null ? "" : time.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm");

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;
        field = value;
        Raise(name);
        return true;
    }

    private void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
