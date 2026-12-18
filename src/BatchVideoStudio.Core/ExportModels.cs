namespace BatchVideoStudio.Core;

public enum EncoderKind
{
    H264Nvenc,
    H264Qsv,
    H264Amf,
    LibX264
}

public enum QualityMode
{
    Fast,
    Balanced,
    HighQuality
}

public sealed record EncoderProfile(EncoderKind Kind, QualityMode Quality)
{
    public bool IsHardware => Kind != EncoderKind.LibX264;

    public string DisplayName => Kind switch
    {
        EncoderKind.H264Nvenc => "NVIDIA NVENC",
        EncoderKind.H264Qsv => "Intel Quick Sync",
        EncoderKind.H264Amf => "AMD AMF",
        _ => "CPU / x264"
    };
}

public sealed record ExportJob(
    string SourcePath,
    string ReplacementPath,
    string OutputPath,
    double DurationSeconds,
    double BoundaryPercent);

public sealed record ExportSettings(
    int Width,
    int Height,
    int FramesPerSecond,
    QualityMode Quality,
    bool PreferHardwareEncoder = true);

public sealed record ExportProgress(
    int JobIndex,
    int JobCount,
    string SourcePath,
    double JobPercent,
    string Message);

public sealed record ExportResult(
    int Succeeded,
    int Failed,
    bool Cancelled,
    IReadOnlyList<string> Errors);
