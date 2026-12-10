#nullable disable

#pragma warning disable CS1591

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using MediaBrowser.Model.Dlna;
using MediaBrowser.Model.MediaInfo;

namespace MediaBrowser.Controller.MediaEncoding
{
    public class BaseEncodingJobOptions
    {
        public BaseEncodingJobOptions()
        {
            EnableAutoStreamCopy = true;
            AllowVideoStreamCopy = true;
            AllowAudioStreamCopy = true;
            Context = EncodingContext.Streaming;
            StreamOptions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Gets or sets the id.
        /// </summary>
        /// <value>The id.</value>
        public Guid Id { get; set; }

        public string MediaSourceId { get; set; }

        public string DeviceId { get; set; }

        public string Container { get; set; }

        /// <summary>
        /// Gets or sets the audio codec.
        /// </summary>
        /// <value>The audio codec.</value>
        public string AudioCodec { get; set; }

        public bool EnableAutoStreamCopy { get; set; }

        public bool AllowVideoStreamCopy { get; set; }

        public bool AllowAudioStreamCopy { get; set; }

        /// <summary>
        /// Gets or sets the audio sample rate.
        /// </summary>
        /// <value>The audio sample rate.</value>
        public int? AudioSampleRate { get; set; }

        public int? MaxAudioBitDepth { get; set; }

        /// <summary>
        /// Gets or sets the audio bit rate.
        /// </summary>
        /// <value>The audio bit rate.</value>
        public int? AudioBitRate { get; set; }

        /// <summary>
        /// Gets or sets the audio channels.
        /// </summary>
        /// <value>The audio channels.</value>
        public int? AudioChannels { get; set; }

        public int? MaxAudioChannels { get; set; }

        public bool Static { get; set; }

        /// <summary>
        /// Gets or sets the profile.
        /// </summary>
        /// <value>The profile.</value>
        public string Profile { get; set; }

        /// <summary>
        /// Gets or sets the video range type.
        /// </summary>
        /// <value>The video range type.</value>
        public string VideoRangeType { get; set; }

        /// <summary>
        /// Gets or sets the level.
        /// </summary>
        /// <value>The level.</value>
        public string Level { get; set; }

        /// <summary>
        /// Gets or sets the codec tag.
        /// </summary>
        /// <value>The codec tag.</value>
        public string CodecTag { get; set; }

        /// <summary>
        /// Gets or sets the rotation.
        /// </summary>
        /// <value>The video rotation angle, usually 0 or +-90/180.</value>
        public string Rotation { get; set; }

        /// <summary>
        /// Gets or sets the framerate.
        /// </summary>
        /// <value>The framerate.</value>
        public float? Framerate { get; set; }

        public float? MaxFramerate { get; set; }

        public bool CopyTimestamps { get; set; }

        /// <summary>
        /// Gets or sets the start time ticks.
        /// </summary>
        /// <value>The start time ticks.</value>
        public long? StartTimeTicks { get; set; }

        /// <summary>
        /// Gets or sets the width.
        /// </summary>
        /// <value>The width.</value>
        public int? Width { get; set; }

        /// <summary>
        /// Gets or sets the height.
        /// </summary>
        /// <value>The height.</value>
        public int? Height { get; set; }

        /// <summary>
        /// Gets or sets the requested video upscaling mode.
        /// </summary>
        public VideoUpscalingMode VideoUpscalingMode { get; set; }

        public int VideoUpscalingSharpness
        {
            get
            {
                var error = MediaBrowser.Model.MediaInfo.VideoUpscalingSharpness.Parse(VideoUpscalingMode, GetOption("videoUpscalingSharpness"), out var value);
                return error is null ? value : throw new ArgumentException(error);
            }
        }

        public VideoFrameGenerationMode VideoFrameGeneration
        {
            get
            {
                var value = GetOption("videoFrameGeneration");
                if (value is null)
                {
                    return VideoFrameGenerationMode.None;
                }

                return !value.Contains(',', StringComparison.Ordinal)
                    && Enum.TryParse<VideoFrameGenerationMode>(value, true, out var mode) && Enum.IsDefined(mode)
                    ? mode
                    : throw new ArgumentException($"Invalid video frame generation mode '{value}'.");
            }
        }

        public double? VideoFrameGenerationMultiplier => GetNumberOption<double>("videoFrameGenerationMultiplier", NumberStyles.Float);

        public double? VideoFrameGenerationTargetFramerate => GetNumberOption<double>("videoFrameGenerationTargetFramerate", NumberStyles.Float);

        public int? VideoFrameGenerationFlowScale => GetNumberOption<int>("videoFrameGenerationFlowScale", NumberStyles.Integer);

        public bool VideoFrameGenerationPerformance => GetBooleanOption("videoFrameGenerationPerformance");

        /// <summary>
        /// Gets a value indicating whether to convert SDR video to HDR using NVIDIA RTX Video HDR.
        /// </summary>
        public bool VideoTrueHdr => GetBooleanOption("videoTrueHdr");

        /// <summary>
        /// Gets the TrueHDR peak brightness in nits, from 400 to 2000. Defaults to 1000.
        /// </summary>
        public int VideoTrueHdrPeakBrightness => GetVideoTrueHdrIntOption("videoTrueHdrPeakBrightness", 1000, 400, 2000);

        /// <summary>
        /// Gets the TrueHDR contrast, from 0 to 200. Defaults to 100.
        /// </summary>
        public int VideoTrueHdrContrast => GetVideoTrueHdrIntOption("videoTrueHdrContrast", 100, 0, 200);

        /// <summary>
        /// Gets the TrueHDR saturation, from 0 to 200. Defaults to 100.
        /// </summary>
        public int VideoTrueHdrSaturation => GetVideoTrueHdrIntOption("videoTrueHdrSaturation", 100, 0, 200);

        /// <summary>
        /// Gets the TrueHDR middle gray, from 10 to 100. Defaults to 50.
        /// </summary>
        public int VideoTrueHdrMiddleGray => GetVideoTrueHdrIntOption("videoTrueHdrMiddleGray", 50, 10, 100);

        /// <summary>
        /// Gets or sets the width of the max.
        /// </summary>
        /// <value>The width of the max.</value>
        public int? MaxWidth { get; set; }

        /// <summary>
        /// Gets or sets the height of the max.
        /// </summary>
        /// <value>The height of the max.</value>
        public int? MaxHeight { get; set; }

        /// <summary>
        /// Gets or sets the video bit rate.
        /// </summary>
        /// <value>The video bit rate.</value>
        public int? VideoBitRate { get; set; }

        /// <summary>
        /// Gets or sets the index of the subtitle stream.
        /// </summary>
        /// <value>The index of the subtitle stream.</value>
        public int? SubtitleStreamIndex { get; set; }

        public SubtitleDeliveryMethod SubtitleMethod { get; set; }

        public int? MaxRefFrames { get; set; }

        public int? MaxVideoBitDepth { get; set; }

        public bool RequireAvc { get; set; }

        public bool DeInterlace { get; set; }

        public bool RequireNonAnamorphic { get; set; }

        public int? TranscodingMaxAudioChannels { get; set; }

        public int? CpuCoreLimit { get; set; }

        public string LiveStreamId { get; set; }

        public bool EnableMpegtsM2TsMode { get; set; }

        /// <summary>
        /// Gets or sets the video codec.
        /// </summary>
        /// <value>The video codec.</value>
        public string VideoCodec { get; set; }

        public string SubtitleCodec { get; set; }

        public string TranscodeReasons { get; set; }

        /// <summary>
        /// Gets or sets the index of the audio stream.
        /// </summary>
        /// <value>The index of the audio stream.</value>
        public int? AudioStreamIndex { get; set; }

        /// <summary>
        /// Gets or sets the index of the video stream.
        /// </summary>
        /// <value>The index of the video stream.</value>
        public int? VideoStreamIndex { get; set; }

        public EncodingContext Context { get; set; }

        public Dictionary<string, string> StreamOptions { get; set; }

        public bool EnableAudioVbrEncoding { get; set; }

        public bool AlwaysBurnInSubtitleWhenTranscoding { get; set; }

        public string GetOption(string qualifier, string name)
        {
            var value = GetOption(qualifier + "-" + name);

            if (string.IsNullOrEmpty(value))
            {
                value = GetOption(name);
            }

            return value;
        }

        public string GetOption(string name)
        {
            if (StreamOptions.TryGetValue(name, out var value))
            {
                return value;
            }

            return null;
        }

        private T? GetNumberOption<T>(string name, NumberStyles style)
            where T : struct, INumberBase<T>
        {
            var value = GetOption(name);
            if (value is null)
            {
                return null;
            }

            return T.TryParse(value, style, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : throw new ArgumentException($"Invalid {name} value '{value}'.");
        }

        private bool GetBooleanOption(string name)
        {
            var value = GetOption(name);
            if (value is null)
            {
                return false;
            }

            return bool.TryParse(value, out var parsed)
                ? parsed
                : throw new ArgumentException($"The {name} value '{value}' is not a boolean.");
        }

        private int GetVideoTrueHdrIntOption(string name, int fallback, int minimum, int maximum)
        {
            var value = GetOption(name);
            if (value is null)
            {
                return fallback;
            }

            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                && parsed >= minimum
                && parsed <= maximum)
            {
                return parsed;
            }

            throw new ArgumentOutOfRangeException(name, value, $"Value must be between {minimum} and {maximum}.");
        }
    }
}
