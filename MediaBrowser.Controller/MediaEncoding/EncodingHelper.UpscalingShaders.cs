using System;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.MediaInfo;

namespace MediaBrowser.Controller.MediaEncoding;

public partial class EncodingHelper
{
    [GeneratedRegex(@"^[ \t]*#[ \t]*define[ \t]+LS_SHARPNESS\b[^\r\n]*", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex SharpnessDirectiveRegex();

    private string GetUpscalingShaderPath(VideoUpscalingMode mode, int sharpness, EncodingOptions options)
    {
        var (filename, sharpenable) = mode switch
        {
            VideoUpscalingMode.Fsr => ("FSR.glsl", true),
            VideoUpscalingMode.Nis => ("NVScaler.glsl", true),
            VideoUpscalingMode.Sgsr => ("SGSR.glsl", true),
            VideoUpscalingMode.BicubicCas => ("CAS.glsl", true),
            VideoUpscalingMode.Xbr => ("xBR.glsl", false),
            VideoUpscalingMode.SharpBilinear => ("SharpBilinear.glsl", false),
            VideoUpscalingMode.Anime4KModeA => ("Anime4K_Mode_A.glsl", false),
            VideoUpscalingMode.Anime4KModeB => ("Anime4K_Mode_B.glsl", false),
            VideoUpscalingMode.Anime4KModeC => ("Anime4K_Mode_C.glsl", false),
            VideoUpscalingMode.Anime4KModeAPlusA => ("Anime4K_Mode_A+A.glsl", false),
            VideoUpscalingMode.Anime4KModeBPlusB => ("Anime4K_Mode_B+B.glsl", false),
            VideoUpscalingMode.Anime4KModeCPlusA => ("Anime4K_Mode_C+A.glsl", false),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported video upscaling mode.")
        };

        var directory = string.IsNullOrWhiteSpace(options.VideoUpscalingShaderDirectory)
            ? Environment.GetEnvironmentVariable("JELLYFIN_VIDEO_UPSCALING_SHADER_DIRECTORY")
            : options.VideoUpscalingShaderDirectory;
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new InvalidOperationException("The video upscaling shader directory is not configured.");
        }

        var sourcePath = Path.Combine(directory, filename);
        if (!File.Exists(sourcePath))
        {
            throw new FileNotFoundException("The configured video upscaling shader was not found.", sourcePath);
        }

        return sharpenable ? GetCachedUpscalingShader(sourcePath, sharpness) : sourcePath;
    }

    private string GetCachedUpscalingShader(string sourcePath, int sharpness)
    {
        // Hash and transform the same snapshot. A shader package update with unchanged
        // filenames and mtimes must not replace a shader still needed by an earlier job.
        var bytes = File.ReadAllBytes(sourcePath);
        var hash = Convert.ToHexString(SHA256.HashData(bytes));
        var level = sharpness.ToString(CultureInfo.InvariantCulture);
        var directory = Path.Combine(_appPaths.CachePath, "upscaling-shaders");
        var path = Path.Combine(directory, $"{Path.GetFileNameWithoutExtension(sourcePath)}-{level}-{hash}.glsl");
        if (File.Exists(path))
        {
            return path;
        }

        var contents = bytes.AsSpan();
        var bom = Encoding.UTF8.Preamble;
        var source = Encoding.UTF8.GetString(contents.StartsWith(bom) ? contents[bom.Length..] : contents);
        var directive = SharpnessDirectiveRegex().Match(source);
        if (!directive.Success || directive.NextMatch().Success)
        {
            throw new InvalidDataException($"Shader '{sourcePath}' must contain exactly one #define LS_SHARPNESS directive.");
        }

        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, Path.GetRandomFileName());
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(source.AsSpan(0, directive.Index));
                writer.Write("#define LS_SHARPNESS ");
                writer.Write(level);
                writer.Write(source.AsSpan(directive.Index + directive.Length));
            }

            try
            {
                File.Move(temporary, path);
            }
            catch (IOException) when (File.Exists(path))
            {
                // A concurrent request already published the same complete shader.
            }
        }
        finally
        {
            File.Delete(temporary);
        }

        return path;
    }
}
