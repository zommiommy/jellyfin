using MediaBrowser.Model.MediaInfo;
using Xunit;

namespace Jellyfin.Model.Tests;

public class VideoFrameGenerationHelperTests
{
    [Theory]
    [InlineData(VideoFrameGenerationMode.None, null, null, 24.0, null)]
    [InlineData(VideoFrameGenerationMode.Lsfg1, null, null, 23.976, 47.952)]
    [InlineData(VideoFrameGenerationMode.Lsfg2, 3.0, null, 24.0, 72.0)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, 2.5, null, 24.0, 60.0)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, 2.0, 59.94, 24.0, 59.94)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, 20.0, null, 24.0, 480.0)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, null, 240.0, 24.0, 240.0)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, 2.0, null, null, null)]
    public void ValidOptions_CalculateOutputCadence(VideoFrameGenerationMode mode, double? multiplier, double? target, double? source, double? expected)
    {
        Assert.Null(VideoFrameGenerationHelper.Validate(mode, multiplier, target, 10, source));
        Assert.Equal(expected, VideoFrameGenerationHelper.GetOutputFramerate(mode, multiplier, target, source));
    }

    [Theory]
    [InlineData(VideoFrameGenerationMode.Lsfg1, 3.0, null, 100)]
    [InlineData(VideoFrameGenerationMode.Lsfg2, 2.5, null, 100)]
    [InlineData(VideoFrameGenerationMode.Lsfg2, null, 60.0, 100)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, double.NaN, null, 100)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, double.PositiveInfinity, null, 100)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, 1.0, null, 100)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, null, double.NaN, 100)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, null, double.PositiveInfinity, 100)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, null, 23.0, 100)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, null, 24.0, 100)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, null, 240.001, 100)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, 2.0, null, 101)]
    public void InvalidOptions_AreRejected(VideoFrameGenerationMode mode, double? multiplier, double? target, int flowScale)
    {
        Assert.NotNull(VideoFrameGenerationHelper.Validate(mode, multiplier, target, flowScale, 24));
    }

    [Theory]
    [InlineData("h264", 1920, 1080, 60, 42)]
    [InlineData("h264", 3840, 2160, 120, 60)]
    [InlineData("hevc", 3840, 2160, 60, 153)]
    [InlineData("hevc", 3840, 2160, 120, 156)]
    [InlineData("av1", 3840, 2160, 60, 13)]
    [InlineData("av1", 3840, 2160, 120, 14)]
    public void MinimumLevel_UsesOutputPictureSizeAndProcessingRate(string codec, int width, int height, int fps, int level)
    {
        Assert.Equal(level, VideoLevelHelper.GetMinimumLevel(codec, width, height, fps));
    }
}
