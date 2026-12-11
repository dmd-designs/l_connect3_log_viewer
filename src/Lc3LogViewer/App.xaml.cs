using System.IO;
using System.Windows;
using Lc3LogViewer.Core;

namespace Lc3LogViewer;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length >= 2 && e.Args[0] == "--summary")
        {
            try
            {
                var bundle = BundleLoader.Load(e.Args[1]);
                var output = e.Args.Length >= 4 && e.Args[2] == "--out"
                    ? e.Args[3]
                    : Path.Combine(Path.GetTempPath(), "lc3-summary.txt");
                File.WriteAllText(output, SummaryText.Format(bundle));
                Shutdown(0);
            }
            catch (Exception ex)
            {
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "lc3-summary-error.txt"), ex.ToString());
                Shutdown(1);
            }

            return;
        }

        try
        {
            var window = new MainWindow();
            MainWindow = window;
            window.Show();
            var open = e.Args.FirstOrDefault(argument => !argument.StartsWith('-'));
            if (!string.IsNullOrWhiteSpace(open))
                window.OpenPath(open);
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "lc3-ui-error.txt"), ex.ToString());
            Shutdown(1);
        }
    }
}
