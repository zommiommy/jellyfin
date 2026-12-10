using System;
using System.IO;
using System.Text;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.MediaInfo;

namespace MediaBrowser.Controller.MediaEncoding;

public partial class EncodingHelper
{
    /// <summary>
    /// Gets the server-configured shader library path. Clients cannot supply a path.
    /// </summary>
    /// <param name="options">Server encoding settings.</param>
    /// <returns>The configured path, or null if no library was configured.</returns>
    public static string? GetLosslessScalingDllPath(EncodingOptions options)
        => string.IsNullOrWhiteSpace(options.LosslessScalingDllPath)
            ? Environment.GetEnvironmentVariable("JELLYFIN_LOSSLESS_SCALING_DLL")
            : options.LosslessScalingDllPath;

    private static bool IsNativeCudaUpscaler(VideoUpscalingMode mode)
        => IsNvidiaVsr(mode) || mode is VideoUpscalingMode.Ls1Balanced or VideoUpscalingMode.Ls1Performance;

    private string GetEscapedLosslessDllPath(EncodingOptions options)
    {
        var path = GetLosslessScalingDllPath(options);
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidOperationException("Configure LosslessScalingDllPath or JELLYFIN_LOSSLESS_SCALING_DLL before using Lossless Scaling.");
        }

        if (!File.Exists(path))
        {
            throw new FileNotFoundException("The configured Lossless Scaling DLL was not found.", path);
        }

        return _mediaEncoder.EscapeSubtitleFilterPath(path);
    }

    private string? GetFrameGenerationFilter(EncodingJobInfo state, EncodingOptions options, string encoder)
    {
        var request = state.BaseRequest;
        var mode = request.VideoFrameGeneration;
        if (mode == VideoFrameGenerationMode.None)
        {
            return null;
        }

        if (options.HardwareAccelerationType != HardwareAccelerationType.nvenc || !encoder.EndsWith("_nvenc", StringComparison.OrdinalIgnoreCase)
            || !_mediaEncoder.SupportsFilter("lsfg_cuda") || !_mediaEncoder.SupportsFilter("hwupload_cuda"))
        {
            throw new NotSupportedException("Frame generation requires NVENC and FFmpeg lsfg_cuda and hwupload_cuda support.");
        }

        // Validate the same output cadence used by encoder options and the playlist.
        _ = state.GeneratedFramerate;
        var multiplier = request.VideoFrameGenerationMultiplier;
        var target = request.VideoFrameGenerationTargetFramerate;
        var flowScale = request.VideoFrameGenerationFlowScale;

        var version = mode switch
        {
            VideoFrameGenerationMode.Lsfg1 => "lsfg1",
            VideoFrameGenerationMode.Lsfg2 => "lsfg2",
            VideoFrameGenerationMode.Lsfg3 => "lsfg3",
            _ => throw new ArgumentOutOfRangeException(nameof(state), "Unknown frame generation mode.")
        };
        var cadence = target.HasValue ? FormattableString.Invariant($"fps={target.Value:R}") : FormattableString.Invariant($"multiplier={multiplier ?? 2:R}");
        return FormattableString.Invariant($"lsfg_cuda=dll='{GetEscapedLosslessDllPath(options)}':version={version}:{cadence}:flow_scale={flowScale ?? 100}:performance={(request.VideoFrameGenerationPerformance ? 1 : 0)}");
    }

    private string GetRtxFilter(BaseEncodingJobOptions request, EncodingOptions options, VideoUpscalingMode mode, int scale, bool trueHdr)
    {
        var filter = new StringBuilder("rtxvideo_cuda=");
        var model = "none";
        if (IsNvidiaVsr(mode))
        {
            model = mode.ToString()["NvidiaVsr".Length..].ToLowerInvariant();
            filter.Append("vsr_models='").Append(GetNvidiaRtxModelPath(options, "vsr.zip")).Append("':");
        }

        filter.Append("vsr=").Append(model).Append(":scale=").Append(scale);
        if (trueHdr)
        {
            filter.Append(":truehdr_models='").Append(GetNvidiaRtxModelPath(options, "truehdr.zip")).Append("':truehdr=1")
                .Append(":truehdr_peak=").Append(request.VideoTrueHdrPeakBrightness)
                .Append(":truehdr_contrast=").Append(request.VideoTrueHdrContrast)
                .Append(":truehdr_saturation=").Append(request.VideoTrueHdrSaturation)
                .Append(":truehdr_middle_gray=").Append(request.VideoTrueHdrMiddleGray);
        }

        return filter.ToString();
    }
}
