using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using MediaBrowser.Model.Dlna;
using MediaBrowser.Model.MediaInfo;
using Xunit;

namespace Jellyfin.Model.Tests.Dlna;

public class StreamInfoTests
{
    private const string BaseUrl = "/test/";
    private const int RandomSeed = 298347823;

    /// <summary>
    /// Returns a random float.
    /// </summary>
    /// <param name="random">The <see cref="Random"/> instance.</param>
    /// <returns>A random <see cref="float"/>.</returns>
    private static float RandomFloat(Random random)
    {
        var buffer = new byte[4];
        random.NextBytes(buffer);
        return BitConverter.ToSingle(buffer, 0);
    }

    /// <summary>
    /// Creates a random array.
    /// </summary>
    /// <param name="random">The <see cref="Random"/> instance.</param>
    /// <param name="elementType">The element <see cref="Type"/> of the array.</param>
    /// <returns>An <see cref="Array"/> of <see cref="Type"/>.</returns>
    private static object? RandomArray(Random random, Type? elementType)
    {
        if (elementType is null)
        {
            return null;
        }

        if (elementType == typeof(string))
        {
            return RandomStringArray(random);
        }

        if (elementType == typeof(int))
        {
            return RandomIntArray(random);
        }

        if (elementType.IsEnum)
        {
            var values = Enum.GetValues(elementType);
            return RandomIntArray(random, 0, values.Length - 1);
        }

        throw new ArgumentException("Unsupported array type " + elementType.ToString());
    }

    /// <summary>
    /// Creates a random length string.
    /// </summary>
    /// <param name="random">The <see cref="Random"/> instance.</param>
    /// <param name="minLength">The minimum length of the string.</param>
    /// <param name="maxLength">The maximum length of the string.</param>
    /// <returns>The string.</returns>
    private static string RandomString(Random random, int minLength = 0, int maxLength = 256)
    {
        var len = random.Next(minLength, maxLength);
        var sb = new StringBuilder(len);

        while (len > 0)
        {
            sb.Append((char)random.Next(65, 97));
            len--;
        }

        return sb.ToString();
    }

    /// <summary>
    /// Creates a random long.
    /// </summary>
    /// <param name="random">The <see cref="Random"/> instance.</param>
    /// <param name="min">Min value.</param>
    /// <param name="max">Max value.</param>
    /// <returns>A random <see cref="long"/> between <paramref name="min"/> and <paramref name="max"/>.</returns>
    private static long RandomLong(Random random, long min = -9223372036854775808, long max = 9223372036854775807)
    {
        long result = random.Next((int)(min >> 32), (int)(max >> 32));
        result <<= 32;
        result |= (long)random.Next((int)(min >> 32) << 32, (int)(max >> 32) << 32);
        return result;
    }

    /// <summary>
    /// Creates a random string array containing between <paramref name="minLength"/> and <paramref name="maxLength"/>.
    /// </summary>
    /// <param name="random">The <see cref="Random"/> instance.</param>
    /// <param name="minLength">The minimum number of elements.</param>
    /// <param name="maxLength">The maximum number of elements.</param>
    /// <returns>A random <see cref="string[]"/> instance.</returns>
    private static string[] RandomStringArray(Random random, int minLength = 0, int maxLength = 9)
    {
        var len = random.Next(minLength, maxLength);
        var arr = new List<string>(len);
        while (len > 0)
        {
            arr.Add(RandomString(random, 1, 30));
            len--;
        }

        return arr.ToArray();
    }

    /// <summary>
    /// Creates a random int array containing between <paramref name="minLength"/> and <paramref name="maxLength"/>.
    /// </summary>
    /// <param name="random">The <see cref="Random"/> instance.</param>
    /// <param name="minLength">The minimum number of elements.</param>
    /// <param name="maxLength">The maximum number of elements.</param>
    /// <returns>A random <see cref="int[]"/> instance.</returns>
    private static int[] RandomIntArray(Random random, int minLength = 0, int maxLength = 9)
    {
        var len = random.Next(minLength, maxLength);
        var arr = new List<int>(len);
        while (len > 0)
        {
            arr.Add(random.Next());
            len--;
        }

        return arr.ToArray();
    }

