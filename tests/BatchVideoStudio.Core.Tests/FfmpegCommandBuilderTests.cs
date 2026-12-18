using BatchVideoStudio.Core;
using Xunit;

namespace BatchVideoStudio.Core.Tests;

public sealed class FfmpegCommandBuilderTests
{
    [Fact]
    public void CommandLoopsReplacementAndKeepsOriginalAudio()
    {
        var job = new ExportJob("main clip.mp4", "replacement clip.mp4", "out.mp4", 15.25, 68.3);
        var settings = new ExportSettings(720, 1280, 30, QualityMode.Balanced, false);
        var args = FfmpegCommandBuilder.BuildArguments(job, settings,
            new EncoderProfile(EncoderKind.LibX264, QualityMode.Balanced), "out.partial.mp4");

        Assert.Contains("-stream_loop", args);
        Assert.Contains("-1", args);
        Assert.Contains("main clip.mp4", args);
        Assert.Contains("replacement clip.mp4", args);
        Assert.Contains("0:a?", args);
        Assert.Contains("-t", args);
        Assert.Contains("15.25", args);
        Assert.Contains("libx264", args);
    }

    [Fact]
    public void NvidiaProfileUsesHardwareEncoder()
    {
        var job = new ExportJob("in.mp4", "replace.mp4", "out.mp4", 10, 68.3);
        var args = FfmpegCommandBuilder.BuildArguments(job,
            new ExportSettings(1080, 1920, 30, QualityMode.Fast),
            new EncoderProfile(EncoderKind.H264Nvenc, QualityMode.Fast), "tmp.mp4");

        Assert.Contains("h264_nvenc", args);
        Assert.Contains("-cq", args);
    }
}
