namespace Clipt;

static class Program
{
    [STAThread]
    static void Main()
    {
        using var mutex = new Mutex(true, "Clipt.SingleInstance", out bool created);
        if (!created) return;

        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("Unhandled: " + e.ExceptionObject);
        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp());
    }
}