    /// <summary>
    /// Fills most properties with random data.
    /// </summary>
    /// <param name="destination">The instance to fill with data.</param>
    private static void FillAllProperties<T>(T destination)
    {
        var random = new Random(RandomSeed);
        var objectType = destination!.GetType();
        foreach (var property in objectType.GetProperties())
        {
            if (!(property.CanRead && property.CanWrite))
            {
                continue;
            }

            var type = property.PropertyType;
            // If nullable, then set it to null, 25% of the time.
            if (Nullable.GetUnderlyingType(type) is not null)
            {
                if (random.Next(0, 4) == 0)
                {
                    // Set it to null.
                    property.SetValue(destination, null);
                    continue;
                }
            }

            if (type == typeof(Guid))
            {
                property.SetValue(destination, Guid.NewGuid());
                continue;
            }

            if (type.IsEnum)
            {
                Array values = Enum.GetValues(property.PropertyType);
                property.SetValue(destination, values.GetValue(random.Next(0, values.Length - 1)));
                continue;
            }

            if (type == typeof(long))
            {
                property.SetValue(destination, RandomLong(random));
                continue;
            }

            if (type == typeof(string))
            {
                property.SetValue(destination, RandomString(random));
                continue;
            }

            if (type == typeof(bool))
            {
                property.SetValue(destination, random.Next(0, 1) == 1);
                continue;
            }

            if (type == typeof(float))
            {
                property.SetValue(destination, RandomFloat(random));
                continue;
            }

            if (type.IsArray)
            {
                property.SetValue(destination, RandomArray(random, type.GetElementType()));
                continue;
            }
        }
    }

    [InlineData(DlnaProfileType.Audio)]
    [InlineData(DlnaProfileType.Video)]
    [InlineData(DlnaProfileType.Photo)]
    [Theory]
    public void Test_Blank_Url_Method(DlnaProfileType type)
    {
        var streamInfo = new LegacyStreamInfo(Guid.Empty, type)
        {
            DeviceProfile = new DeviceProfile()
        };

        string legacyUrl = streamInfo.ToUrl_Original(BaseUrl, "123");

        string newUrl = streamInfo.ToUrl(BaseUrl, "123", null);

        Assert.Equal(legacyUrl, newUrl, ignoreCase: true);
    }

    [Theory]
    [InlineData(2, "Anime4KModeA")]
    [InlineData(8, "NvidiaVsrLow")]
    [InlineData(9, "NvidiaVsrMedium")]
    [InlineData(10, "NvidiaVsrHigh")]
    [InlineData(11, "NvidiaVsrUltra")]
    [InlineData(12, "NvidiaVsrQLow")]
    [InlineData(13, "NvidiaVsrQMedium")]
    [InlineData(14, "NvidiaVsrQHigh")]
    [InlineData(15, "NvidiaVsrQUltra")]
    [InlineData(16, "Ls1Balanced")]
    [InlineData(17, "Ls1Performance")]
    [InlineData(18, "Nis")]
    [InlineData(19, "Sgsr")]
    [InlineData(20, "BicubicCas")]
    [InlineData(21, "Xbr")]
    [InlineData(22, "SharpBilinear")]
    [InlineData(23, "Integer")]
    [InlineData(24, "NearestNeighbor")]
    public void ToUrl_VideoUpscaling_SerializesExactTargetAndMode(int mode, string expectedMode)
    {
        var streamInfo = new StreamInfo
        {
            ItemId = Guid.NewGuid(),
            MediaType = DlnaProfileType.Video,
            DeviceProfile = new DeviceProfile(),
            Width = 3840,
            Height = 2160,
            VideoUpscalingMode = (VideoUpscalingMode)mode
        };

        streamInfo.SetOption("videoUpscalingScaler", "ewa_lanczos4sharpest");
        streamInfo.SetOption("videoUpscalingDebandThreshold", "48");

        var queryString = streamInfo.ToUrl(BaseUrl, "123", null).Split('?', 2)[1];
        var query = System.Web.HttpUtility.ParseQueryString(queryString);

        Assert.Equal("3840", query["Width"]);
        Assert.Equal("2160", query["Height"]);
        Assert.Equal(expectedMode, query["videoUpscalingMode"]);
        Assert.Equal("ewa_lanczos4sharpest", query["videoUpscalingScaler"]);
        Assert.Equal("48", query["videoUpscalingDebandThreshold"]);
    }

