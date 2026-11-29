namespace Clipt;

static class Log
{
    static readonly object L = new();

    public static void Write(string message)
    {
        try
        {
            lock (L)
            {
                Directory.CreateDirectory(Settings.Dir);
                var file = Path.Combine(Settings.Dir, "log.txt");
                if (File.Exists(file) && new FileInfo(file).Length > 1_000_000) File.Delete(file);
                File.AppendAllText(file, $"{DateTime.Now:HH:mm:ss} {message}{Environment.NewLine}");
            }
        }
        catch { }
    }
}
