using System.Text.Json;

namespace Clipt;

public class Settings
{
    public int Fps { get; set; } = 60;
    public int BitrateMbps { get; set; } = 20;
    public int BufferSeconds { get; set; } = 30;
    /// <summary>0 = native resolution. Downscaling only applies to encoders that copy frames to the CPU (mf, x264).</summary>
    public int MaxHeight { get; set; } = 0;
    /// <summary>auto, nvenc, amf, mf or x264</summary>
    public string Encoder { get; set; } = "auto";
    public int MonitorIndex { get; set; } = 0;
    public uint HotkeyMods { get; set; } = 1;      // 1 = Alt, 2 = Ctrl, 4 = Shift, 8 = Win
    public uint HotkeyVk { get; set; } = 0x79;     // F10
    public string OutputDir { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Clipt");

    public static string Dir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Clipt");

    static string FilePath => Path.Combine(Dir, "settings.json");

    public static Settings Load()
    {
        Directory.CreateDirectory(Dir);
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
        }
        catch (Exception e) { Log.Write("Settings load failed: " + e.Message); }

        var s = new Settings();
        s.Save();
        return s;
    }

    public void Save() =>
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
}
