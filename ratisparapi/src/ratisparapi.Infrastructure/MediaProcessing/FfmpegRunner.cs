using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ratisparapi.Application.Options;

namespace ratisparapi.Infrastructure.MediaProcessing;

public sealed record ProbeResult(double DurationSeconds, bool HasVideo, bool HasAudio, int? Width, int? Height, string? VideoCodec, string? AudioCodec,
    string FormatName, int Rotation);

/// <summary>
/// Runs ffmpeg/ffprobe safely: fixed executable paths from configuration, arguments passed as an argument list (never through a shell),
/// only server-generated file paths, a hard timeout that kills the process tree, below-normal priority and a global concurrency cap.
/// </summary>
public sealed class FfmpegRunner(IOptions<FfmpegOptions> options, ILogger<FfmpegRunner> logger)
{
    private readonly FfmpegOptions _o = options.Value;
    private static SemaphoreSlim? _gate;
    private SemaphoreSlim Gate => LazyInitializer.EnsureInitialized(ref _gate, () => new SemaphoreSlim(_o.MaxConcurrentJobs, _o.MaxConcurrentJobs))!;

    public async Task<ProbeResult> ProbeAsync(string input, CancellationToken ct)
    {
        var (code, stdout, stderr) = await RunAsync(_o.FfprobePath,
            ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", input], ct, captureBinary: false);
        if (code != 0) throw new MediaProcessingException("The file could not be read as media.", stderr);

        using var json = JsonDocument.Parse(stdout.Length == 0 ? "{}" : Encoding.UTF8.GetString(stdout));
        var root = json.RootElement;
        double duration = 0;
        string format = "";
        if (root.TryGetProperty("format", out var fmt))
        {
            if (fmt.TryGetProperty("duration", out var d) && double.TryParse(d.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var dv)) duration = dv;
            format = fmt.TryGetProperty("format_name", out var fn) ? fn.GetString() ?? "" : "";
        }
        bool hasVideo = false, hasAudio = false;
        int? width = null, height = null;
        string? vcodec = null, acodec = null;
        var rotation = 0;
        if (root.TryGetProperty("streams", out var streams))
        {
            foreach (var s in streams.EnumerateArray())
            {
                var type = s.TryGetProperty("codec_type", out var t) ? t.GetString() : null;
                var isCover = s.TryGetProperty("disposition", out var disp) && disp.TryGetProperty("attached_pic", out var ap) && ap.GetInt32() == 1;
                if (type == "video" && !hasVideo && !isCover)
                {
                    hasVideo = true;
                    width = s.TryGetProperty("width", out var w) ? w.GetInt32() : null;
                    height = s.TryGetProperty("height", out var h) ? h.GetInt32() : null;
                    vcodec = s.TryGetProperty("codec_name", out var c) ? c.GetString() : null;
                    if (s.TryGetProperty("side_data_list", out var sd))
                        foreach (var item in sd.EnumerateArray())
                            if (item.TryGetProperty("rotation", out var r) && r.TryGetInt32(out var rot)) rotation = rot;
                    if (duration <= 0 && s.TryGetProperty("duration", out var sdur) &&
                        double.TryParse(sdur.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var sv)) duration = sv;
                }
                else if (type == "audio" && !hasAudio)
                {
                    hasAudio = true;
                    acodec = s.TryGetProperty("codec_name", out var c) ? c.GetString() : null;
                }
            }
        }
        return new ProbeResult(duration, hasVideo, hasAudio, width, height, vcodec, acodec, format, rotation);
    }

    public async Task RunFfmpegAsync(IReadOnlyList<string> args, CancellationToken ct)
    {
        var full = new List<string> { "-hide_banner", "-nostdin", "-y", "-loglevel", "error", "-threads", _o.ThreadsPerJob.ToString(CultureInfo.InvariantCulture) };
        full.AddRange(args);
        var (code, _, stderr) = await RunAsync(_o.FfmpegPath, full, ct, captureBinary: false);
        if (code != 0) throw new MediaProcessingException("Media conversion failed.", stderr);
    }

    /// <summary>Runs ffmpeg and returns raw stdout bytes (used for PCM waveform extraction).</summary>
    public async Task<byte[]> RunFfmpegToBytesAsync(IReadOnlyList<string> args, CancellationToken ct)
    {
        var full = new List<string> { "-hide_banner", "-nostdin", "-loglevel", "error" };
        full.AddRange(args);
        var (code, stdout, stderr) = await RunAsync(_o.FfmpegPath, full, ct, captureBinary: true);
        if (code != 0) throw new MediaProcessingException("Audio analysis failed.", stderr);
        return stdout;
    }

    public async Task<bool> IsAvailableAsync(CancellationToken ct)
    {
        try
        {
            var (code, _, _) = await RunAsync(_o.FfmpegPath, ["-version"], ct, captureBinary: false, useGate: false);
            var (code2, _, _) = await RunAsync(_o.FfprobePath, ["-version"], ct, captureBinary: false, useGate: false);
            return code == 0 && code2 == 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    private async Task<(int Code, byte[] Stdout, string Stderr)> RunAsync(string exe, IReadOnlyList<string> args, CancellationToken ct,
        bool captureBinary, bool useGate = true)
    {
        if (useGate) await Gate.WaitAsync(ct);
        try
        {
            var psi = new ProcessStartInfo(exe)
            {
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = false,
                UseShellExecute = false, CreateNoWindow = true
            };
            foreach (var a in args) psi.ArgumentList.Add(a);

            using var process = new Process { StartInfo = psi };
            if (!process.Start()) throw new MediaProcessingException("Could not start media tool.", exe);
            try { process.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { /* not permitted on some hosts */ }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(_o.TimeoutSeconds));
            var stdoutTask = ReadAllAsync(process.StandardOutput.BaseStream, timeout.Token);
            var stderrTask = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                if (ct.IsCancellationRequested) throw;
                throw new MediaProcessingException("Media processing timed out.", $"{exe} exceeded {_o.TimeoutSeconds}s");
            }
            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            if (process.ExitCode != 0) logger.LogDebug("{Exe} exited with {Code}: {Error}", Path.GetFileName(exe), process.ExitCode, Truncate(stderr));
            return (process.ExitCode, stdout, stderr);
        }
        finally
        {
            if (useGate) Gate.Release();
        }
    }

    private static async Task<byte[]> ReadAllAsync(Stream s, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        await s.CopyToAsync(ms, ct);
        return ms.ToArray();
    }

    private static string Truncate(string s) => s.Length > 2000 ? s[..2000] : s;
}

/// <summary>A processing failure with a safe client message and an internal diagnostic detail (logged, never returned).</summary>
public sealed class MediaProcessingException(string userMessage, string? detail = null) : Exception(userMessage)
{
    public string? Detail { get; } = detail;
    public bool Permanent { get; init; } = true;
}
