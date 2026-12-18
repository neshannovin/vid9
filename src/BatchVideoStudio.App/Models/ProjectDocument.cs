using BatchVideoStudio.Core;

namespace BatchVideoStudio.App.Models;

public sealed class ProjectDocument
{
    public int Version { get; set; } = 2;
    public List<string> SourcePaths { get; set; } = new();
    public List<string> ReplacementPaths { get; set; } = new();
    public string OutputFolder { get; set; } = string.Empty;
    public int OutputWidth { get; set; } = 720;
    public int OutputHeight { get; set; } = 1280;
    public int FramesPerSecond { get; set; } = 30;
    public double GlobalBoundaryPercent { get; set; } = CropGeometry.DefaultBoundaryPercent;
    public string AssignmentMode { get; set; } = "random";
    public string Quality { get; set; } = nameof(QualityMode.Balanced);
    public bool PreferHardwareEncoder { get; set; } = true;
    public Dictionary<string, double> BoundaryOverrides { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> ManualAssignments { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
