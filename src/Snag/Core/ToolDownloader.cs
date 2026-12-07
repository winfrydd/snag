using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace Snag.Core;

/// <summary>Downloads yt-dlp and ffmpeg from the official yt-dlp GitHub releases into <see cref="Tools.Dir"/>.
/// Every file is checked against the SHA-256 checksums published with the release before it is used.</summary>
public static class ToolDownloader
{
    const string YtDlpBase = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/";
    // yt-dlp's own ffmpeg builds (patched for yt-dlp; recommended by the yt-dlp project).
    const string FfmpegBase = "https://github.com/yt-dlp/FFmpeg-Builds/releases/download/latest/";
    const string FfmpegZip = "ffmpeg-master-latest-win64-gpl.zip";

    static readonly HttpClient Http = CreateClient();

    static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Snag");
        return c;
    }

    public static async Task GetYtDlpAsync(IProgress<string> progress, CancellationToken ct)
    {
        var dir = Tools.Dir;
        Directory.CreateDirectory(dir);
        progress.Report("Getting yt-dlp…");
        var expected = HashFor(await Http.GetStringAsync(YtDlpBase + "SHA2-256SUMS", ct), "yt-dlp.exe");

        var part = Path.Combine(dir, "yt-dlp.exe.part");
        try
        {
            await DownloadAsync(YtDlpBase + "yt-dlp.exe", part, "yt-dlp", progress, ct);
            await VerifyAsync(part, expected, ct);
            File.Move(part, Path.Combine(dir, "yt-dlp.exe"), overwrite: true);
        }
        finally { TryDelete(part); }
    }

    public static async Task GetFfmpegAsync(IProgress<string> progress, CancellationToken ct)
    {
        var dir = Tools.Dir;
        Directory.CreateDirectory(dir);
        progress.Report("Getting ffmpeg…");
        var expected = HashFor(await Http.GetStringAsync(FfmpegBase + "checksums.sha256", ct), FfmpegZip);

        var zipPath = Path.Combine(dir, "ffmpeg.zip.part");
        try
        {
            await DownloadAsync(FfmpegBase + FfmpegZip, zipPath, "ffmpeg", progress, ct);
            await VerifyAsync(zipPath, expected, ct);
            progress.Report("Unpacking ffmpeg…");
            await Task.Run(() =>
            {
                using var zip = ZipFile.OpenRead(zipPath);
                foreach (var name in new[] { "ffprobe.exe", "ffmpeg.exe" }) // ffmpeg.exe last: it marks the set as complete
                {
                    var entry = zip.Entries.FirstOrDefault(e => e.FullName.EndsWith("/bin/" + name, StringComparison.OrdinalIgnoreCase))
                        ?? throw new InvalidDataException($"{name} is missing from the ffmpeg download.");
                    var part = Path.Combine(dir, name + ".part");
                    entry.ExtractToFile(part, overwrite: true);
                    File.Move(part, Path.Combine(dir, name), overwrite: true);
                }
            }, ct);
        }
        finally { TryDelete(zipPath); }
    }

    const string DenoBase = "https://github.com/denoland/deno/releases/latest/download/";
    const string DenoZip = "deno-x86_64-pc-windows-msvc.zip";

    public static async Task GetDenoAsync(IProgress<string> progress, CancellationToken ct)
    {
        var dir = Tools.Dir;
        Directory.CreateDirectory(dir);
        progress.Report("Getting Deno…");
        // Deno publishes one checksum per file (PowerShell Get-FileHash output): take the 64-hex hash in it.
        var sum = await Http.GetStringAsync(DenoBase + DenoZip + ".sha256sum", ct);
        var expected = System.Text.RegularExpressions.Regex.Match(sum, "\\b[0-9A-Fa-f]{64}\\b").Value.ToLowerInvariant();
        if (expected.Length != 64) throw new InvalidDataException("No published checksum for Deno.");

        var zipPath = Path.Combine(dir, "deno.zip.part");
        try
        {
            await DownloadAsync(DenoBase + DenoZip, zipPath, "Deno", progress, ct);
            await VerifyAsync(zipPath, expected, ct);
            progress.Report("Unpacking Deno…");
            await Task.Run(() =>
            {
                using var zip = ZipFile.OpenRead(zipPath);
                var entry = zip.Entries.FirstOrDefault(e => e.Name.Equals("deno.exe", StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidDataException("deno.exe is missing from the Deno download.");
                var part = Path.Combine(dir, "deno.exe.part");
                entry.ExtractToFile(part, overwrite: true);
                File.Move(part, Path.Combine(dir, "deno.exe"), overwrite: true);
            }, ct);
        }
        finally { TryDelete(zipPath); }
    }

    /// <summary>Finds the hash for <paramref name="file"/> in a "hash  name" checksum list.</summary>
    internal static string HashFor(string sums, string file)
    {
        foreach (var raw in sums.Split('\n'))
        {
            var parts = raw.Trim().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && parts[1].TrimStart('*', '.', '/') == file && parts[0].Length == 64)
                return parts[0].ToLowerInvariant();
        }
        throw new InvalidDataException($"No published checksum for {file}.");
    }

    static async Task DownloadAsync(string url, string target, string label, IProgress<string> progress, CancellationToken ct)
    {
        using var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength;
        await using var src = await resp.Content.ReadAsStreamAsync(ct);
        await using var dst = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true);

        var buf = new byte[1 << 16];
        long done = 0;
        int lastPct = -1, n;
        while ((n = await src.ReadAsync(buf, ct)) > 0)
        {
            await dst.WriteAsync(buf.AsMemory(0, n), ct);
            done += n;
            var pct = total > 0 ? (int)(done * 100 / total.Value) : -1;
            if (pct != lastPct)
            {
                lastPct = pct;
                progress.Report(pct >= 0 ? $"Getting {label}… {pct}%" : $"Getting {label}… {done / (1 << 20)} MB");
            }
        }
    }

    static async Task VerifyAsync(string file, string expected, CancellationToken ct)
    {
        await using var fs = File.OpenRead(file);
        var actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, ct));
        if (actual != expected)
            throw new InvalidDataException($"{Path.GetFileName(file).Replace(".part", "")} failed its checksum check, so Snag didn't keep it.");
    }

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
