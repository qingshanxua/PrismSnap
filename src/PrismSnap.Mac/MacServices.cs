using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace PrismSnap.Mac;

public enum CaptureMode
{
    Region,
    Window,
    FullScreen,
    DelayedFullScreen
}

public sealed class RecordingHandle : IDisposable
{
    private readonly Process _process;
    public string OutputPath { get; }
    public bool IsRunning => !_process.HasExited;

    public RecordingHandle(Process process, string outputPath)
    {
        _process = process;
        OutputPath = outputPath;
    }

    public async Task StopAsync()
    {
        try
        {
            if (!_process.HasExited)
            {
                await _process.StandardInput.WriteAsync("q");
                await _process.StandardInput.FlushAsync();
                if (!_process.WaitForExit(5000))
                {
                    _process.Kill(true);
                }
            }
        }
        catch
        {
            try { if (!_process.HasExited) _process.Kill(true); } catch { }
        }
    }

    public void Dispose() => _process.Dispose();
}

public static class MacServices
{
    public static bool IsMacOS => RuntimeInformation.IsOSPlatform(OSPlatform.OSX);

    public static async Task<string?> CaptureScreenAsync(CaptureMode mode, int delaySeconds = 3)
    {
        if (!IsMacOS)
        {
            throw new PlatformNotSupportedException("Native screencapture is only available on macOS.");
        }

        var tempFile = Path.Combine(Path.GetTempPath(), $"prismsnap_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
        var args = new List<string> { "-x" };
        switch (mode)
        {
            case CaptureMode.Region:
                args.Add("-i");
                break;
            case CaptureMode.Window:
                args.Add("-i");
                args.Add("-w");
                break;
            case CaptureMode.FullScreen:
                break;
            case CaptureMode.DelayedFullScreen:
                args.Add("-T");
                args.Add(Math.Clamp(delaySeconds, 1, 30).ToString());
                break;
        }
        args.Add(tempFile);

        var psi = new ProcessStartInfo("screencapture")
        {
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start screencapture.");
        await proc.WaitForExitAsync();

        if (!File.Exists(tempFile) || new FileInfo(tempFile).Length == 0)
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
            return null;
        }
        return tempFile;
    }

    public static async Task<bool> CopyPngToClipboardAsync(byte[] pngBytes)
    {
        if (!IsMacOS) return false;

        var tempFile = Path.Combine(Path.GetTempPath(), $"prismsnap_clip_{Guid.NewGuid():N}.png");
        try
        {
            await File.WriteAllBytesAsync(tempFile, pngBytes);
            var escaped = tempFile.Replace("\\", "\\\\").Replace("\"", "\\\"");
            var script = $"set the clipboard to (read (POSIX file \"{escaped}\") as «class PNGf»)";
            var psi = new ProcessStartInfo("osascript")
            {
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add(script);

            using var proc = Process.Start(psi);
            if (proc is null) return false;
            await proc.WaitForExitAsync();
            return proc.ExitCode == 0;
        }
        finally
        {
            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
        }
    }

    public static string? FindFfmpeg()
    {
        var candidates = new[]
        {
            "/opt/homebrew/bin/ffmpeg",
            "/usr/local/bin/ffmpeg",
            "/usr/bin/ffmpeg",
            Path.Combine(AppContext.BaseDirectory, "ffmpeg")
        };
        foreach (var c in candidates)
        {
            if (File.Exists(c)) return c;
        }

        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var full = Path.Combine(dir.Trim(), IsMacOS ? "ffmpeg" : "ffmpeg.exe");
            if (File.Exists(full)) return full;
        }
        return null;
    }

    public static RecordingHandle StartScreenRecording(string outputPath, bool asGif = false, int fps = 24)
    {
        if (!IsMacOS)
        {
            throw new PlatformNotSupportedException("avfoundation screen recording is only available on macOS.");
        }

        var ffmpeg = FindFfmpeg() ?? throw new FileNotFoundException("FFmpeg not found. Install via `brew install ffmpeg`.");
        var psi = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardError = true
        };

        psi.ArgumentList.Add("-y");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("avfoundation");
        psi.ArgumentList.Add("-framerate");
        psi.ArgumentList.Add(fps.ToString());
        psi.ArgumentList.Add("-capture_cursor");
        psi.ArgumentList.Add("1");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add("1:none");

        if (asGif)
        {
            psi.ArgumentList.Add("-vf");
            psi.ArgumentList.Add("fps=12,scale=1280:-1:flags=lanczos");
        }
        else
        {
            psi.ArgumentList.Add("-c:v");
            psi.ArgumentList.Add("libx264");
            psi.ArgumentList.Add("-preset");
            psi.ArgumentList.Add("ultrafast");
            psi.ArgumentList.Add("-pix_fmt");
            psi.ArgumentList.Add("yuv420p");
        }

        psi.ArgumentList.Add(outputPath);

        var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start ffmpeg.");
        return new RecordingHandle(proc, outputPath);
    }
}

public static class Lang
{
    public static bool IsChinese { get; set; } = true;
    public static string T(string zh, string en) => IsChinese ? zh : en;
}
