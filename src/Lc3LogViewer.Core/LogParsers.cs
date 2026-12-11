using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Lc3LogViewer.Core;

public static class ClefParser
{
    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "@t", "@mt", "@m", "@l", "@x", "@i", "@r", "@tr", "@sp", "pid", "pname", "tid"
    };

    public static LogEntry Parse(string line, string source, string file, TimeZoneInfo? zone)
    {
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Plain(line, source, file);

            if (!root.TryGetProperty("@t", out _) && root.TryGetProperty("Timestamp", out _))
                return ParseExport(root, source, file);

            var level = TextUtil.NormalizeLevel(ReadString(root, "@l"));
            var message = ReadString(root, "@m");
            if (string.IsNullOrEmpty(message))
                message = Render(ReadString(root, "@mt") ?? line, root);

            return new LogEntry
            {
                Timestamp = ReadTimestamp(root, "@t"),
                Level = level,
                LevelRank = TextUtil.LevelRank(level),
                Source = source,
                Logger = ReadString(root, "pname"),
                ProcessId = ReadInt(root, "pid"),
                ThreadId = ReadInt(root, "tid"),
                Message = Trim(message, 4000),
                Exception = Trim(ReadString(root, "@x"), 8000),
                Details = BuildDetails(root),
                File = file
            };
        }
        catch (JsonException)
        {
            return Plain(line, source, file);
        }
    }

    private static LogEntry ParseExport(JsonElement root, string source, string file)
    {
        var level = "Information";
        return new LogEntry
        {
            Timestamp = ReadTimestamp(root, "Timestamp"),
            Level = level,
            LevelRank = TextUtil.LevelRank(level),
            Source = source,
            Logger = ReadString(root, "Class"),
            Message = Trim(ReadString(root, "Message") ?? root.GetRawText(), 4000),
            File = file
        };
    }

    private static LogEntry Plain(string line, string source, string file)
    {
        var level = "Information";
        return new LogEntry
        {
            Level = level,
            LevelRank = TextUtil.LevelRank(level),
            Source = source,
            Message = Trim(line, 4000),
            File = file
        };
    }

    public static string Render(string template, JsonElement root)
    {
        var builder = new StringBuilder(template.Length + 32);
        for (var i = 0; i < template.Length; i++)
        {
            if (template[i] == '{' && i + 1 < template.Length && template[i + 1] == '{')
            {
                builder.Append('{');
                i++;
                continue;
            }

            if (template[i] == '}' && i + 1 < template.Length && template[i + 1] == '}')
            {
                builder.Append('}');
                i++;
                continue;
            }

            if (template[i] != '{')
            {
                builder.Append(template[i]);
                continue;
            }

            var end = template.IndexOf('}', i + 1);
            if (end < 0)
            {
                builder.Append(template[i]);
                continue;
            }

            var token = template.Substring(i + 1, end - i - 1);
            i = end;
            var name = token.Trim();
            if (name.StartsWith('@') || name.StartsWith('$'))
                name = name[1..];
            var cut = name.IndexOfAny([',', ':']);
            if (cut >= 0)
                name = name[..cut];

            if (name.Length > 0 && root.TryGetProperty(name, out var value))
                builder.Append(Compact(value, 2000));
            else
                builder.Append('{').Append(token).Append('}');
        }

        return builder.ToString();
    }

    private static string? BuildDetails(JsonElement root)
    {
        var builder = new StringBuilder();
        foreach (var property in root.EnumerateObject())
        {
            if (Reserved.Contains(property.Name))
                continue;
            if (builder.Length > 2000)
            {
                builder.AppendLine("…");
                break;
            }

            var name = property.Name.TrimStart('@');
            builder.Append(name).Append(": ").AppendLine(Compact(property.Value, 500));
        }

        return builder.Length == 0 ? null : builder.ToString().TrimEnd();
    }

    private static string Compact(JsonElement value, int max)
    {
        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? "",
            JsonValueKind.Null => "null",
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => value.GetRawText()
        };
        return text.Length <= max ? text : text[..max] + "…";
    }

    private static string? ReadString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
            return null;
        return value.GetString();
    }

    private static int? ReadInt(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value))
            return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
            return number;
        if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out var parsed))
            return parsed;
        return null;
    }

    private static DateTimeOffset? ReadTimestamp(JsonElement root, string name)
    {
        var text = ReadString(root, name);
        if (text == null)
            return null;
        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var timestamp)
            ? timestamp
            : null;
    }

    private static string Trim(string? text, int max)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        var cleaned = text.Replace("\r\n", "\n").Trim();
        return cleaned.Length <= max ? cleaned : cleaned[..max] + "…";
    }
}

