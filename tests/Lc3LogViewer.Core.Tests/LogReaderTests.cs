using System.IO.Compression;
using System.Text;
using Lc3LogViewer.Core;

namespace Lc3LogViewer.Core.Tests;

public class LogReaderTests
{
    private const string Sample = @"C:\Users\dmd666\Downloads\20261211-L-Connect 3 log";

    [Fact]
    public void Clef_RendersStructuredValuesAndErrors()
    {
        var started = """{"@t":"2026-12-11T17:54:14.0342550Z","@mt":"Service starting. {@e}","e":{"Tick":21921},"pid":6384,"pname":"L-Connect-Service","tid":5}""";
        var entry = ClefParser.Parse(started, "Service", "service.log", null);
        Assert.Contains("21921", entry.Message);
        Assert.Equal("Information", entry.Level);
        Assert.Equal(6384, entry.ProcessId);
        Assert.Equal(2026, entry.Timestamp!.Value.Year);

        var failed = """{"@t":"2026-12-11T17:54:33.2697218Z","@mt":"First service ping failed.","@l":"Error","@x":"System.Net.WebException: The operation has timed out","pid":1,"pname":"L-Connect 3","tid":1}""";
        var error = ClefParser.Parse(failed, "Application", "app.log", null);
        Assert.Equal("Error", error.Level);
        Assert.Contains("WebException", error.Exception);
    }

    [Fact]
    public void TinyExport_ReadsGzipSettingsDeviceAndProfile()
    {
        var root = Path.Combine(Path.GetTempPath(), "lc3-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "logs"));
        Directory.CreateDirectory(Path.Combine(root, "device", "sample"));
        Directory.CreateDirectory(Path.Combine(root, "profile"));
        WriteGzip(Path.Combine(root, "common"), """{"ServicePort":11021,"CurrentLocale":"en-US"}""");
        WriteGzip(Path.Combine(root, "L-Connect 3"), """{"TemperatureUnit":0,"MinimizeToTrayOnClose":true}""");
        WriteGzip(Path.Combine(root, "device", "sample", "curve"), """{"DeviceID":"dev-1","Type":"FanGroupSpeed0","Data":{"MaxSpeed":2100,"Phases":[{"Temperature":25,"Speed":400},{"Temperature":80,"Speed":1800}]}}""");
        WriteGzip(Path.Combine(root, "profile", "fan"), """{"SubProfiles":[{"GroupName":"Port1","FanQuantity":3,"RPMSetting":{"Mode":2,"Profiles":{"Quiet":{"Mode":0,"FanSize":120,"RPMReferenceSource":0,"PhaseInfos":{"Size120mm|CPU|Curve":{"Phases":[{"Temperature":25,"Speed":210}]}}},"HighSpeed":{"Mode":2,"FanSize":120,"RPMReferenceSource":0,"PhaseInfos":{"Size120mm|CPU|Curve":{"MinSpeed":210,"MaxSpeed":2100,"Phases":[{"Temperature":25,"Speed":500},{"Temperature":90,"Speed":2100}]},"Size120mm|GPU|Curve":{"Phases":[{"Temperature":25,"Speed":900}]}}}}}}]}""");
        File.WriteAllText(Path.Combine(root, "logs", "L-Connect 3-20261211.log"),
            """{"@t":"2026-12-11T17:54:20.5846297Z","@mt":"L-Connect 3 version: v2.1.21-test","pid":1,"pname":"L-Connect 3","tid":1}""" + Environment.NewLine);

        try
        {
            var bundle = BundleLoader.Load(root);
            Assert.Equal(11021, bundle.Software.ServicePort);
            Assert.Equal("en-US", bundle.Software.Locale);
            Assert.Equal("v2.1.21-test", bundle.Software.DetailedVersion);
            Assert.Contains(bundle.AppSettings, item => item.Value == "Celsius");
            var record = Assert.Single(Assert.Single(bundle.DeviceGroups).Records);
            Assert.Equal("Fan curve · port 1", record.Title);
            Assert.Equal("1800", Assert.Single(record.Curves).Points.Last().SpeedText);
            var group = Assert.Single(Assert.Single(bundle.Profiles).Groups);
            Assert.Equal("High", group.SelectedPreset);
            var curve = Assert.Single(group.ActiveCurves);
            Assert.Equal("120 mm · CPU · Curve", curve.Title);
            Assert.Equal("500", curve.Points[0].SpeedText);
            Assert.DoesNotContain("GPU", curve.Title);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task SampleExport_IsReadable()
    {
        Assert.True(Directory.Exists(Sample), "The extracted L-Connect 3 log folder is required.");
        var bundle = await BundleLoader.LoadAsync(Sample);

        Assert.Equal("2.1.21.0", bundle.Software.Version);
        Assert.Contains("v2.1.21", bundle.Software.DetailedVersion);
        Assert.Equal(11021, bundle.Software.ServicePort);
        Assert.Equal("DESKTOP-DNKJBEQ", bundle.Computer.Name);
        Assert.Contains("9950X3D", bundle.Computer.Cpu);
        Assert.Contains("5080", bundle.Computer.Gpu);
        Assert.Contains(bundle.Controllers, controller => controller.Type == "SLInfinity" && controller.Version == "1.4");
        Assert.Contains(bundle.DeviceGroups, group => group.Title.Contains("SL Infinity", StringComparison.Ordinal));
        Assert.Contains(bundle.AppSettings, item => item.Label == "Temperature Unit" && item.Value == "Celsius");

        var profile = Assert.Single(bundle.Profiles, item => item.Title.Contains("SL Infinity", StringComparison.Ordinal));
        Assert.Contains(profile.Groups, group => group.SelectedPreset == "High" && group.ActiveCurves.Count > 0);
        Assert.Contains(bundle.Profiles, item => item.Effects.Any(effect => effect.IsSelected));
        Assert.Contains(bundle.SensorAssignments, item => item.Role == "GPU Temperature" && item.Sensor.Contains("5080", StringComparison.Ordinal));
        Assert.True(bundle.Sensors.Count > 50);
        Assert.True(bundle.PnpDevices.Count > 20);
        Assert.Contains(bundle.PnpDevices, device => device.Properties.Any(property => property.Value.Contains("HID", StringComparison.OrdinalIgnoreCase)));

        Assert.Contains(bundle.Entries, entry => entry.Source == "Application" && entry.Level == "Error" && entry.Message.Contains("service ping", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(bundle.Entries, entry => entry.Source == "Service");
        Assert.Contains(bundle.Entries, entry => entry.Source == "Watcher");
        Assert.Contains(bundle.Entries, entry => entry.Source == "Editor");
        Assert.Contains(bundle.Entries, entry => entry.Source == "SLV3");
        Assert.Contains(bundle.Entries, entry => entry.Source == "CefSharp" && entry.Level == "Error");
        Assert.Contains(bundle.Entries, entry => entry.Source == "OpenRGB" && entry.Level == "Error");
        Assert.Contains(bundle.Entries, entry => entry.Source == "Event log");
        Assert.Contains(bundle.Entries, entry => entry.Source == "Export");
        Assert.True(bundle.Entries.Count > 1000);
        Assert.DoesNotContain(bundle.Warnings, warning => warning.Contains("metadata.json:", StringComparison.Ordinal));
    }

    private static void WriteGzip(string path, string json)
    {
        using var file = File.Create(path);
        using var gzip = new GZipStream(file, CompressionLevel.SmallestSize);
        gzip.Write(Encoding.UTF8.GetBytes(json));
    }
}
