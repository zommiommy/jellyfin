using System.Globalization;

namespace MediaBrowser.Model.MediaInfo;

/// <summary>
/// Parses the sharpness stream option in the selected upscaler's native range.
/// </summary>
public static class VideoUpscalingSharpness
{
    /// <summary>
    /// Gets the requested sharpness or the mode's default if the option was omitted.
    /// </summary>
    /// <param name="mode">The requested upscaler.</param>
    /// <param name="value">The optional stream option value.</param>
    /// <param name="sharpness">The parsed sharpness on success.</param>
    /// <returns>A validation error, or null on success.</returns>
    public static string? Parse(VideoUpscalingMode mode, string? value, out int sharpness)
    {
        var maximum = mode switch
        {
            VideoUpscalingMode.Ls1Balanced or VideoUpscalingMode.Ls1Performance => 4,
            VideoUpscalingMode.Fsr or VideoUpscalingMode.Nis or VideoUpscalingMode.Sgsr or VideoUpscalingMode.BicubicCas => 10,
            _ => 0
        };
        sharpness = maximum switch { 4 => 1, 10 => 5, _ => 0 };
        if (value is null)
        {
            return null;
        }

        if (maximum == 0)
        {
            return $"The {mode} upscaling mode does not support videoUpscalingSharpness.";
        }

        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out sharpness)
            && sharpness >= 0 && sharpness <= maximum
            ? null
            : $"videoUpscalingSharpness must be an integer between 0 and {maximum} for {mode}.";
    }
}
