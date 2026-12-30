using System.Globalization;
using AuthoDeck.App;
using AuthoDeck;
using Photino.NET;

// The web view of macOS and Windows only works on the main thread, so nothing here awaits before the window is closed.
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var silent = args.Contains("--silent");       // a clock instead of sound, and no plays counted on Audius
        var noWindow = args.Contains("--no-window");  // only the address, for tests in a browser

        PhotinoWindow? window = null;
        try
        {
            using var studio = new Studio(silent);
            using var server = new AppServer(studio);
            studio.StartCalm();
            if (noWindow)
            {
                Console.WriteLine($"AuthoDeck is at {server.Url}  Ctrl+C ends it.");
                using var stop = new ManualResetEventSlim();
                Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Set(); };
                stop.Wait();
                return 0;
            }
            window = new PhotinoWindow()
                .SetLogVerbosity(0)
                .SetTitle("AuthoDeck")
                .SetUseOsDefaultSize(false).SetSize(1480, 920).SetMinSize(1080, 680).Center()
                .SetContextMenuEnabled(false).SetDevToolsEnabled(args.Contains("--dev"));
            if (!OperatingSystem.IsMacOS()) window.SetIconFile(Path.Combine(AppContext.BaseDirectory, "icon.png")); // a Mac takes it from the app bundle
            // Photino 4.0 on a Mac gives a new window a random size, so the size is set again as soon as the window exists.
            window.RegisterWindowCreatedHandler((_, _) =>
            {
                var screen = window.MainMonitor.WorkArea;
                window.SetSize(Math.Min(1480, screen.Width), Math.Min(920, screen.Height)).Center();
            });
            window.Load(new Uri(server.Url));
            window.WaitForClose();
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e);
            window?.ShowMessage("AuthoDeck has to close", e.Message);
            return 1;
        }
    }
}
