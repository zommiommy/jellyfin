namespace MediaBrowser.Model.MediaInfo;

/// <summary>Validates frame generation options and calculates the generated output cadence.</summary>
public static class VideoFrameGenerationHelper
{
    /// <summary>Checks an interpolation request, including the target against the source cadence when known.</summary>
    /// <param name="mode">The interpolation model.</param>
    /// <param name="multiplier">The output-to-input rate ratio. Defaults to two.</param>
    /// <param name="target">An explicit LSFG3 output rate, in frames per second.</param>
    /// <param name="flowScale">Optical flow resolution as a percentage.</param>
    /// <param name="sourceFramerate">The probed input rate, if available.</param>
    /// <returns>An error message for invalid options, or null.</returns>
    public static string? Validate(VideoFrameGenerationMode mode, double? multiplier, double? target, int? flowScale, double? sourceFramerate = null)
    {
        if (flowScale is < 10 or > 100)
        {
            return "Frame generation flow scale must be between 10 and 100 percent.";
        }

        if (target.HasValue && mode != VideoFrameGenerationMode.Lsfg3)
        {
            return "Only LSFG3 supports a target frame rate.";
        }

        if (target.HasValue && (!(target > 0 && target <= 240) || target <= sourceFramerate))
        {
            return "The LSFG3 target frame rate must be positive, greater than the source rate and at most 240 fps.";
        }

        if (mode != VideoFrameGenerationMode.None && sourceFramerate.HasValue
            && (sourceFramerate <= 0 || !double.IsFinite(sourceFramerate.Value)))
        {
            return "Frame generation requires a positive, finite source frame rate.";
        }

        var ratio = multiplier ?? 2;
        return mode switch
        {
            VideoFrameGenerationMode.None => null,
            VideoFrameGenerationMode.Lsfg1 => ratio == 2 ? null : "LSFG1 only supports a 2x multiplier.",
            VideoFrameGenerationMode.Lsfg2 => ratio is 2 or 3 or 4 ? null : "LSFG2 only supports 2x, 3x and 4x multipliers.",
            VideoFrameGenerationMode.Lsfg3 => ratio is > 1 and <= 20 ? null : "The LSFG3 multiplier must be greater than 1 and at most 20.",
            _ => "Unknown video frame generation mode."
        };
    }

    /// <summary>Gets the output cadence for a validated interpolation request.</summary>
    /// <param name="mode">The interpolation model.</param>
    /// <param name="multiplier">The requested rate ratio, defaulting to two.</param>
    /// <param name="target">An explicit output rate, which takes precedence over the multiplier.</param>
    /// <param name="sourceFramerate">The input frames per second.</param>
    /// <returns>The generated frame rate, or null if generation is off or the source rate is unknown.</returns>
    public static double? GetOutputFramerate(VideoFrameGenerationMode mode, double? multiplier, double? target, double? sourceFramerate)
        => mode == VideoFrameGenerationMode.None || !(sourceFramerate > 0) || !double.IsFinite(sourceFramerate.Value)
            ? null
            : target ?? sourceFramerate.Value * (multiplier ?? 2);
}
