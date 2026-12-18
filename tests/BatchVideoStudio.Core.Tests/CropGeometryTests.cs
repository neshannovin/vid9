using BatchVideoStudio.Core;
using Xunit;

namespace BatchVideoStudio.Core.Tests;

public sealed class CropGeometryTests
{
    [Fact]
    public void DefaultBoundaryKeepsUpperPartAndReplacesBottomPart()
    {
        var (y, height) = CropGeometry.GetLowerRegion(1280, CropGeometry.DefaultBoundaryPercent);

        Assert.Equal(874, y);
        Assert.Equal(406, height);
        Assert.True(y > 1280 / 2);
        Assert.Equal(1280, y + height);
    }

    [Fact]
    public void FilterGraphPlacesReplacementAtBottomBoundary()
    {
        var graph = CropGeometry.BuildFilterGraph(720, 1280, 68.3);

        Assert.Contains("scale=720:1280", graph);
        Assert.Contains("scale=720:406", graph);
        Assert.Contains("overlay=0:874", graph);
        Assert.Contains("[base][replacement]", graph);
    }

    [Fact]
    public void BoundaryIsClampedToSafeRange()
    {
        Assert.Equal(CropGeometry.MinimumBoundaryPercent, CropGeometry.ClampBoundary(-100));
        Assert.Equal(CropGeometry.MaximumBoundaryPercent, CropGeometry.ClampBoundary(500));
        Assert.Equal(CropGeometry.DefaultBoundaryPercent, CropGeometry.ClampBoundary(double.NaN));
    }

    [Fact]
    public void FilterGraphUsesEvenCoordinatesAndDimensions()
    {
        var graph = CropGeometry.BuildFilterGraph(721, 1281, 68.3);

        Assert.Contains("scale=720:1280", graph);
        Assert.Contains("overlay=0:874", graph);
        Assert.Contains("scale=720:406", graph);
    }
}
