using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.MediaInfo;
using Moq;
using Xunit;

namespace Jellyfin.Controller.Tests.MediaEncoding;

public partial class EncodingHelperTests
{
    private const string UpscalingShaderSource = "//!HOOK MAIN\n#define LS_SHARPNESS 5\n#define LS_SHARPNESS_OTHER 9\n";

    [Theory]
    [InlineData(VideoUpscalingMode.Fsr, "FSR.glsl", null, "5")]
    [InlineData(VideoUpscalingMode.Nis, "NVScaler.glsl", "0", "0")]
    [InlineData(VideoUpscalingMode.Sgsr, "SGSR.glsl", "10", "10")]
    [InlineData(VideoUpscalingMode.BicubicCas, "CAS.glsl", "7", "7")]
    public void GetNvidiaVidFiltersPrefered_SharpenableShader_UsesConfiguredCopy(
        VideoUpscalingMode mode, string filename, string? sharpness, string expected)
    {
        using var files = new UpscalingFiles();
        var source = Path.Combine(files.Shaders, filename);
        File.WriteAllText(source, UpscalingShaderSource);
        var filter = GetUpscalingFilter(mode, files, sharpness);
        var applied = GetShaderPath(filter);

        Assert.StartsWith(files.Cache + Path.DirectorySeparatorChar, applied, StringComparison.Ordinal);
        Assert.Equal(UpscalingShaderSource.Replace("LS_SHARPNESS 5", "LS_SHARPNESS " + expected, StringComparison.Ordinal), File.ReadAllText(applied));
        Assert.Equal(UpscalingShaderSource, File.ReadAllText(source));
        if (mode == VideoUpscalingMode.BicubicCas)
        {
            Assert.Contains(":upscaler=catmull_rom:", filter, StringComparison.Ordinal);
            Assert.Contains(":disable_linear=1:", filter, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(VideoUpscalingMode.Fsr, "11")]
    [InlineData(VideoUpscalingMode.Nis, "-1")]
    [InlineData(VideoUpscalingMode.Sgsr, "1.5")]
    [InlineData(VideoUpscalingMode.BicubicCas, "1:deband=0")]
    [InlineData(VideoUpscalingMode.Xbr, "5")]
    [InlineData(VideoUpscalingMode.Integer, "0")]
    public void GetNvidiaVidFiltersPrefered_InvalidSharpness_RejectsRequest(VideoUpscalingMode mode, string sharpness)
    {
        Assert.Throws<ArgumentException>(() => GetUpscalingFilter(mode, sharpness: sharpness));
    }

    [Theory]
    [InlineData("// #define LS_SHARPNESS 5\n#define LS_SHARPNESS_OTHER 5")]
    [InlineData("#define LS_SHARPNESS 5\n#define LS_SHARPNESS 5")]
    public void GetNvidiaVidFiltersPrefered_InvalidTemplate_RejectsMissingOrAmbiguousDirective(string contents)
    {
        using var files = new UpscalingFiles();
        File.WriteAllText(Path.Combine(files.Shaders, "NVScaler.glsl"), contents);
        Assert.Throws<InvalidDataException>(() => GetUpscalingFilter(VideoUpscalingMode.Nis, files));
    }

    [Fact]
    public void GetNvidiaVidFiltersPrefered_ShaderChanges_DoNotReplaceActiveVariants()
    {
        using var files = new UpscalingFiles();
        var source = Path.Combine(files.Shaders, "NVScaler.glsl");
        File.WriteAllText(source, UpscalingShaderSource);
        var timestamp = File.GetLastWriteTimeUtc(source);
        var original = GetShaderPath(GetUpscalingFilter(VideoUpscalingMode.Nis, files));
        Assert.Equal(original, GetShaderPath(GetUpscalingFilter(VideoUpscalingMode.Nis, files)));
        var sharpened = GetShaderPath(GetUpscalingFilter(VideoUpscalingMode.Nis, files, "10"));
        var updated = UpscalingShaderSource.Replace("HOOK MAIN", "HOOK LUMA", StringComparison.Ordinal);
        File.WriteAllText(source, updated);
        File.SetLastWriteTimeUtc(source, timestamp);
        var revised = GetShaderPath(GetUpscalingFilter(VideoUpscalingMode.Nis, files));

        Assert.Equal(updated, File.ReadAllText(revised));
        Assert.Equal(UpscalingShaderSource, File.ReadAllText(original));
        Assert.Equal(UpscalingShaderSource.Replace("LS_SHARPNESS 5", "LS_SHARPNESS 10", StringComparison.Ordinal), File.ReadAllText(sharpened));
    }

    [Fact]
    public async Task GetNvidiaVidFiltersPrefered_ConcurrentRequests_PublishOneCompleteShader()
    {
        using var files = new UpscalingFiles();
        var source = UpscalingShaderSource + new string('/', 65536);
        await File.WriteAllTextAsync(Path.Combine(files.Shaders, "CAS.glsl"), source, TestContext.Current.CancellationToken);
        var requests = Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            var path = GetShaderPath(GetUpscalingFilter(VideoUpscalingMode.BicubicCas, files));
            Assert.Equal(source, File.ReadAllText(path));
            return path;
        }));
        var paths = await Task.WhenAll(requests);
        Assert.Single(paths.Distinct(StringComparer.Ordinal));
        Assert.Equal(paths[0], Assert.Single(Directory.GetFiles(files.Cache, "*", SearchOption.AllDirectories)));
    }

    [Theory]
    [InlineData(640, 480, 1920, 1080, ":pos_w=1280:pos_h=960:pos_x=320:pos_y=60:")]
    [InlineData(640, 200, 1600, 1080, ":pos_w=1280:pos_h=400:pos_x=160:pos_y=340:")]
    [InlineData(1280, 720, 1920, 1080, ":pos_w=1280:pos_h=720:pos_x=320:pos_y=180:")]
    [InlineData(641, 481, 1924, 1444, ":pos_w=1923:pos_h=1443:pos_x=0:pos_y=0:")]
    public void GetNvidiaVidFiltersPrefered_Integer_FitsWholePixelsOnCanvas(
        int width, int height, int targetWidth, int targetHeight, string expectedPlacement)
    {
        var filter = GetUpscalingFilter(VideoUpscalingMode.Integer, width: width, height: height, targetWidth: targetWidth, targetHeight: targetHeight);
        Assert.Contains(":upscaler=nearest:", filter, StringComparison.Ordinal);
        Assert.Contains("plane_upscaler=nearest", filter, StringComparison.Ordinal);
        Assert.Contains(":deband=0:", filter, StringComparison.Ordinal);
        Assert.Contains(expectedPlacement, filter, StringComparison.Ordinal);
        Assert.Contains(":fillcolor=black:reset_sar=1:", filter, StringComparison.Ordinal);
        Assert.DoesNotContain("custom_shader", filter, StringComparison.Ordinal);
    }

    [Fact]
    public void GetNvidiaVidFiltersPrefered_NearestNeighbor_ScalesToFullTargetWithoutShaders()
    {
        var filter = GetUpscalingFilter(VideoUpscalingMode.NearestNeighbor);
        Assert.StartsWith("libplacebo=w=1920:h=1080:upscaler=nearest:", filter, StringComparison.Ordinal);
        Assert.Contains("plane_upscaler=nearest", filter, StringComparison.Ordinal);
        Assert.Contains(":deband=0:", filter, StringComparison.Ordinal);
        Assert.DoesNotContain("custom_shader", filter, StringComparison.Ordinal);
        Assert.DoesNotContain(":pos_", filter, StringComparison.Ordinal);
    }

    private static string GetShaderPath(string filter)
    {
        const string Prefix = ":custom_shader_path='";
        var start = filter.IndexOf(Prefix, StringComparison.Ordinal);
        Assert.True(start >= 0, filter);
        start += Prefix.Length;
        return filter[start..filter.IndexOf("':format=", start, StringComparison.Ordinal)];
    }

    private static string GetUpscalingFilter(
        VideoUpscalingMode mode,
        UpscalingFiles? files = null,
        string? sharpness = null,
        int width = 640,
        int height = 480,
        int targetWidth = 1920,
        int targetHeight = 1080)
    {
        var state = BuildState(null, null);
        state.VideoStream!.Width = width;
        state.VideoStream.Height = height;
        state.BaseRequest.Width = targetWidth;
        state.BaseRequest.Height = targetHeight;
        state.BaseRequest.VideoUpscalingMode = mode;
        if (sharpness is not null)
        {
            state.BaseRequest.StreamOptions["videoUpscalingSharpness"] = sharpness;
        }

        var options = new EncodingOptions
        {
            HardwareAccelerationType = HardwareAccelerationType.nvenc,
            VideoUpscalingShaderDirectory = files?.Shaders ?? "no-shader-directory"
        };
        var filters = CreateUpscalingHelper(files?.Cache).GetNvidiaVidFiltersPrefered(state, options, "h264_cuda", "h264_nvenc");
        return Assert.Single(filters.MainFilters, filter => filter.StartsWith("libplacebo=", StringComparison.Ordinal));
    }

    private static EncodingHelper CreateUpscalingHelper(string? cachePath)
    {
        var encoder = new Mock<IMediaEncoder>();
        encoder.Setup(i => i.SupportsHwaccel("vulkan")).Returns(true);
        encoder.Setup(i => i.SupportsFilter("libplacebo")).Returns(true);
        encoder.Setup(i => i.SupportsFilter("hwupload_cuda")).Returns(true);
        encoder.Setup(i => i.EscapeSubtitleFilterPath(It.IsAny<string>())).Returns((string path) => path);
        return CreateHelper(encoder.Object, cachePath);
    }

    private sealed class UpscalingFiles : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("jellyfin-shader-test-");

        public UpscalingFiles()
        {
            Shaders = _root.CreateSubdirectory("source").FullName;
            Cache = Path.Combine(_root.FullName, "cache");
        }

        public string Shaders { get; }

        public string Cache { get; }

        public void Dispose() => _root.Delete(true);
    }
}
