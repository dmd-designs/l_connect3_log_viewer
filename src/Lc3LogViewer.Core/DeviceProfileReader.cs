using System.Text.Json;

namespace Lc3LogViewer.Core;

public static class DeviceProfileReader
{
    public static DeviceRecord ReadDevice(string json, int temperatureUnit)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var type = PropString(root, "Type") ?? "Saved state";
        var deviceId = PropString(root, "DeviceID");
        var data = root.TryGetProperty("Data", out var dataElement) ? dataElement : default;
        var facts = new List<Fact>();
        var curves = new List<CurveTable>();
        var colors = new List<ColorChip>();

        if (data.ValueKind == JsonValueKind.True || data.ValueKind == JsonValueKind.False)
        {
            facts.Add(new Fact { Label = "Enabled", Value = data.ValueKind == JsonValueKind.True ? "Yes" : "No" });
        }
        else if (data.ValueKind == JsonValueKind.Array && type is "FanQuantity" or "MergeOrder")
        {
            var numbers = data.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.Number ? item.GetInt32() : 0).ToList();
            if (type == "FanQuantity")
            {
                for (var i = 0; i < numbers.Count; i++)
                    facts.Add(new Fact { Label = $"Port {i + 1}", Value = numbers[i] == 1 ? "1 fan" : $"{numbers[i]} fans" });
            }
            else
            {
                facts.Add(new Fact
                {
                    Label = "Order",
                    Value = string.Join(" → ", numbers.Select(number => $"Port {number + 1}"))
                });
            }
        }
        else if (data.ValueKind == JsonValueKind.Object)
        {
            CollectFacts(data, facts);
            CollectCurves(data, TextUtil.DeviceTypeTitle(type), curves, temperatureUnit);
            colors.AddRange(CollectColors(data));
        }

        return new DeviceRecord
        {
            Title = TextUtil.DeviceTypeTitle(type),
            DeviceId = deviceId,
            Facts = facts,
            Curves = curves,
            Colors = colors,
            PrettyJson = TextUtil.PrettyJson(json)
        };
    }

    public static ProfileDocument ReadProfile(string id, string title, string json, int temperatureUnit)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var facts = new List<Fact>();
        foreach (var property in root.EnumerateObject())
        {
            if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                continue;
            facts.Add(new Fact { Label = TextUtil.SplitWords(property.Name), Value = FormatScalar(property.Name, property.Value) });
        }

        var groups = new List<ProfileGroup>();
        if (root.TryGetProperty("SubProfiles", out var subs) && subs.ValueKind == JsonValueKind.Array)
        {
            foreach (var sub in subs.EnumerateArray())
            {
                var name = PropString(sub, "GroupName") ?? "Group";
                var fans = sub.TryGetProperty("FanQuantity", out var fanQty) && fanQty.TryGetInt32(out var fanCount) ? fanCount : (int?)null;
                var heading = fans == null ? name : fans == 1 ? $"{name} · 1 fan" : $"{name} · {fans} fans";
                if (sub.TryGetProperty("RPMSetting", out var rpm))
                    groups.Add(ReadRpm(heading, rpm, temperatureUnit));
            }
        }
        else if (root.TryGetProperty("Fan", out var fan))
        {
            groups.Add(ReadRpm("Fan", fan, temperatureUnit));
        }

        var effects = new List<EffectSetting>();
        int? selected = null;
        if (root.TryGetProperty("CurrentEffect", out var current) && current.TryGetInt32(out var currentIndex))
            selected = currentIndex;
        else if (root.TryGetProperty("OpenRgbCurrentEffect", out var openRgb) && openRgb.TryGetInt32(out var openRgbIndex))
            selected = openRgbIndex;

        if (root.TryGetProperty("LightingSettings", out var lighting) && lighting.ValueKind == JsonValueKind.Object)
        {
            var index = 0;
            foreach (var effect in lighting.EnumerateObject())
            {
                effects.Add(ReadEffect(effect.Name, effect.Value, selected == index));
                index++;
            }
        }

        var subtitle = groups.Count > 0
            ? $"{groups.Count} fan group{(groups.Count == 1 ? "" : "s")}"
            : effects.Count > 0 ? $"{effects.Count} lighting effects" : "";

        return new ProfileDocument
        {
            Id = id,
            Title = title,
            Subtitle = subtitle,
            Facts = facts,
            Groups = groups,
            Effects = effects,
            PrettyJson = TextUtil.PrettyJson(json)
        };
    }

    public static string ProfileTitle(string id, string json, IReadOnlyList<ControllerInfo> controllers)
    {
        var controller = controllers.FirstOrDefault(item => item.FolderId == id);
        if (controller != null)
            return $"{controller.DisplayName} profile";

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.TryGetProperty("SubProfiles", out _))
            return "Fan profile";
        if (root.TryGetProperty("ScreenBrightness", out _) || root.TryGetProperty("IsOfflineModeClock", out _))
            return "Screen profile";
        if (root.TryGetProperty("OpenRgbCurrentEffect", out _))
            return "OpenRGB profile";
        if (root.TryGetProperty("CurrentEffect", out _))
            return "Lighting profile";
        return "Profile " + id[..Math.Min(8, id.Length)];
    }

    private static ProfileGroup ReadRpm(string title, JsonElement rpm, int temperatureUnit)
    {
        var mode = rpm.TryGetProperty("Mode", out var modeElement) && modeElement.TryGetInt32(out var modeValue) ? modeValue : -1;
        var fanSize = 0;
        var reference = -1;
        string? selectedName = null;
        var presetNames = new List<string>();
        var active = new List<CurveTable>();
        var all = new List<CurveTable>();

        if (rpm.TryGetProperty("Profiles", out var profiles) && profiles.ValueKind == JsonValueKind.Object)
        {
            foreach (var preset in profiles.EnumerateObject())
            {
                var nice = TextUtil.PresetName(preset.Name);
                var presetMode = preset.Value.TryGetProperty("Mode", out var presetModeElement) && presetModeElement.TryGetInt32(out var presetModeValue)
                    ? presetModeValue
                    : -1;
                if (presetMode == mode)
                {
                    selectedName = nice;
                    fanSize = preset.Value.TryGetProperty("FanSize", out var sizeElement) && sizeElement.TryGetInt32(out var size) ? size : 0;
                    reference = preset.Value.TryGetProperty("RPMReferenceSource", out var referenceElement) && referenceElement.TryGetInt32(out var referenceValue)
                        ? referenceValue
                        : -1;
                    if (preset.Value.TryGetProperty("PhaseInfos", out var phases))
                        active.AddRange(ReadPhaseInfos(phases, temperatureUnit, fanSize, reference, selectedOnly: true));
                }

                presetNames.Add(nice);
                if (preset.Value.TryGetProperty("PhaseInfos", out var allPhases))
                    all.AddRange(ReadPhaseInfos(allPhases, temperatureUnit, 0, -1, selectedOnly: false)
                        .Select(curve => new CurveTable
                        {
                            Title = $"{nice} · {curve.Title}",
                            Subtitle = curve.Subtitle,
                            TemperatureHeader = curve.TemperatureHeader,
                            SpeedHeader = curve.SpeedHeader,
                            Points = curve.Points
                        }));
            }
        }

        var facts = new List<Fact>();
        if (fanSize > 0)
            facts.Add(new Fact { Label = "Fan size", Value = $"{fanSize} mm" });
        if (reference >= 0)
            facts.Add(new Fact { Label = "Temperature source", Value = TextUtil.ReferenceName(reference) });

        return new ProfileGroup
        {
            Title = title,
            SelectedPreset = selectedName ?? "",
            Presets = string.Join(", ", presetNames),
            Facts = facts,
            ActiveCurves = active,
            AllCurves = all
        };
    }

    private static List<CurveTable> ReadPhaseInfos(JsonElement phases, int temperatureUnit, int fanSize, int reference, bool selectedOnly)
    {
        var tables = new List<CurveTable>();
        if (phases.ValueKind != JsonValueKind.Object)
            return tables;

        foreach (var phase in phases.EnumerateObject())
        {
            if (selectedOnly && !MatchesSelection(phase.Name, fanSize, reference))
                continue;
            var table = ReadCurve(phase.Name, phase.Value, temperatureUnit);
            if (table != null)
                tables.Add(table);
        }

        if (selectedOnly && tables.Count == 0)
        {
            foreach (var phase in phases.EnumerateObject())
            {
                var table = ReadCurve(phase.Name, phase.Value, temperatureUnit);
                if (table != null)
                    tables.Add(table);
            }
        }

        return tables
            .OrderBy(table => table.Title.Contains("Fixed", StringComparison.Ordinal) ? 1 : 0)
            .ThenBy(table => table.Title, StringComparer.Ordinal)
            .ToList();
    }

    private static bool MatchesSelection(string key, int fanSize, int reference)
    {
        if (fanSize > 0 && !key.Contains($"Size{fanSize}mm", StringComparison.Ordinal) && !key.StartsWith("None|", StringComparison.Ordinal))
            return false;
        if (reference == 0 && !key.Contains("|CPU|", StringComparison.Ordinal))
            return false;
        if (reference == 1 && !key.Contains("|GPU|", StringComparison.Ordinal))
            return false;
        return true;
    }

    private static CurveTable? ReadCurve(string key, JsonElement phase, int temperatureUnit)
    {
        if (!phase.TryGetProperty("Phases", out var pointsElement) || pointsElement.ValueKind != JsonValueKind.Array)
            return null;

        var points = new List<CurvePoint>();
        foreach (var point in pointsElement.EnumerateArray())
        {
            if (!point.TryGetProperty("Temperature", out var temperature) || !point.TryGetProperty("Speed", out var speed))
                continue;
            points.Add(new CurvePoint
            {
                TemperatureText = TextUtil.FormatNumber(temperature.GetDouble()),
                SpeedText = TextUtil.FormatNumber(speed.GetDouble())
            });
        }

        if (points.Count == 0)
            return null;

        var subtitle = "";
        if (phase.TryGetProperty("MinSpeed", out var min) && phase.TryGetProperty("MaxSpeed", out var max))
            subtitle = $"{TextUtil.FormatNumber(min.GetDouble())}–{TextUtil.FormatNumber(max.GetDouble())} RPM";

        return new CurveTable
        {
            Title = CurveTitle(key),
            Subtitle = subtitle,
            TemperatureHeader = TextUtil.TemperatureHeader(temperatureUnit),
            SpeedHeader = "RPM",
            Points = points
        };
    }

    private static string CurveTitle(string key)
    {
        var parts = key.Split('|', StringSplitOptions.RemoveEmptyEntries);
        var nice = new List<string>();
        foreach (var part in parts)
        {
            if (part == "None")
                continue;
            if (part.StartsWith("Size", StringComparison.Ordinal) && part.EndsWith("mm", StringComparison.Ordinal))
            {
                nice.Add(part["Size".Length..^2] + " mm");
                continue;
            }

            nice.Add(part switch
            {
                "CPU" => "CPU",
                "GPU" => "GPU",
                "Curve" => "Curve",
                "Fixed" => "Fixed speed",
                _ => TextUtil.SplitWords(part)
            });
        }

        return nice.Count == 0 ? key : string.Join(" · ", nice);
    }

    private static EffectSetting ReadEffect(string name, JsonElement value, bool selected)
    {
        var facts = new List<Fact>();
        if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in value.EnumerateObject())
            {
                if (property.Name is "Colors" or "ColorContext")
                    continue;
                if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                    continue;
                var text = FormatScalar(property.Name, property.Value);
                if (text is "—" or "-2147483648")
                    continue;
                facts.Add(new Fact { Label = TextUtil.SplitWords(property.Name), Value = text });
            }
        }

        return new EffectSetting
        {
            Name = TextUtil.SplitWords(name),
            IsSelected = selected,
            Facts = facts,
            Colors = value.ValueKind == JsonValueKind.Object ? CollectColors(value) : []
        };
    }

    private static void CollectFacts(JsonElement data, List<Fact> facts)
    {
        foreach (var property in data.EnumerateObject())
        {
            if (property.Name is "Colors" or "Phases" or "ColorContext" or "UserColors" or "LightEffectSet")
                continue;
            if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                continue;
            var text = FormatScalar(property.Name, property.Value);
            if (text is "0" or "No" or "—" or "false")
                continue;
            facts.Add(new Fact { Label = TextUtil.SplitWords(property.Name), Value = text });
        }

        if (data.TryGetProperty("LightEffectSet", out var effects) && effects.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in effects.EnumerateObject())
            {
                if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                    continue;
                var text = FormatScalar(property.Name, property.Value);
                if (text is "0" or "No" or "—" or "false" or "255")
                    continue;
                facts.Add(new Fact { Label = TextUtil.SplitWords(property.Name), Value = text });
            }
        }
    }

    private static void CollectCurves(JsonElement data, string title, List<CurveTable> curves, int temperatureUnit)
    {
        if (data.TryGetProperty("Phases", out _))
        {
            var curve = ReadCurve(title, data, temperatureUnit);
            if (curve != null)
                curves.Add(curve);
        }
    }

    private static List<ColorChip> CollectColors(JsonElement element)
    {
        if (!element.TryGetProperty("Colors", out var colors) || colors.ValueKind != JsonValueKind.Array)
            return [];

        var chips = new List<(string Hex, int Count)>();
        foreach (var color in colors.EnumerateArray())
        {
            var hex = ToHex(color);
            if (hex == null)
                continue;
            var existing = chips.FindIndex(chip => chip.Hex == hex);
            if (existing >= 0)
                chips[existing] = (hex, chips[existing].Count + 1);
            else
                chips.Add((hex, 1));
        }

        return chips.Select(chip => new ColorChip
        {
            Hex = chip.Hex,
            Label = chip.Count == 1 ? chip.Hex : $"{chip.Hex} × {chip.Count}"
        }).ToList();
    }

    private static string? ToHex(JsonElement color)
    {
        if (color.ValueKind != JsonValueKind.Object)
            return null;
        if (!color.TryGetProperty("R", out var red) || !color.TryGetProperty("G", out var green) || !color.TryGetProperty("B", out var blue))
            return null;
        if (!red.TryGetInt32(out var r) || !green.TryGetInt32(out var g) || !blue.TryGetInt32(out var b))
            return null;
        return $"#{r:X2}{g:X2}{b:X2}";
    }

    private static string FormatScalar(string name, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.True)
            return "Yes";
        if (value.ValueKind == JsonValueKind.False)
            return "No";
        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString() ?? "";
            return text.Length == 0 ? "—" : text;
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            var number = TextUtil.FormatNumber(value.GetDouble());
            if (name is "ScreenBrightness" or "Brightness" && value.TryGetDouble(out var brightness) && brightness is >= 0 and <= 100)
                return number + "%";
            return number;
        }

        return value.GetRawText();
    }

    private static string? PropString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