    [Theory]
    [InlineData(true, 400, 0, 0, 10)]
    [InlineData(false, 2000, 200, 200, 100)]
    public void ToUrl_TrueHdr_SerializesLowercaseOptionsOnlyWhenEnabled(bool enabled, int peakBrightness, int contrast, int saturation, int middleGray)
    {
        var streamInfo = new StreamInfo
        {
            ItemId = Guid.NewGuid(),
            MediaType = DlnaProfileType.Video,
            DeviceProfile = new DeviceProfile(),
            VideoTrueHdr = enabled,
            VideoTrueHdrPeakBrightness = peakBrightness,
            VideoTrueHdrContrast = contrast,
            VideoTrueHdrSaturation = saturation,
            VideoTrueHdrMiddleGray = middleGray
        };

        var queryString = streamInfo.ToUrl(BaseUrl, "123", null).Split('?', 2)[1];
        var query = System.Web.HttpUtility.ParseQueryString(queryString);

        Assert.Equal(enabled ? "true" : null, query["videoTrueHdr"]);
        Assert.Equal(enabled ? peakBrightness.ToString(CultureInfo.InvariantCulture) : null, query["videoTrueHdrPeakBrightness"]);
        Assert.Equal(enabled ? contrast.ToString(CultureInfo.InvariantCulture) : null, query["videoTrueHdrContrast"]);
        Assert.Equal(enabled ? saturation.ToString(CultureInfo.InvariantCulture) : null, query["videoTrueHdrSaturation"]);
        Assert.Equal(enabled ? middleGray.ToString(CultureInfo.InvariantCulture) : null, query["videoTrueHdrMiddleGray"]);
    }

    [Theory]
    [InlineData(VideoFrameGenerationMode.None, 2.5, 65.5, true)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, 2.5, null, false)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, null, 65.5, true)]
    [InlineData(VideoFrameGenerationMode.Lsfg2, 3.0, null, true)]
    [InlineData(VideoFrameGenerationMode.Lsfg1, null, null, false)]
    public void ToUrl_FrameGeneration_IncludesOnlyActiveTuning(VideoFrameGenerationMode mode, double? multiplier, double? target, bool performance)
    {
        var streamInfo = new StreamInfo
        {
            DeviceProfile = new DeviceProfile(),
            MediaType = DlnaProfileType.Video,
            VideoFrameGeneration = mode,
            VideoFrameGenerationMultiplier = multiplier,
            VideoFrameGenerationTargetFramerate = target,
            VideoFrameGenerationFlowScale = 67,
            VideoFrameGenerationPerformance = performance
        };

        var url = streamInfo.ToUrl(BaseUrl, null, null);
        var query = System.Web.HttpUtility.ParseQueryString(url.Split('?', 2)[1]);
        var enabled = mode != VideoFrameGenerationMode.None;
        Assert.Equal(enabled ? mode.ToString() : null, query["videoFrameGeneration"]);
        Assert.Equal(enabled ? multiplier?.ToString(CultureInfo.InvariantCulture) : null, query["videoFrameGenerationMultiplier"]);
        Assert.Equal(enabled ? target?.ToString(CultureInfo.InvariantCulture) : null, query["videoFrameGenerationTargetFramerate"]);
        Assert.Equal(enabled ? "67" : null, query["videoFrameGenerationFlowScale"]);
        Assert.Equal(enabled && performance ? "true" : null, query["videoFrameGenerationPerformance"]);
    }

    [Fact]
    public void Fuzzy_Comparison()
    {
        var streamInfo = new LegacyStreamInfo(Guid.Empty, DlnaProfileType.Video)
        {
            DeviceProfile = new DeviceProfile()
        };
        for (int i = 0; i < 100000; i++)
        {
            FillAllProperties(streamInfo);
            string legacyUrl = streamInfo.ToUrl_Original(BaseUrl, "123");

            string newUrl = streamInfo.ToUrl(BaseUrl, "123", null);

            Assert.Equal(legacyUrl, newUrl, ignoreCase: true);
        }
    }
}
