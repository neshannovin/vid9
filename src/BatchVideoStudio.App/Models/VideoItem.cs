using System.Windows.Media;
using BatchVideoStudio.Core;

namespace BatchVideoStudio.App.Models;

public sealed class VideoItem : ObservableObject
{
    private ImageSource? _thumbnail;
    private ImageSource? _replacementThumbnail;
    private double _boundaryPercent = CropGeometry.DefaultBoundaryPercent;
    private bool _hasBoundaryOverride;
    private string _replacementPath = string.Empty;
    private string _status = "در صف بررسی";
    private double _progress;

    public required string Path { get; init; }
    public string Name => System.IO.Path.GetFileName(Path);
    public double DurationSeconds { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public double FramesPerSecond { get; set; }
    public string DurationLabel => TimeSpan.FromSeconds(Math.Max(0, DurationSeconds)).ToString(DurationSeconds >= 3600 ? @"hh\:mm\:ss" : @"mm\:ss");
    public string MetadataLabel => Width > 0 ? $"{Width}×{Height}  ·  {FramesPerSecond:0.##} FPS  ·  {DurationLabel}" : "در حال خواندن اطلاعات ویدیو…";

    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        set => Set(ref _thumbnail, value);
    }

    public ImageSource? ReplacementThumbnail
    {
        get => _replacementThumbnail;
        set => Set(ref _replacementThumbnail, value);
    }

    public double BoundaryPercent
    {
        get => _boundaryPercent;
        set
        {
            if (Set(ref _boundaryPercent, CropGeometry.ClampBoundary(value)))
                OnPropertyChanged(nameof(BoundaryLabel));
        }
    }

    public bool HasBoundaryOverride
    {
        get => _hasBoundaryOverride;
        set
        {
            if (Set(ref _hasBoundaryOverride, value))
                OnPropertyChanged(nameof(BoundaryLabel));
        }
    }

    public string BoundaryLabel => HasBoundaryOverride ? $"مرز اختصاصی: {BoundaryPercent:0.0}%" : $"مرز گروهی: {BoundaryPercent:0.0}%";

    public string ReplacementPath
    {
        get => _replacementPath;
        set => Set(ref _replacementPath, value ?? string.Empty);
    }

    public string Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    public double Progress
    {
        get => _progress;
        set => Set(ref _progress, Math.Clamp(value, 0, 100));
    }

    public string? LoadError { get; set; }

    public void NotifyMetadataChanged()
    {
        OnPropertyChanged(nameof(DurationLabel));
        OnPropertyChanged(nameof(MetadataLabel));
    }
}

public sealed record ReplacementItem(string Path, string Name, ImageSource? Thumbnail);
