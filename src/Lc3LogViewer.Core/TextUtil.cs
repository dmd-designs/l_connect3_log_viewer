using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Lc3LogViewer.Core;

public static class TextUtil
{
    public static string Md5Hex(string text)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string ReadGzipOrText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 2 && bytes[0] == 0x1F && bytes[1] == 0x8B)
        {
            using var input = new MemoryStream(bytes);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var reader = new StreamReader(gzip, Encoding.UTF8);
            return reader.ReadToEnd();
        }

        return Encoding.UTF8.GetString(bytes);
    }

    public static string PrettyJson(string json, int maxChars = 500_000)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
                doc.WriteTo(writer);
            var text = Encoding.UTF8.GetString(stream.ToArray());
            if (text.Length > maxChars)
                return text[..maxChars] + Environment.NewLine + "… truncated";
            return text;
        }
        catch
        {
            return json.Length > maxChars ? json[..maxChars] + Environment.NewLine + "… truncated" : json;
        }
    }

    public static string SplitWords(string key)
    {
        var protectedKey = key
            .Replace("HWiNFO", "Hwinfo")
            .Replace("ARGB", "Argb")
            .Replace("OLED", "Oled")
            .Replace("LCD", "Lcd")
            .Replace("RPM", "Rpm")
            .Replace("RGB", "Rgb")
            .Replace("FPS", "Fps")
            .Replace("USB", "Usb");

        var builder = new StringBuilder(protectedKey.Length + 8);
        for (var i = 0; i < protectedKey.Length; i++)
        {
            var current = protectedKey[i];
            if (i > 0 && char.IsUpper(current))
            {
                var previous = protectedKey[i - 1];
                var nextIsLower = i + 1 < protectedKey.Length && char.IsLower(protectedKey[i + 1]);
                if (!char.IsUpper(previous) || nextIsLower)
                    builder.Append(' ');
            }

            builder.Append(current);
        }

        var words = builder.ToString();
        if (words.StartsWith("Is ", StringComparison.Ordinal) && words.Length > 3)
            words = words[3..];

        return words
            .Replace("Hwinfo", "HWiNFO")
            .Replace("Argb", "ARGB")
            .Replace("Oled", "OLED")
            .Replace("Lcd", "LCD")
            .Replace("Rpm", "RPM")
            .Replace("Rgb", "RGB")
            .Replace("Fps", "FPS")
            .Replace("Usb", "USB");
    }

    public static string PresetName(string key) => key switch
    {
        "Quiet" => "Quiet",
        "StandardSpeed" => "Standard",
        "HighSpeed" => "High",
        "FullSpeed" => "Full speed",
        "UserDefine1" => "Custom 1",
        "UserDefine2" => "Custom 2",
        "UserDefine3" => "Custom 3",
        "UserDefine4" => "Custom 4",
        _ => SplitWords(key)
    };

    public static string DeviceTypeTitle(string type)
    {
        if (type.StartsWith("FanGroupSpeed", StringComparison.Ordinal) &&
            int.TryParse(type["FanGroupSpeed".Length..], out var group))
            return $"Fan curve · port {group + 1}";

        if (type.StartsWith("LightingPort", StringComparison.Ordinal) &&
            int.TryParse(type["LightingPort".Length..], out var port))
            return $"Lighting · port {port + 1}";

        return type switch
        {
            "FanQuantity" => "Fan count per port",
            "MergeOrder" => "Port order",
            "MotherboardARGBSync" => "Motherboard ARGB sync",
            "OpenRgbLighting" => "OpenRGB lighting",
            "MergeLightingEffectSetting" => "Merged lighting",
            _ => SplitWords(type)
        };
    }

    public static string NormalizeLevel(string? level)
    {
        if (string.IsNullOrWhiteSpace(level))
            return "Information";

        return level.Trim().Trim('\0').ToLowerInvariant() switch
        {
            "fatal" or "critical" => "Fatal",
            "error" or "err" => "Error",
            "warning" or "warn" => "Warning",
            "information" or "info" => "Information",
            "debug" => "Debug",
            "verbose" or "trace" or "vrb" => "Verbose",
            _ => level.Trim().Trim('\0')
        };
    }

    public static int LevelRank(string level) => level switch
    {
        "Fatal" => 0,
        "Error" => 1,
        "Warning" => 2,
        "Information" => 3,
        "Debug" => 4,
        "Verbose" => 5,
        _ => 3
    };

    public static string FormatNumber(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return value.ToString(CultureInfo.InvariantCulture);
        if (Math.Abs(value - Math.Round(value)) < 0.0001)
            return Math.Round(value).ToString("0", CultureInfo.InvariantCulture);
        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    public static string? TryDecodeUtf16Base64(string value)
    {
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(value);
        }
        catch (FormatException)
        {
            return null;
        }

        if (bytes.Length < 2 || bytes.Length % 2 != 0)
            return null;

        var text = Encoding.Unicode.GetString(bytes).TrimEnd('\0').Trim();
        if (text.Length == 0)
            return null;

        var printable = 0;
        foreach (var ch in text)
        {
            if (!char.IsControl(ch))
                printable++;
        }

        return printable >= text.Length * 0.85 ? text : null;
    }

    public static string TemperatureHeader(int unit) => unit switch
    {
        0 => "°C",
        1 => "°F",
        _ => "Temperature"
    };

    public static string ReferenceName(int source) => source switch
    {
        0 => "CPU",
        1 => "GPU",
        _ => $"Source {source}"
    };
}
