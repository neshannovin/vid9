using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using BatchVideoStudio.Core;

namespace BatchVideoStudio.App.Services;

public sealed record VideoMetadata(double DurationSeconds, int Width, int Height, double FramesPerSecond);

public sealed class FfmpegService
{
    public string FfmpegPath { get; }
    public string FfprobePath { get; }

    public FfmpegService()
    {
        FfmpegPath = ResolveExecutable("ffmpeg.exe", "ffmpeg");
        FfprobePath = ResolveExecutable("ffprobe.exe", "ffprobe");
    }

    private static string ResolveExecutable(string fileName, string pathCommand)
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "tools", fileName),
            Path.Combine(AppContext.BaseDirectory, fileName)
        };
        foreach (var candidate in candidates)
            if (File.Exists(candidate))
                return candidate;

        var pathValue = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var folder in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(folder.Trim(), fileName);
            if (File.Exists(candidate))
                return candidate;
            if (!OperatingSystem.IsWindows())
            {
                candidate = Path.Combine(folder.Trim(), pathCommand);
                if (File.Exists(candidate))
                    return candidate;
            }
        }

        throw new FileNotFoundException($"ابزار {fileName} پیدا نشد. پوشه tools باید همراه برنامه نصب شده باشد.");
    }

    public async Task ValidateToolsAsync(CancellationToken cancellationToken = default)
    {
        await CaptureAsync(FfmpegPath, new[] { "-hide_banner", "-version" }, cancellationToken);
        await CaptureAsync(FfprobePath, new[] { "-hide_banner", "-version" }, cancellationToken);
    }

    public async Task<VideoMetadata> ProbeAsync(string path, CancellationToken cancellationToken = default)
    {
        var output = await CaptureAsync(FfprobePath,
            new[]
            {
                "-v", "error",
                "-show_entries", "format=duration:stream=codec_type,width,height,duration,avg_frame_rate,r_frame_rate",
                "-of", "json",
                path
            }, cancellationToken);

        using var document = JsonDocument.Parse(output);
        var root = document.RootElement;
        var formatDuration = 0d;
        if (root.TryGetProperty("format", out var format) && format.TryGetProperty("duration", out var durationElement))
            double.TryParse(durationElement.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out formatDuration);

        var videoStream = root.GetProperty("streams").EnumerateArray()
            .FirstOrDefault(stream => stream.TryGetProperty("codec_type", out var type) && type.GetString() == "video");
        if (videoStream.ValueKind == JsonValueKind.Undefined)
            throw new InvalidOperationException($"فایل فاقد ترک ویدیویی است: {path}");

        var width = videoStream.GetProperty("width").GetInt32();
        var height = videoStream.GetProperty("height").GetInt32();
        var streamDuration = 0d;
        if (videoStream.TryGetProperty("duration", out var streamDurationElement))
            double.TryParse(streamDurationElement.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out streamDuration);
        var duration = streamDuration > 0 ? streamDuration : formatDuration;
        var fpsText = videoStream.TryGetProperty("avg_frame_rate", out var avg) ? avg.GetString() : null;
        var fps = ParseRate(fpsText);
        if (fps < 1 || fps > 240)
            fps = ParseRate(videoStream.TryGetProperty("r_frame_rate", out var rate) ? rate.GetString() : null);
        if (fps < 1 || fps > 240)
            fps = 30;
        if (duration <= 0 || width <= 0 || height <= 0)
            throw new InvalidOperationException($"اطلاعات مدت یا ابعاد ویدیو قابل تشخیص نیست: {path}");

        return new VideoMetadata(duration, width, height, fps);
    }

    public async Task<byte[]> ExtractThumbnailAsync(string path, double durationSeconds, CancellationToken cancellationToken = default)
    {
        var temp = Path.Combine(Path.GetTempPath(), $"bvs-thumb-{Guid.NewGuid():N}.jpg");
        try
        {
            var seek = Math.Max(0, Math.Min(durationSeconds * 0.18, Math.Max(0, durationSeconds - 0.05)));
            await CaptureAsync(FfmpegPath,
                new[]
                {
                    "-hide_banner", "-loglevel", "error", "-y",
                    "-ss", seek.ToString("0.###", CultureInfo.InvariantCulture),
                    "-i", path,
                    "-frames:v", "1",
                    "-vf", "scale=240:426:force_original_aspect_ratio=increase,crop=240:426",
                    "-q:v", "4",
                    temp
                }, cancellationToken);
            return await File.ReadAllBytesAsync(temp, cancellationToken);
        }
        finally
        {
            TryDelete(temp);
        }
    }

    public async Task<EncoderProfile> DetectBestHardwareEncoderAsync(QualityMode quality, CancellationToken cancellationToken = default)
    {
        var output = await CaptureAsync(FfmpegPath, new[] { "-hide_banner", "-encoders" }, cancellationToken);
        var candidates = new (string Name, EncoderKind Kind)[]
        {
            ("h264_nvenc", EncoderKind.H264Nvenc),
            ("h264_qsv", EncoderKind.H264Qsv),
            ("h264_amf", EncoderKind.H264Amf)
        };

        foreach (var candidate in candidates)
        {
            if (!output.Contains(candidate.Name, StringComparison.OrdinalIgnoreCase))
                continue;

            var profile = new EncoderProfile(candidate.Kind, quality);
            if (await TestEncoderAsync(profile, cancellationToken))
                return profile;
        }

        return new EncoderProfile(EncoderKind.LibX264, quality);
    }

    private async Task<bool> TestEncoderAsync(EncoderProfile profile, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            var args = new List<string>
            {
                "-hide_banner", "-loglevel", "error", "-f", "lavfi",
                "-i", "color=c=black:s=128x128:d=0.15", "-frames:v", "1", "-an", "-c:v"
            };
            args.Add(profile.Kind switch
            {
                EncoderKind.H264Nvenc => "h264_nvenc",
                EncoderKind.H264Qsv => "h264_qsv",
                EncoderKind.H264Amf => "h264_amf",
                _ => "libx264"
            });
            args.AddRange(new[] { "-f", "null", "-" });
            await CaptureAsync(FfmpegPath, args, timeout.Token);
            return true;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch
        {
            return false;
        }
    }

    public async Task<ExportResult> ExportBatchAsync(
        IReadOnlyList<ExportJob> jobs,
        ExportSettings settings,
        IProgress<ExportProgress>? progress,
        Action<string>? log,
        CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        var succeeded = 0;
        var failed = 0;
        var cancelled = false;

        var cpuProfile = new EncoderProfile(EncoderKind.LibX264, settings.Quality);
        var activeProfile = settings.PreferHardwareEncoder
            ? await DetectBestHardwareEncoderAsync(settings.Quality, cancellationToken)
            : cpuProfile;

        log?.Invoke(activeProfile.IsHardware
            ? $"شتاب‌دهنده سخت‌افزاری فعال شد: {activeProfile.DisplayName}"
            : "پردازش با x264 روی CPU انجام می‌شود؛ تعداد تردها برای مصرف متعادل محدود شده است.");

        for (var index = 0; index < jobs.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var job = jobs[index];
            try
            {
                log?.Invoke($"شروع {index + 1} از {jobs.Count}: {Path.GetFileName(job.SourcePath)}");
                try
                {
                    await ExportOneAsync(job, settings, activeProfile, index, jobs.Count, progress, cancellationToken);
                }
                catch (Exception hardwareError) when (activeProfile.IsHardware && hardwareError is not OperationCanceledException)
                {
                    log?.Invoke($"شتاب‌دهنده سخت‌افزاری در این سیستم پایدار نبود؛ انتقال به CPU: {hardwareError.Message}");
                    activeProfile = cpuProfile;
                    await ExportOneAsync(job, settings, activeProfile, index, jobs.Count, progress, cancellationToken);
                }

                succeeded++;
                progress?.Report(new ExportProgress(index + 1, jobs.Count, job.SourcePath, 100, "ذخیره شد"));
                log?.Invoke($"ذخیره شد: {job.OutputPath}");
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
                break;
            }
            catch (Exception exception)
            {
                failed++;
                errors.Add($"{job.SourcePath}: {exception.Message}");
                log?.Invoke($"خطا: {Path.GetFileName(job.SourcePath)} — {exception.Message}");
            }
        }

        return new ExportResult(succeeded, failed, cancelled, errors);
    }

    private async Task ExportOneAsync(
        ExportJob job,
        ExportSettings settings,
        EncoderProfile encoder,
        int jobIndex,
        int jobCount,
        IProgress<ExportProgress>? progress,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(job.OutputPath) ?? AppContext.BaseDirectory;
        Directory.CreateDirectory(directory);
        var temporaryOutput = Path.Combine(directory,
            $".{Path.GetFileNameWithoutExtension(job.OutputPath)}.{Guid.NewGuid():N}.partial.mp4");

        try
        {
            var arguments = FfmpegCommandBuilder.BuildArguments(job, settings, encoder, temporaryOutput);
            using var process = new Process { StartInfo = CreateStartInfo(FfmpegPath, arguments) };
            if (!process.Start())
                throw new InvalidOperationException("اجرای FFmpeg شروع نشد.");

            using var registration = cancellationToken.Register(() =>
            {
                try
                {
                    if (!process.HasExited)
                        process.Kill(entireProcessTree: true);
                }
                catch { }
            });

            var stderrTask = process.StandardError.ReadToEndAsync();
            while (true)
            {
                var line = await process.StandardOutput.ReadLineAsync(cancellationToken);
                if (line is null)
                    break;

                if (line.StartsWith("out_time_us=", StringComparison.Ordinal))
                {
                    if (long.TryParse(line.AsSpan("out_time_us=".Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out var microseconds))
                    {
                        var seconds = microseconds / 1_000_000d;
                        var percent = Math.Clamp(seconds / Math.Max(job.DurationSeconds, 0.01) * 100d, 0, 99.9);
                        progress?.Report(new ExportProgress(jobIndex + 1, jobCount, job.SourcePath, percent, "در حال پردازش"));
                    }
                }
            }

            await process.WaitForExitAsync(cancellationToken);
            var stderr = await stderrTask;
            cancellationToken.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr) ? $"FFmpeg با کد {process.ExitCode} متوقف شد." : stderr.Trim());
            if (!File.Exists(temporaryOutput) || new FileInfo(temporaryOutput).Length == 0)
                throw new InvalidOperationException("فایل خروجی ساخته نشد یا خالی است.");

            if (File.Exists(job.OutputPath))
                File.Delete(job.OutputPath);
            File.Move(temporaryOutput, job.OutputPath);
        }
        catch
        {
            TryDelete(temporaryOutput);
            throw;
        }
    }

    private static ProcessStartInfo CreateStartInfo(string executable, IEnumerable<string> arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);
        return startInfo;
    }

    private static async Task<string> CaptureAsync(string executable, IEnumerable<string> arguments, CancellationToken cancellationToken)
    {
        using var process = new Process { StartInfo = CreateStartInfo(executable, arguments) };
        if (!process.Start())
            throw new InvalidOperationException($"اجرای {Path.GetFileName(executable)} شروع نشد.");

        using var registration = cancellationToken.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
            }
            catch { }
        });

        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await process.WaitForExitAsync(cancellationToken);
        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        cancellationToken.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr) ? $"فرمان ناموفق بود: {process.ExitCode}" : stderr.Trim());
        return stdout;
    }

    private static double ParseRate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return 0;
        var parts = value.Split('/');
        if (parts.Length == 2 &&
            double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var numerator) &&
            double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var denominator) && denominator != 0)
            return numerator / denominator;
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var direct) ? direct : 0;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch { }
    }
}
