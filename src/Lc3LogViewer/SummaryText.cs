using System.Text;
using Lc3LogViewer.Core;

namespace Lc3LogViewer;

internal static class SummaryText
{
    public static string Format(LogBundle bundle)
    {
        var text = new StringBuilder();
        text.AppendLine($"version={bundle.Software.Version}");
        text.AppendLine($"detailed={bundle.Software.DetailedVersion}");
        text.AppendLine($"computer={bundle.Computer.Name}");
        text.AppendLine($"cpu={bundle.Computer.Cpu}");
        text.AppendLine($"gpu={bundle.Computer.Gpu}");
        text.AppendLine($"entries={bundle.Entries.Count}");
        text.AppendLine($"errors={bundle.Entries.Count(entry => entry.Level == "Error")}");
        text.AppendLine($"sensors={bundle.Sensors.Count}");
        text.AppendLine($"profiles={bundle.Profiles.Count}");
        text.AppendLine($"devices={bundle.DeviceGroups.Count}");
        text.AppendLine($"warnings={bundle.Warnings.Count}");
        foreach (var warning in bundle.Warnings)
            text.AppendLine("warn: " + warning);
        foreach (var group in bundle.Profiles.SelectMany(profile => profile.Groups))
            text.AppendLine($"preset {group.Title}: {group.SelectedPreset} curves={group.ActiveCurves.Count}");
        return text.ToString();
    }
}
