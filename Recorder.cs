using System.Diagnostics;
using System.Text;

namespace Clipt;

/// <summary>
/// Runs FFmpeg in the background writing 2-second MPEG-TS segments. Old segments are pruned so only
/// the last ~30s stays on disk. Saving a clip stitches the newest segments together with stream copy,
/// so it is instant and does no re-encoding.
/// </summary>
public sealed class Recorder : IDisposable
{
    const int SegSeconds = 2;

    readonly Settings _s;
    readonly string _bufDir;
    readonly string _ffmpeg;
    Process? _proc;
    System.Threading.Timer? _janitor;
    volatile bool _saving;

    public string ActiveEncoder { get; private set; } = "";
    public bool IsRecording => _proc is { HasExited: false };
    public event Action? Stopped;

    record Profile(string Name, string Graph, string Codec);

    public Recorder(Settings s)
    {
        _s = s;
        _ffmpeg = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
        _bufDir = Path.Combine(Path.GetTempPath(), "Clipt", "buffer");
        Directory.CreateDirectory(_bufDir);
    }

    IEnumerable<Profile> Profiles()
    {
        string br = $"{_s.BitrateMbps}M";
        int gop = _s.Fps * SegSeconds;
        string dd = $"ddagrab=output_idx={_s.MonitorIndex}:framerate={_s.Fps}:draw_mouse=1";
        string scale = _s.MaxHeight > 0 ? $",scale=-2:{_s.MaxHeight}:flags=fast_bilinear" : "";
        string cpu = $"{dd},hwdownload,format=bgra{scale},format=nv12";

        // GPU-direct paths: frames never touch the CPU.
        yield return new("nvenc", dd,
            $"-c:v h264_nvenc -preset p3 -tune ll -rc cbr -b:v {br} -maxrate {br} -bufsize {br} -g {gop}");
        yield return new("amf", dd,
            $"-c:v h264_amf -usage lowlatency -quality speed -rc cbr -b:v {br} -g {gop}");
        // Media Foundation hardware encoder (works on most GPUs, including Snapdragon).
        yield return new("mf", cpu, $"-c:v h264_mf -hw_encoding 1 -b:v {br} -g {gop}");
        // Software fallback.
        yield return new("x264", cpu,
            $"-c:v libx264 -preset ultrafast -tune zerolatency -b:v {br} -maxrate {br} -bufsize {br} -g {gop}");
    }

    public async Task<bool> StartAsync()
    {
        Stop();
        if (!File.Exists(_ffmpeg))
        {
            Log.Write("ffmpeg.exe not found next to Clipt.exe");
            return false;
        }

        var list = _s.Encoder.Equals("auto", StringComparison.OrdinalIgnoreCase)
            ? Profiles()
            : Profiles().Where(p => p.Name.Equals(_s.Encoder, StringComparison.OrdinalIgnoreCase));

        foreach (var p in list)
        {
            if (await TryStartAsync(p))
            {
                ActiveEncoder = p.Name;
                _janitor = new System.Threading.Timer(_ => Prune(), null, 2000, 2000);
                Log.Write($"Recording with '{p.Name}'");
                return true;
            }
        }
        Log.Write("No encoder worked");
        return false;
    }

    async Task<bool> TryStartAsync(Profile p)
    {
        Cleanup();
        Log.Write($"Trying encoder '{p.Name}'");

        string outPattern = Path.Combine(_bufDir, "seg_%06d.ts");
        string args = $"-hide_banner -loglevel warning -f lavfi -i \"{p.Graph}\" {p.Codec} -an " +
                      $"-f segment -segment_time {SegSeconds} -segment_format mpegts -reset_timestamps 1 \"{outPattern}\"";

        var psi = new ProcessStartInfo(_ffmpeg, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardInput = true
        };

        Process proc;
        try { proc = Process.Start(psi)!; }
        catch (Exception e) { Log.Write("Could not start ffmpeg: " + e.Message); return false; }

        proc.ErrorDataReceived += (_, e) => { if (e.Data != null) Log.Write("[ffmpeg] " + e.Data); };
        proc.BeginErrorReadLine();

        for (int i = 0; i < 10; i++)
        {
            await Task.Delay(500);
            if (proc.HasExited)
            {
                Log.Write($"'{p.Name}' exited early with code {proc.ExitCode}");
                return false;
            }
        }

        if (Directory.GetFiles(_bufDir, "seg_*.ts").Length == 0)
        {
            Log.Write($"'{p.Name}' produced no output");
            try { proc.Kill(true); } catch { }
            return false;
        }

        _proc = proc;
        proc.EnableRaisingEvents = true;
        proc.Exited += (_, _) => { if (ReferenceEquals(_proc, proc)) Stopped?.Invoke(); };
        return true;
    }

    void Prune()
    {
        if (_saving) return;
        try
        {
            int keep = _s.BufferSeconds / SegSeconds + 3;
            var files = new DirectoryInfo(_bufDir).GetFiles("seg_*.ts").OrderBy(f => f.Name).ToList();
            for (int i = 0; i < files.Count - keep; i++) files[i].Delete();
        }
        catch { }
    }

    void Cleanup()
    {
        try { foreach (var f in Directory.GetFiles(_bufDir)) File.Delete(f); } catch { }
    }

    /// <summary>Saves the last BufferSeconds of gameplay. Returns the clip path, or null on failure.</summary>
    public async Task<string?> SaveClipAsync()
    {
        _saving = true;
        try
        {
            var files = new DirectoryInfo(_bufDir).GetFiles("seg_*.ts").OrderBy(f => f.Name).ToList();
            if (files.Count < 2) return null;
            files.RemoveAt(files.Count - 1); // newest one is still being written

            int want = _s.BufferSeconds / SegSeconds;
            var pick = files.Skip(Math.Max(0, files.Count - want)).ToList();

            Directory.CreateDirectory(_s.OutputDir);
            string outFile = Path.Combine(_s.OutputDir, $"Clip_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.mp4");
            string listFile = Path.Combine(_bufDir, "list.txt");

            var sb = new StringBuilder();
            foreach (var f in pick)
                sb.AppendLine($"file '{f.FullName.Replace('\\', '/').Replace("'", "'\\''")}'");
            await File.WriteAllTextAsync(listFile, sb.ToString());

            var psi = new ProcessStartInfo(_ffmpeg,
                $"-y -hide_banner -loglevel error -f concat -safe 0 -i \"{listFile}\" -c copy -movflags +faststart \"{outFile}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };

            using var p = Process.Start(psi)!;
            string err = await p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync();

            if (p.ExitCode != 0 || !File.Exists(outFile))
            {
                Log.Write("Save failed: " + err);
                return null;
            }
            Log.Write($"Saved {outFile} ({pick.Count * SegSeconds}s)");
            return outFile;
        }
        catch (Exception e)
        {
            Log.Write("Save error: " + e);
            return null;
        }
        finally { _saving = false; }
    }

    public void Stop()
    {
        _janitor?.Dispose();
        _janitor = null;

        var p = _proc;
        _proc = null;
        if (p == null) return;
        try
        {
            if (!p.HasExited)
            {
                try { p.StandardInput.Write("q"); p.StandardInput.Flush(); } catch { }
                if (!p.WaitForExit(2000)) p.Kill(true);
            }
        }
        catch (Exception e) { Log.Write("Stop error: " + e.Message); }
        p.Dispose();
    }

    public void Dispose() { Stop(); Cleanup(); }
}
