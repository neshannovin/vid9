namespace BatchVideoStudio.Core;

/// <summary>
/// Describes the horizontal split between the preserved upper source video and
/// the lower replacement region. Percentages are measured from the top edge.
/// </summary>
public static class CropGeometry
{
    public const double DefaultBoundaryPercent = 68.3;
    public const double MinimumBoundaryPercent = 20.0;
    public const double MaximumBoundaryPercent = 95.0;

    public static double ClampBoundary(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return DefaultBoundaryPercent;

        return Math.Clamp(value, MinimumBoundaryPercent, MaximumBoundaryPercent);
    }

    public static (int Y, int Height) GetLowerRegion(int outputHeight, double boundaryPercent)
    {
        if (outputHeight < 4)
            throw new ArgumentOutOfRangeException(nameof(outputHeight), "Output height must be at least 4 pixels.");

        var evenHeight = MakeEven(outputHeight);
        var y = MakeEven((int)Math.Round(evenHeight * ClampBoundary(boundaryPercent) / 100.0));
        y = Math.Clamp(y, 2, evenHeight - 2);
        return (y, evenHeight - y);
    }

    public static string BuildFilterGraph(int outputWidth, int outputHeight, double boundaryPercent)
    {
        var width = MakeEven(outputWidth);
        var height = MakeEven(outputHeight);
        if (width < 2 || height < 4)
            throw new ArgumentOutOfRangeException(nameof(outputWidth), "Output dimensions are too small.");

        var (y, replacementHeight) = GetLowerRegion(height, boundaryPercent);

        // The main video fills the final canvas. The replacement is scaled to
        // the lower strip only, leaving the upper part of the original intact.
        return string.Join(";",
            $"[0:v]scale={width}:{height}:force_original_aspect_ratio=increase,crop={width}:{height},setsar=1[base]",
            $"[1:v]scale={width}:{replacementHeight}:force_original_aspect_ratio=increase,crop={width}:{replacementHeight},setsar=1[replacement]",
            $"[base][replacement]overlay=0:{y}:eof_action=repeat:shortest=0:format=auto,format=yuv420p[vout]");
    }

    public static int MakeEven(int value) => value % 2 == 0 ? value : value - 1;
}
