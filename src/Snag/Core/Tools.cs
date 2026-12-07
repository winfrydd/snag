namespace Snag.Core;

/// <summary>Snag keeps its own yt-dlp, ffmpeg and Deno in a tools\ folder next to Snag.exe
/// (or %LOCALAPPDATA%\Snag\tools when the program folder isn't writable). It never uses copies on PATH.</summary>
public static class Tools
{
    static readonly string Beside = Path.Combine(AppContext.BaseDirectory, "tools");
    static readonly string Fallback = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Snag", "tools");

    static string? _dir;

    /// <summary>Where downloaded tools go.</summary>
    public static string Dir => _dir ??= Writable(Beside) ? Beside : Fallback;

    public static string? FindYtDlp() => FirstFile("yt-dlp.exe");

    /// <summary>Returns the folder holding ffmpeg.exe, or null.</summary>
    public static string? FindFfmpegDir()
    {
        var exe = FirstFile("ffmpeg.exe");
        return exe is null ? null : Path.GetDirectoryName(exe);
    }

    /// <summary>Deno runs YouTube's JavaScript challenges. Without it yt-dlp can miss the best formats.</summary>
    public static string? FindDeno() => FirstFile("deno.exe");

    /// <summary>Points yt-dlp at Snag's own Deno, when there is one.</summary>
    public static string[] JsRuntimeArgs() => FindDeno() is { } deno ? ["--js-runtimes", "deno:" + deno] : [];

    static string? FirstFile(string name) =>
        new[] { Beside, Fallback }.Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);

    static bool Writable(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            var probe = Path.Combine(dir, ".write-test");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch { return false; }
    }
}
