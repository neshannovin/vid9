using System.Globalization;

namespace BatchVideoStudio.Core;

public static class FfmpegCommandBuilder
{
    public static IReadOnlyList<string> BuildArguments(
        ExportJob job,
        ExportSettings settings,
        EncoderProfile encoder,
        string temporaryOutputPath)
    {
        var width = Math.Max(2, CropGeometry.MakeEven(settings.Width));
        var height = Math.Max(4, CropGeometry.MakeEven(settings.Height));
        var fps = Math.Clamp(settings.FramesPerSecond, 1, 120);
        var filter = CropGeometry.BuildFilterGraph(width, height, job.BoundaryPercent);
        var args = new List<string>
        {
            "-hide_banner",
            "-loglevel", "error",
            "-nostdin",
            "-y",
            "-i", job.SourcePath,
            "-stream_loop", "-1",
            "-i", job.ReplacementPath,
            "-filter_complex_threads", "2",
            "-filter_complex", filter,
            "-map", "[vout]",
            "-map", "0:a?",
            "-map_metadata", "0",
            "-c:v"
        };

        args.Add(encoder.Kind switch
        {
            EncoderKind.H264Nvenc => "h264_nvenc",
            EncoderKind.H264Qsv => "h264_qsv",
            EncoderKind.H264Amf => "h264_amf",
            _ => "libx264"
        });

        AddEncoderQuality(args, encoder);
        args.AddRange(new[]
        {
            "-pix_fmt", "yuv420p",
            "-r", fps.ToString(CultureInfo.InvariantCulture),
            "-fps_mode", "cfr",
            "-c:a", "aac",
            "-b:a", "160k",
            "-t", Math.Max(0.05, job.DurationSeconds).ToString("0.######", CultureInfo.InvariantCulture),
            "-movflags", "+faststart",
            "-max_muxing_queue_size", "1024",
            "-progress", "pipe:1",
            "-nostats",
            temporaryOutputPath
        });

        return args;
    }

    private static void AddEncoderQuality(List<string> args, EncoderProfile profile)
    {
        switch (profile.Kind)
        {
            case EncoderKind.H264Nvenc:
                args.AddRange(profile.Quality switch
                {
                    QualityMode.Fast => new[] { "-preset", "p2", "-rc", "vbr", "-cq", "25", "-b:v", "0" },
                    QualityMode.HighQuality => new[] { "-preset", "p6", "-rc", "vbr", "-cq", "19", "-b:v", "0" },
                    _ => new[] { "-preset", "p4", "-rc", "vbr", "-cq", "22", "-b:v", "0" }
                });
                break;

            case EncoderKind.H264Qsv:
                args.AddRange(profile.Quality switch
                {
                    QualityMode.Fast => new[] { "-preset", "veryfast", "-global_quality", "25", "-look_ahead", "0" },
                    QualityMode.HighQuality => new[] { "-preset", "medium", "-global_quality", "19", "-look_ahead", "0" },
                    _ => new[] { "-preset", "faster", "-global_quality", "22", "-look_ahead", "0" }
                });
                break;

            case EncoderKind.H264Amf:
                args.AddRange(profile.Quality switch
                {
                    QualityMode.Fast => new[] { "-quality", "speed", "-rc", "cqp", "-qp_i", "25", "-qp_p", "25", "-qp_b", "27" },
                    QualityMode.HighQuality => new[] { "-quality", "quality", "-rc", "cqp", "-qp_i", "19", "-qp_p", "19", "-qp_b", "21" },
                    _ => new[] { "-quality", "speed", "-rc", "cqp", "-qp_i", "22", "-qp_p", "22", "-qp_b", "24" }
                });
                break;

            default:
                var (preset, crf) = profile.Quality switch
                {
                    QualityMode.Fast => ("ultrafast", "24"),
                    QualityMode.HighQuality => ("faster", "19"),
                    _ => ("veryfast", "22")
                };
                var threads = Math.Clamp(Environment.ProcessorCount / 2, 1, 4);
                args.AddRange(new[] { "-preset", preset, "-crf", crf, "-threads", threads.ToString(CultureInfo.InvariantCulture) });
                break;
        }
    }
}
