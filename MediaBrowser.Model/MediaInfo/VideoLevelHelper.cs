using System;

namespace MediaBrowser.Model.MediaInfo;

/// <summary>Codec level limits on picture size and processing rate for generated frames.</summary>
public static class VideoLevelHelper
{
    // H.264 Annex A: MaxFS (macroblocks per picture) and MaxMBPS.
    private static readonly (int Level, long Picture, long Rate)[] _avc =
    [
        (10, 99, 1485), (11, 396, 3000), (12, 396, 6000), (13, 396, 11880),
        (20, 396, 11880), (21, 792, 19800), (22, 1620, 20250), (30, 1620, 40500),
        (31, 3600, 108000), (32, 5120, 216000), (40, 8192, 245760), (42, 8704, 522240),
        (50, 22080, 589824), (51, 36864, 983040), (52, 36864, 2073600),
        (60, 139264, 4177920), (61, 139264, 8355840), (62, 139264, 16711680)
    ];

    // H.265 Annex A: MaxLumaPs and MaxLumaSr (luma samples).
    private static readonly (int Level, long Picture, long Rate)[] _hevc =
    [
        (30, 36864, 552960), (60, 122880, 3686400), (63, 245760, 7372800),
        (90, 552960, 16588800), (93, 983040, 33177600), (120, 2228224, 66846720),
        (123, 2228224, 133693440), (150, 8912896, 267386880), (153, 8912896, 534773760),
        (156, 8912896, 1069547520), (180, 35651584, 1069547520),
        (183, 35651584, 2139095040), (186, 35651584, 4278190080)
    ];

    // AV1 Annex A: seq_level_idx, MaxPicSize and MaxDisplayRate (luma samples).
    private static readonly (int Level, long Picture, long Rate)[] _av1 =
    [
        (0, 147456, 4423680), (1, 278784, 8363520), (4, 665856, 19975680),
        (5, 1065024, 31950720), (8, 2359296, 70778880), (9, 2359296, 141557760),
        (12, 8912896, 267386880), (13, 8912896, 534773760), (14, 8912896, 1069547520),
        (16, 35651584, 1069547520), (17, 35651584, 2139095040), (18, 35651584, 4278190080)
    ];

    /// <summary>Gets the minimum level required by the output picture size and cadence.</summary>
    /// <param name="codec">The video codec.</param>
    /// <param name="width">Output width in pixels.</param>
    /// <param name="height">Output height in pixels.</param>
    /// <param name="framerate">Output frames per second.</param>
    /// <returns>The minimum codec level, or null when no supported level fits.</returns>
    public static int? GetMinimumLevel(string? codec, int? width, int? height, double framerate)
    {
        if (width is not > 0 || height is not > 0 || !(framerate > 0))
        {
            return null;
        }

        long picture = (long)width.Value * height.Value;
        (int Level, long Picture, long Rate)[] limits;
        if (string.Equals(codec, "h264", StringComparison.OrdinalIgnoreCase))
        {
            picture = ((width.Value + 15L) / 16) * ((height.Value + 15L) / 16);
            limits = _avc;
        }
        else if (string.Equals(codec, "hevc", StringComparison.OrdinalIgnoreCase) || string.Equals(codec, "h265", StringComparison.OrdinalIgnoreCase))
        {
            limits = _hevc;
        }
        else if (string.Equals(codec, "av1", StringComparison.OrdinalIgnoreCase))
        {
            limits = _av1;
        }
        else
        {
            return null;
        }

        double rate = picture * framerate;
        foreach (var limit in limits)
        {
            if (picture <= limit.Picture && rate <= limit.Rate)
            {
                return limit.Level;
            }
        }

        return null;
    }
}