public static class TextLogParser
{
    private static readonly Regex Slv3 = new(
        @"^(?<ts>\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2},\d{3}) \[(?<tid>\d+)\] (?<level>\w+)\s+(?<logger>\S+) - (?<msg>.*)$",
        RegexOptions.Compiled);

    private static readonly Regex Cef = new(
        @"^\[(?<pid>\d+):(?<tid>\d+):(?<md>\d{4})/(?<hms>\d{6})\.(?<fraction>\d+):(?<level>\w+):(?<where>[^\]]+)\]\s*(?<msg>.*)$",
        RegexOptions.Compiled);

    private static readonly Regex OpenRgb = new(
        @"^(?<ms>\d+)\s+\|(?<level>Verbose|Debug|Info|Information|Warning|Warn|ERROR|Error|Fatal|Trace)\s*:\s*(?<msg>.*)$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static LogEntry? ParseSlv3(string line, string file, TimeZoneInfo? zone)
    {
        var match = Slv3.Match(line);
        if (!match.Success)
            return null;

        var level = TextUtil.NormalizeLevel(match.Groups["level"].Value);
        return new LogEntry
        {
            Timestamp = ParseLocal(match.Groups["ts"].Value, "yyyy-MM-dd HH:mm:ss,fff", zone),
            Level = level,
            LevelRank = TextUtil.LevelRank(level),
            Source = "SLV3",
            Logger = match.Groups["logger"].Value,
            ThreadId = int.Parse(match.Groups["tid"].Value, CultureInfo.InvariantCulture),
            Message = match.Groups["msg"].Value,
            File = file
        };
    }

    public static LogEntry? ParseCef(string line, string file, int year, TimeZoneInfo? zone)
    {
        var match = Cef.Match(line);
        if (!match.Success)
            return null;

        var level = TextUtil.NormalizeLevel(match.Groups["level"].Value);
        var monthDay = match.Groups["md"].Value;
        var clock = match.Groups["hms"].Value;
        var fraction = match.Groups["fraction"].Value.PadRight(3, '0');
        if (fraction.Length > 3)
            fraction = fraction[..3];
        var text = $"{year}-{monthDay[..2]}-{monthDay[2..]} {clock[..2]}:{clock[2..4]}:{clock[4..6]}.{fraction}";
        return new LogEntry
        {
            Timestamp = ParseLocal(text, "yyyy-MM-dd HH:mm:ss.fff", zone),
            Level = level,
            LevelRank = TextUtil.LevelRank(level),
            Source = "CefSharp",
            ProcessId = int.Parse(match.Groups["pid"].Value, CultureInfo.InvariantCulture),
            ThreadId = int.Parse(match.Groups["tid"].Value, CultureInfo.InvariantCulture),
            Logger = match.Groups["where"].Value,
            Message = match.Groups["msg"].Value,
            File = file
        };
    }

    public static bool TryParseOpenRgb(
        string line,
        DateTimeOffset launched,
        string file,
        out LogEntry? entry,
        out bool banner)
    {
        entry = null;
        banner = false;
        if (string.IsNullOrWhiteSpace(line))
            return false;

        var match = OpenRgb.Match(line);
        if (match.Success)
        {
            var level = TextUtil.NormalizeLevel(match.Groups["level"].Value);
            var elapsed = int.Parse(match.Groups["ms"].Value, CultureInfo.InvariantCulture);
            entry = new LogEntry
            {
                Timestamp = launched.AddMilliseconds(elapsed),
                Level = level,
                LevelRank = TextUtil.LevelRank(level),
                Source = "OpenRGB",
                Message = match.Groups["msg"].Value.Trim(),
                File = file
            };
            return true;
        }

        var trimmed = line.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith("====") || trimmed.StartsWith("----"))
            return false;

        banner = true;
        var info = "Information";
        entry = new LogEntry
        {
            Timestamp = launched,
            Level = info,
            LevelRank = TextUtil.LevelRank(info),
            Source = "OpenRGB",
            Message = trimmed,
            File = file
        };
        return true;
    }

    public static DateTimeOffset? OpenRgbLaunchTime(string fileName, TimeZoneInfo? zone)
    {
        var name = Path.GetFileNameWithoutExtension(fileName);
        const string prefix = "OpenRGB_";
        if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || name.Length < prefix.Length + 15)
            return null;
        var stamp = name[prefix.Length..];
        return ParseLocal(stamp, "yyyyMMdd_HHmmss", zone);
    }

    private static DateTimeOffset? ParseLocal(string text, string format, TimeZoneInfo? zone)
    {
        if (!DateTime.TryParseExact(text, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            return null;
        if (zone == null)
            return new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Local));
        return new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), zone.GetUtcOffset(local));
    }
}
