using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Api.Extensions;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Extensions;
using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Extensions;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Devices;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Configuration;
using MediaBrowser.Model.Dlna;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Extensions;
using MediaBrowser.Model.MediaInfo;
using MediaBrowser.Model.Session;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Api.Helpers;

/// <summary>
/// Media info helper.
/// </summary>
public class MediaInfoHelper
{
    private readonly IUserManager _userManager;
    private readonly ILibraryManager _libraryManager;
    private readonly IMediaSourceManager _mediaSourceManager;
    private readonly IMediaEncoder _mediaEncoder;
    private readonly IServerConfigurationManager _serverConfigurationManager;
    private readonly ILogger<MediaInfoHelper> _logger;
    private readonly INetworkManager _networkManager;
    private readonly IDeviceManager _deviceManager;
    private readonly IServerApplicationHost _appHost;

    /// <summary>
    /// Initializes a new instance of the <see cref="MediaInfoHelper"/> class.
    /// </summary>
    /// <param name="userManager">Instance of the <see cref="IUserManager"/> interface.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="mediaSourceManager">Instance of the <see cref="IMediaSourceManager"/> interface.</param>
    /// <param name="mediaEncoder">Instance of the <see cref="IMediaEncoder"/> interface.</param>
    /// <param name="serverConfigurationManager">Instance of the <see cref="IServerConfigurationManager"/> interface.</param>
    /// <param name="logger">Instance of the <see cref="ILogger{MediaInfoHelper}"/> interface.</param>
    /// <param name="networkManager">Instance of the <see cref="INetworkManager"/> interface.</param>
    /// <param name="deviceManager">Instance of the <see cref="IDeviceManager"/> interface.</param>
    /// <param name="appHost">Instance of the <see cref="IServerApplicationHost"/> interface.</param>
    public MediaInfoHelper(
        IUserManager userManager,
        ILibraryManager libraryManager,
        IMediaSourceManager mediaSourceManager,
        IMediaEncoder mediaEncoder,
        IServerConfigurationManager serverConfigurationManager,
        ILogger<MediaInfoHelper> logger,
        INetworkManager networkManager,
        IDeviceManager deviceManager,
        IServerApplicationHost appHost)
    {
        _userManager = userManager;
        _libraryManager = libraryManager;
        _mediaSourceManager = mediaSourceManager;
        _mediaEncoder = mediaEncoder;
        _serverConfigurationManager = serverConfigurationManager;
        _logger = logger;
        _networkManager = networkManager;
        _deviceManager = deviceManager;
        _appHost = appHost;
    }

    /// <summary>
    /// Get playback info.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="user">The user.</param>
    /// <param name="request">The current <see cref="HttpRequest"/>.</param>
    /// <param name="mediaSourceId">Media source id.</param>
    /// <param name="liveStreamId">Live stream id.</param>
    /// <returns>A <see cref="Task"/> containing the <see cref="PlaybackInfoResponse"/>.</returns>
    public async Task<PlaybackInfoResponse> GetPlaybackInfo(
        BaseItem item,
        User? user,
        HttpRequest request,
        string? mediaSourceId = null,
        string? liveStreamId = null)
    {
        var result = new PlaybackInfoResponse();

        var mediaSources = await ResolvePlaybackMediaSources(item, user, mediaSourceId, liveStreamId).ConfigureAwait(false);

        if (mediaSources.Length == 0)
        {
            result.MediaSources = Array.Empty<MediaSourceInfo>();

            result.ErrorCode ??= PlaybackErrorCode.NoCompatibleStream;
        }
        else
        {
            // Since we're going to be setting properties on MediaSourceInfos that come out of _mediaSourceManager, we should clone it
            // Should we move this directly into MediaSourceManager?
            var mediaSourcesClone = JsonSerializer.Deserialize<MediaSourceInfo[]>(JsonSerializer.SerializeToUtf8Bytes(mediaSources));
            if (mediaSourcesClone is not null)
            {
                // Carry over the default audio index source.
                // This field is not intended to be exposed to API clients, but it is used internally by the server
                for (int i = 0; i < mediaSourcesClone.Length && i < mediaSources.Length; i++)
                {
                    mediaSourcesClone[i].DefaultAudioIndexSource = mediaSources[i].DefaultAudioIndexSource;
                }

                foreach (var mediaSource in mediaSourcesClone)
                {
                    RewritePublishedLiveStreamPath(mediaSource, request);
                }

                result.MediaSources = mediaSourcesClone;
            }

            result.PlaySessionId = Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture);
        }

        return result;
    }

    private async Task<MediaSourceInfo[]> ResolvePlaybackMediaSources(BaseItem item, User? user, string? mediaSourceId, string? liveStreamId)
    {
        if (!string.IsNullOrWhiteSpace(liveStreamId))
        {
            var mediaSource = await _mediaSourceManager.GetLiveStream(liveStreamId, CancellationToken.None).ConfigureAwait(false);

            return new[] { mediaSource };
        }

        // TODO (moved from MediaBrowser.Api) handle supportedLiveMediaTypes?
        var mediaSourcesList = await _mediaSourceManager.GetPlaybackMediaSources(item, user, true, true, CancellationToken.None).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(mediaSourceId))
        {
            return mediaSourcesList.ToArray();
        }

        return mediaSourcesList
            .Where(i => string.Equals(i.Id, mediaSourceId, StringComparison.OrdinalIgnoreCase))
            .ToArray();
    }

    /// <summary>
    /// SetDeviceSpecificData.
    /// </summary>
    /// <param name="item">Item to set data for.</param>
    /// <param name="mediaSource">Media source info.</param>
    /// <param name="profile">Device profile.</param>
    /// <param name="claimsPrincipal">Current claims principal.</param>
    /// <param name="maxBitrate">Max bitrate.</param>
    /// <param name="startTimeTicks">Start time ticks.</param>
    /// <param name="mediaSourceId">Media source id.</param>
    /// <param name="audioStreamIndex">Audio stream index.</param>
    /// <param name="subtitleStreamIndex">Subtitle stream index.</param>
    /// <param name="maxAudioChannels">Max audio channels.</param>
    /// <param name="playSessionId">Play session id.</param>
    /// <param name="userId">User id.</param>
    /// <param name="enableDirectPlay">Enable direct play.</param>
    /// <param name="enableDirectStream">Enable direct stream.</param>
    /// <param name="enableTranscoding">Enable transcoding.</param>
    /// <param name="allowVideoStreamCopy">Allow video stream copy.</param>
    /// <param name="allowAudioStreamCopy">Allow audio stream copy.</param>
    /// <param name="videoUpscalingMode">Requested video upscaling mode.</param>
    /// <param name="videoUpscalingWidth">Maximum video upscaling output width.</param>
    /// <param name="videoUpscalingHeight">Maximum video upscaling output height.</param>
    /// <param name="videoUpscalingOptions">Advanced server-side video upscaling options.</param>
    /// <param name="alwaysBurnInSubtitleWhenTranscoding">Always burn-in subtitle when transcoding.</param>
    /// <param name="ipAddress">Requesting IP address.</param>
    /// <param name="videoTrueHdr">Whether SDR to HDR10 conversion was requested.</param>
    /// <param name="videoTrueHdrPeakBrightness">Peak HDR luminance in nits.</param>
    /// <param name="videoTrueHdrContrast">TrueHDR contrast.</param>
    /// <param name="videoTrueHdrSaturation">TrueHDR saturation.</param>
    /// <param name="videoTrueHdrMiddleGray">TrueHDR middle gray.</param>
    /// <param name="videoFrameGeneration">The frame generation mode.</param>
    /// <param name="videoFrameGenerationMultiplier">The output frame rate multiplier. Defaults to 2 when no target frame rate is set.</param>
    /// <param name="videoFrameGenerationTargetFramerate">The LSFG 3 target frame rate in frames per second, instead of a multiplier.</param>
    /// <param name="videoFrameGenerationFlowScale">The optical flow resolution as a percentage. Defaults to 100.</param>
    /// <param name="videoFrameGenerationPerformance">Whether to use the performance model for frame generation.</param>
    public void SetDeviceSpecificData(
        BaseItem item,
        MediaSourceInfo mediaSource,
        DeviceProfile profile,
        ClaimsPrincipal claimsPrincipal,
        int? maxBitrate,
        long startTimeTicks,
        string mediaSourceId,
        int? audioStreamIndex,
        int? subtitleStreamIndex,
        int? maxAudioChannels,
        string playSessionId,
        Guid userId,
        bool enableDirectPlay,
        bool enableDirectStream,
        bool enableTranscoding,
        bool allowVideoStreamCopy,
        bool allowAudioStreamCopy,
        VideoUpscalingMode videoUpscalingMode,
        int? videoUpscalingWidth,
        int? videoUpscalingHeight,
        IReadOnlyDictionary<string, string>? videoUpscalingOptions,
        bool alwaysBurnInSubtitleWhenTranscoding,
        IPAddress ipAddress,
        bool videoTrueHdr = false,
        int? videoTrueHdrPeakBrightness = null,
        int? videoTrueHdrContrast = null,
        int? videoTrueHdrSaturation = null,
        int? videoTrueHdrMiddleGray = null,
        VideoFrameGenerationMode videoFrameGeneration = VideoFrameGenerationMode.None,
        double? videoFrameGenerationMultiplier = null,
        double? videoFrameGenerationTargetFramerate = null,
        int? videoFrameGenerationFlowScale = null,
        bool videoFrameGenerationPerformance = false)
    {
        var streamBuilder = new StreamBuilder(_mediaEncoder, _logger);
        (videoUpscalingMode, videoUpscalingWidth, videoUpscalingHeight) = GetVideoUpscalingTarget(
            mediaSource,
            videoUpscalingMode,
            videoUpscalingWidth,
            videoUpscalingHeight);
        var enableVideoUpscaling = videoUpscalingMode != VideoUpscalingMode.None;
        var enableFrameGeneration = videoFrameGeneration != VideoFrameGenerationMode.None;
        var enableLs1 = videoUpscalingMode is VideoUpscalingMode.Ls1Balanced or VideoUpscalingMode.Ls1Performance;
        var user = _userManager.GetUserById(userId) ?? throw new ResourceNotFoundException();
        if (enableFrameGeneration || enableLs1)
        {
            var encodingOptions = _serverConfigurationManager.GetEncodingOptions();
            var sourceFramerate = mediaSource.VideoStream?.ReferenceFrameRate;
            if (!enableTranscoding || !mediaSource.SupportsTranscoding || !user.HasPermission(PermissionKind.EnableVideoPlaybackTranscoding)
                || encodingOptions.HardwareAccelerationType != HardwareAccelerationType.nvenc || !encodingOptions.EnableHardwareEncoding
                || !_mediaEncoder.SupportsFilter("hwupload_cuda") || (enableLs1 && !_mediaEncoder.SupportsFilter("ls1_cuda"))
                || (enableFrameGeneration && !_mediaEncoder.SupportsFilter("lsfg_cuda"))
                || !File.Exists(EncodingHelper.GetLosslessScalingDllPath(encodingOptions))
                || (enableFrameGeneration && (sourceFramerate is not > 0
                    || VideoFrameGenerationHelper.Validate(videoFrameGeneration, videoFrameGenerationMultiplier, videoFrameGenerationTargetFramerate, videoFrameGenerationFlowScale, sourceFramerate) is not null)))
            {
                RejectProcessingSource(mediaSource);
                return;
            }

            var nvencProfiles = GetNvencProfiles(profile);
            if (nvencProfiles.Length == 0)
            {
                RejectProcessingSource(mediaSource);
                return;
            }

            profile = WithTranscodingProfiles(profile, nvencProfiles);
        }

        if (videoTrueHdr)
        {
            var encodingOptions = _serverConfigurationManager.GetEncodingOptions();
            var generatedRate = VideoFrameGenerationHelper.GetOutputFramerate(videoFrameGeneration, videoFrameGenerationMultiplier, videoFrameGenerationTargetFramerate, mediaSource.VideoStream?.ReferenceFrameRate);
            var hdrProfile = GetVideoTrueHdrProfile(mediaSource, profile, videoUpscalingMode, videoUpscalingWidth, videoUpscalingHeight, (float?)generatedRate);
            videoTrueHdr = encodingOptions.HardwareAccelerationType == HardwareAccelerationType.nvenc
                && encodingOptions.EnableHardwareEncoding
                && _mediaEncoder.SupportsEncoder("hevc_nvenc")
                && _mediaEncoder.SupportsFilter("rtxvideo_cuda")
                && hdrProfile is not null;
            if (videoTrueHdr)
            {
                // Restrict this request, not the shared client profile, to the HDR-capable HLS path.
                profile = WithTranscodingProfiles(profile, [new TranscodingProfile(hdrProfile!) { VideoCodec = "hevc" }]);
            }
        }

        var enableVideoProcessing = enableVideoUpscaling || videoTrueHdr || enableFrameGeneration;

        var options = new MediaOptions
        {
            MediaSources = new[] { mediaSource },
            Context = EncodingContext.Streaming,
            DeviceId = claimsPrincipal.GetDeviceId(),
            ItemId = item.Id,
            Profile = profile,
            MaxAudioChannels = maxAudioChannels,
            AllowAudioStreamCopy = allowAudioStreamCopy,
            AllowVideoStreamCopy = enableVideoProcessing ? false : allowVideoStreamCopy,
            AlwaysBurnInSubtitleWhenTranscoding = alwaysBurnInSubtitleWhenTranscoding,
            VideoUpscalingMode = videoUpscalingMode,
            VideoUpscalingWidth = videoUpscalingWidth,
            VideoUpscalingHeight = videoUpscalingHeight,
            VideoFrameGeneration = videoFrameGeneration,
            VideoFrameGenerationMultiplier = videoFrameGenerationMultiplier,
            VideoFrameGenerationTargetFramerate = videoFrameGenerationTargetFramerate,
            VideoFrameGenerationFlowScale = videoFrameGenerationFlowScale,
            VideoFrameGenerationPerformance = videoFrameGenerationPerformance,
            VideoTrueHdr = videoTrueHdr,
            VideoTrueHdrPeakBrightness = videoTrueHdrPeakBrightness,
            VideoTrueHdrContrast = videoTrueHdrContrast,
            VideoTrueHdrSaturation = videoTrueHdrSaturation,
            VideoTrueHdrMiddleGray = videoTrueHdrMiddleGray,
        };

        if (string.Equals(mediaSourceId, mediaSource.Id, StringComparison.OrdinalIgnoreCase))
        {
            options.MediaSourceId = mediaSourceId;
            options.AudioStreamIndex = audioStreamIndex;
            options.SubtitleStreamIndex = subtitleStreamIndex;
        }

        if (!enableDirectPlay || enableVideoProcessing)
        {
            mediaSource.SupportsDirectPlay = false;
        }

        if (!enableDirectStream || !allowVideoStreamCopy || enableVideoProcessing)
        {
            mediaSource.SupportsDirectStream = false;
        }

        if (!enableTranscoding)
        {
            mediaSource.SupportsTranscoding = false;
        }

        if (item is Audio)
        {
            _logger.LogInformation(
                "User policy for {0}. EnableAudioPlaybackTranscoding: {1}",
                user.Username,
                user.HasPermission(PermissionKind.EnableAudioPlaybackTranscoding));
        }
        else
        {
            _logger.LogInformation(
                "User policy for {0}. EnablePlaybackRemuxing: {1} EnableVideoPlaybackTranscoding: {2} EnableAudioPlaybackTranscoding: {3}",
                user.Username,
                user.HasPermission(PermissionKind.EnablePlaybackRemuxing),
                user.HasPermission(PermissionKind.EnableVideoPlaybackTranscoding),
                user.HasPermission(PermissionKind.EnableAudioPlaybackTranscoding));
        }

        options.MaxBitrate = GetMaxBitrate(maxBitrate, user, ipAddress);

        if (!options.ForceDirectStream)
        {
            // direct-stream http streaming is currently broken
            options.EnableDirectStream = false;
        }

        // Beginning of Playback Determination
        var streamInfo = item.MediaType == MediaType.Audio
            ? streamBuilder.GetOptimalAudioStream(options)
            : streamBuilder.GetOptimalVideoStream(options);

        if ((enableFrameGeneration || enableLs1) && streamInfo?.PlayMethod != PlayMethod.Transcode)
        {
            RejectProcessingSource(mediaSource);
            return;
        }

        if (streamInfo is not null)
        {
            streamInfo.PlaySessionId = playSessionId;
            streamInfo.StartPositionTicks = startTimeTicks;

            if (enableVideoUpscaling && !EncodingHelper.IsNvidiaVsr(videoUpscalingMode) && videoUpscalingOptions is not null)
            {
                foreach (var option in videoUpscalingOptions)
                {
                    if (option.Key.StartsWith("videoUpscaling", StringComparison.Ordinal) && option.Key != "videoUpscalingMode"
                        && (!enableLs1 || option.Key == "videoUpscalingSharpness"))
                    {
                        streamInfo.SetOption(option.Key, option.Value);
                    }
                }
            }

            mediaSource.SupportsDirectPlay = streamInfo.PlayMethod == PlayMethod.DirectPlay;

            // Players do not handle this being set according to PlayMethod
            mediaSource.SupportsDirectStream =
                options.EnableDirectStream
                    ? streamInfo.PlayMethod == PlayMethod.DirectPlay || streamInfo.PlayMethod == PlayMethod.DirectStream
                    : streamInfo.PlayMethod == PlayMethod.DirectPlay;

            mediaSource.SupportsTranscoding =
                streamInfo.PlayMethod == PlayMethod.DirectStream
                || mediaSource.TranscodingContainer is not null
                || profile.TranscodingProfiles.Any(i => i.Type == streamInfo.MediaType && i.Context == options.Context);

            if (item is Audio)
            {
                if (!user.HasPermission(PermissionKind.EnableAudioPlaybackTranscoding))
                {
                    mediaSource.SupportsTranscoding = false;
                }
            }
            else if (item is Video)
            {
                if (!user.HasPermission(PermissionKind.EnableAudioPlaybackTranscoding)
                    && !user.HasPermission(PermissionKind.EnableVideoPlaybackTranscoding)
                    && !user.HasPermission(PermissionKind.EnablePlaybackRemuxing))
                {
                    mediaSource.SupportsTranscoding = false;
                }
            }

            if (mediaSource.IsRemote && user.HasPermission(PermissionKind.ForceRemoteSourceTranscoding))
            {
                mediaSource.SupportsDirectPlay = false;
                mediaSource.SupportsDirectStream = false;

                mediaSource.TranscodingUrl = streamInfo.ToUrl(null, claimsPrincipal.GetToken(), "&allowVideoStreamCopy=false&allowAudioStreamCopy=false");
                mediaSource.TranscodingContainer = streamInfo.Container;
                mediaSource.TranscodingSubProtocol = streamInfo.SubProtocol;
                if (streamInfo.AlwaysBurnInSubtitleWhenTranscoding)
                {
                    mediaSource.TranscodingUrl += "&alwaysBurnInSubtitleWhenTranscoding=true";
                }
            }
            else
            {
                if (!mediaSource.SupportsDirectPlay && (mediaSource.SupportsTranscoding || mediaSource.SupportsDirectStream))
                {
                    streamInfo.PlayMethod = PlayMethod.Transcode;
                    mediaSource.TranscodingUrl = streamInfo.ToUrl(null, claimsPrincipal.GetToken(), null);

                    if (!allowVideoStreamCopy || enableVideoProcessing)
                    {
                        mediaSource.TranscodingUrl += "&allowVideoStreamCopy=false";
                    }

                    if (!allowAudioStreamCopy)
                    {
                        mediaSource.TranscodingUrl += "&allowAudioStreamCopy=false";
                    }

                    if (streamInfo.AlwaysBurnInSubtitleWhenTranscoding)
                    {
                        mediaSource.TranscodingUrl += "&alwaysBurnInSubtitleWhenTranscoding=true";
                    }
                }
            }

            // Do this after the above so that StartPositionTicks is set
            // The token must not be null
            SetDeviceSpecificSubtitleInfo(streamInfo, mediaSource, claimsPrincipal.GetToken()!);
            mediaSource.DefaultAudioStreamIndex = streamInfo.AudioStreamIndex;
        }

        foreach (var attachment in mediaSource.MediaAttachments)
        {
            attachment.DeliveryUrl = string.Format(
                CultureInfo.InvariantCulture,
                "/Videos/{0}/{1}/Attachments/{2}",
                item.Id,
                mediaSource.Id,
                attachment.Index);
        }
    }

    /// <summary>
    /// Sort media source.
    /// </summary>
    /// <param name="result">Playback info response.</param>
    /// <param name="maxBitrate">Max bitrate.</param>
    /// <param name="preferredItemId">The id of the queried item, whose own media source must stay the default.</param>
    public void SortMediaSources(PlaybackInfoResponse result, long? maxBitrate, Guid preferredItemId = default)
    {
        var originalList = result.MediaSources.ToList();

        // The queried item's source carries the user's resume state for that version, so it must stay the
        // default the client plays. An unfavorable bitrate means transcoding it, not switching to a sibling version.
        var preferredId = preferredItemId.IsEmpty()
            ? null
            : preferredItemId.ToString("N", CultureInfo.InvariantCulture);

        result.MediaSources = result.MediaSources
            .OrderByDescending(i => preferredId is not null && string.Equals(i.Id, preferredId, StringComparison.OrdinalIgnoreCase))
            .ThenBy(i =>
            {
                // Nothing beats direct playing a file
                if (i.SupportsDirectPlay && i.Protocol == MediaProtocol.File)
                {
                    return 0;
                }

                return 1;
            })
            .ThenBy(i =>
            {
                // Let's assume direct streaming a file is just as desirable as direct playing a remote url
                if (i.SupportsDirectPlay || i.SupportsDirectStream)
                {
                    return 0;
                }

                return 1;
            })
            .ThenBy(i =>
            {
                return i.Protocol switch
                {
                    MediaProtocol.File => 0,
                    _ => 1,
                };
            })
            .ThenBy(i =>
            {
                if (maxBitrate.HasValue && i.Bitrate.HasValue)
                {
                    return i.Bitrate.Value <= maxBitrate.Value ? 0 : 2;
                }

                return 1;
            })
            .ThenBy(originalList.IndexOf)
            .ToArray();
    }

    /// <summary>
    /// Open media source.
    /// </summary>
    /// <param name="httpContext">Http Context.</param>
    /// <param name="request">Live stream request.</param>
    /// <returns>A <see cref="Task"/> containing the <see cref="LiveStreamResponse"/>.</returns>
    public async Task<LiveStreamResponse> OpenMediaSource(HttpContext httpContext, LiveStreamRequest request)
    {
        var result = await _mediaSourceManager.OpenLiveStream(request, CancellationToken.None).ConfigureAwait(false);

        RewritePublishedLiveStreamPath(result.MediaSource, httpContext.Request);

        var profile = request.DeviceProfile;
        if (profile is null)
        {
            var clientCapabilities = _deviceManager.GetCapabilities(httpContext.User.GetDeviceId());
            if (clientCapabilities is not null)
            {
                profile = clientCapabilities.DeviceProfile;
            }
        }

        if (profile is not null)
        {
            var item = _libraryManager.GetItemById<BaseItem>(request.ItemId)
                ?? throw new ResourceNotFoundException();

            SetDeviceSpecificData(
                item,
                result.MediaSource,
                profile,
                httpContext.User,
                request.MaxStreamingBitrate,
                request.StartTimeTicks ?? 0,
                result.MediaSource.Id,
                request.AudioStreamIndex,
                request.SubtitleStreamIndex,
                request.MaxAudioChannels,
                request.PlaySessionId,
                request.UserId,
                request.EnableDirectPlay,
                request.EnableDirectStream,
                true,
                true,
                true,
                request.VideoUpscalingMode,
                request.VideoUpscalingWidth,
                request.VideoUpscalingHeight,
                request.VideoUpscalingOptions,
                request.AlwaysBurnInSubtitleWhenTranscoding,
                httpContext.GetNormalizedRemoteIP(),
                request.VideoTrueHdr,
                request.VideoTrueHdrPeakBrightness,
                request.VideoTrueHdrContrast,
                request.VideoTrueHdrSaturation,
                request.VideoTrueHdrMiddleGray,
                request.VideoFrameGeneration,
                request.VideoFrameGenerationMultiplier,
                request.VideoFrameGenerationTargetFramerate,
                request.VideoFrameGenerationFlowScale,
                request.VideoFrameGenerationPerformance);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(result.MediaSource.TranscodingUrl))
            {
                result.MediaSource.TranscodingUrl += "&LiveStreamId=" + result.MediaSource.LiveStreamId;
            }
        }

        // here was a check if (result.MediaSource is not null) but Rider said it will never be null
        NormalizeMediaSourceContainer(result.MediaSource, profile!, DlnaProfileType.Video);

        return result;
    }

    /// <summary>
    /// Normalize media source container.
    /// </summary>
    /// <param name="mediaSource">Media source.</param>
    /// <param name="profile">Device profile.</param>
    /// <param name="type">Dlna profile type.</param>
    public void NormalizeMediaSourceContainer(MediaSourceInfo mediaSource, DeviceProfile profile, DlnaProfileType type)
    {
        mediaSource.Container = StreamBuilder.NormalizeMediaSourceFormatIntoSingleContainer(mediaSource.Container, profile, type);
    }

    private void SetDeviceSpecificSubtitleInfo(StreamInfo info, MediaSourceInfo mediaSource, string accessToken)
    {
        var profiles = info.GetSubtitleProfiles(_mediaEncoder, false, "-", accessToken);
        mediaSource.DefaultSubtitleStreamIndex = info.SubtitleStreamIndex;

        mediaSource.TranscodeReasons = info.TranscodeReasons;

        foreach (var profile in profiles)
        {
            foreach (var stream in mediaSource.MediaStreams)
            {
                if (stream.Type == MediaStreamType.Subtitle && stream.Index == profile.Index)
                {
                    stream.DeliveryMethod = profile.DeliveryMethod;

                    if (profile.DeliveryMethod == SubtitleDeliveryMethod.External)
                    {
                        stream.DeliveryUrl = profile.Url.TrimStart('-');
                        stream.IsExternalUrl = profile.IsExternalUrl;
                    }
                }
            }
        }
    }

    private int? GetMaxBitrate(int? clientMaxBitrate, User user, IPAddress ipAddress)
    {
        var maxBitrate = clientMaxBitrate;
        var remoteClientMaxBitrate = user.RemoteClientBitrateLimit ?? 0;

        if (remoteClientMaxBitrate <= 0)
        {
            remoteClientMaxBitrate = _serverConfigurationManager.Configuration.RemoteClientBitrateLimit;
        }

        if (remoteClientMaxBitrate > 0)
        {
            var isInLocalNetwork = _networkManager.IsInLocalNetwork(ipAddress);

            _logger.LogInformation("RemoteClientBitrateLimit: {0}, RemoteIP: {1}, IsInLocalNetwork: {2}", remoteClientMaxBitrate, ipAddress, isInLocalNetwork);
            if (!isInLocalNetwork)
            {
                maxBitrate = Math.Min(maxBitrate ?? remoteClientMaxBitrate, remoteClientMaxBitrate);
            }
        }

        return maxBitrate;
    }

    /// <summary>
    /// Rewrites a Live TV media source's <see cref="MediaSourceInfo.Path"/> to the request-appropriate published
    /// URL when it points at a Jellyfin-hosted live stream buffer, so response copies never leak server-local
    /// addresses. Only opened live streams are eligible. The shared instance held by
    /// <see cref="IMediaSourceManager"/> is never touched by this method.
    /// </summary>
    /// <param name="mediaSource">The media source clone to rewrite in place.</param>
    /// <param name="request">The current <see cref="HttpRequest"/>.</param>
    private void RewritePublishedLiveStreamPath(MediaSourceInfo mediaSource, HttpRequest request)
    {
        // Opened live streams always carry a LiveStreamId; this excludes pre-open and plugin/remote sources.
        if (string.IsNullOrEmpty(mediaSource.LiveStreamId))
        {
            return;
        }

        var baseUrl = _serverConfigurationManager.GetNetworkConfiguration().BaseUrl;
        var publishedPath = GetPublishedLiveStreamPath(_appHost.GetSmartApiUrl(request), mediaSource.Path, mediaSource.Protocol, baseUrl);

        if (publishedPath is not null)
        {
            mediaSource.Path = publishedPath;
            return;
        }

        if (mediaSource.Path is not null && mediaSource.Path.Contains("/LiveTv/LiveStreamFiles/", StringComparison.OrdinalIgnoreCase))
        {
            _logger.LogDebug("Not rewriting live stream path for media source {MediaSourceId}: the local path did not resolve under the request's smart API URL/BaseUrl", mediaSource.Id);
        }
    }

    /// <summary>
    /// Resolves a Jellyfin-hosted Live TV buffer path to its request-appropriate published equivalent.
    /// Returns null when the path isn't a Jellyfin-hosted <c>/LiveTv/LiveStreamFiles/</c> HTTP URL.
    /// </summary>
    /// <param name="smartApiUrl">The request-appropriate base URL, as returned by <see cref="IServerApplicationHost.GetSmartApiUrl(HttpRequest)"/>.</param>
    /// <param name="localPath">The media source's local (LAN-access) path, as built from <see cref="IServerApplicationHost.GetApiUrlForLocalAccess"/>.</param>
    /// <param name="protocol">The media source's protocol.</param>
    /// <param name="baseUrl">The server's configured BaseUrl, if any.</param>
    /// <returns>The published path, or null if the local path should be left unchanged.</returns>
    internal static string? GetPublishedLiveStreamPath(
        string smartApiUrl,
        string? localPath,
        MediaProtocol protocol,
        string baseUrl)
    {
        if (protocol != MediaProtocol.Http
            || !Uri.TryCreate(localPath, UriKind.Absolute, out var localUri))
        {
            return null;
        }

        var relativePath = localUri.PathAndQuery;
        if (!string.IsNullOrEmpty(baseUrl))
        {
            var basePrefix = baseUrl + "/";
            if (!relativePath.StartsWith(basePrefix, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            relativePath = relativePath[baseUrl.Length..];
        }

        if (!relativePath.StartsWith("/LiveTv/LiveStreamFiles/", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var prefix = smartApiUrl.TrimEnd('/');
        if (!string.IsNullOrEmpty(baseUrl))
        {
            var includesBaseUrl = Uri.TryCreate(prefix, UriKind.Absolute, out var publishedUri)
                && Uri.UnescapeDataString(publishedUri.AbsolutePath)
                    .TrimEnd('/')
                    .EndsWith(baseUrl, StringComparison.OrdinalIgnoreCase);

            if (!includesBaseUrl)
            {
                prefix += baseUrl;
            }
        }

        return prefix + relativePath;
    }

    private static void RejectProcessingSource(MediaSourceInfo source)
    {
        source.SupportsDirectPlay = false;
        source.SupportsDirectStream = false;
        source.SupportsTranscoding = false;
        source.TranscodingUrl = null;
    }

    private TranscodingProfile[] GetNvencProfiles(DeviceProfile profile)
    {
        bool SupportsNvenc(string codec) => codec.ToLowerInvariant() switch
        {
            "h264" => _mediaEncoder.SupportsEncoder("h264_nvenc"),
            "hevc" or "h265" => _mediaEncoder.SupportsEncoder("hevc_nvenc"),
            "av1" => _mediaEncoder.SupportsEncoder("av1_nvenc"),
            _ => false
        };

        var supported = new List<TranscodingProfile>();
        foreach (var candidate in profile.TranscodingProfiles)
        {
            if (candidate.Type != DlnaProfileType.Video || candidate.Context != EncodingContext.Streaming)
            {
                continue;
            }

            var codecs = string.Join(',', ContainerHelper.Split(candidate.VideoCodec).Where(SupportsNvenc));
            if (codecs.Length != 0)
            {
                supported.Add(new TranscodingProfile(candidate) { VideoCodec = codecs });
            }
        }

        return supported.ToArray();
    }

    private static DeviceProfile WithTranscodingProfiles(DeviceProfile profile, TranscodingProfile[] transcodingProfiles)
        => new()
        {
            Id = profile.Id,
            Name = profile.Name,
            MaxStreamingBitrate = profile.MaxStreamingBitrate,
            MaxStaticBitrate = profile.MaxStaticBitrate,
            MusicStreamingTranscodingBitrate = profile.MusicStreamingTranscodingBitrate,
            MaxStaticMusicBitrate = profile.MaxStaticMusicBitrate,
            DirectPlayProfiles = profile.DirectPlayProfiles,
            TranscodingProfiles = transcodingProfiles,
            ContainerProfiles = profile.ContainerProfiles,
            CodecProfiles = profile.CodecProfiles,
            SubtitleProfiles = profile.SubtitleProfiles
        };

    internal static (VideoUpscalingMode Mode, int? Width, int? Height) GetVideoUpscalingTarget(
        MediaSourceInfo mediaSource,
        VideoUpscalingMode mode,
        int? maximumWidth,
        int? maximumHeight)
    {
        var videoStream = mediaSource.VideoStream;
        if (mode == VideoUpscalingMode.None
            || videoStream?.Width is not > 0
            || videoStream.VideoRange == VideoRange.HDR
            || videoStream.Height is not > 0
            || maximumWidth is not > 0
            || maximumHeight is not > 0)
        {
            return (VideoUpscalingMode.None, null, null);
        }

        var rotated = (EncodingHelper.IsNvidiaVsr(mode) || mode is VideoUpscalingMode.Ls1Balanced or VideoUpscalingMode.Ls1Performance)
            && Math.Abs(videoStream.Rotation ?? 0) == 90;
        var sourceWidth = (rotated ? videoStream.Height : videoStream.Width).Value;
        var sourceHeight = (rotated ? videoStream.Width : videoStream.Height).Value;
        if (EncodingHelper.IsNvidiaVsr(mode) && (sourceWidth > 1920 || sourceHeight > 1080))
        {
            return (VideoUpscalingMode.None, null, null);
        }

        var aspectRatio = videoStream.Width.Value / (double)videoStream.Height.Value;
        var aspectRatioParts = videoStream.AspectRatio?.Split(':', 2);
        if (aspectRatioParts?.Length == 2
            && double.TryParse(aspectRatioParts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var aspectWidth)
            && double.TryParse(aspectRatioParts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var aspectHeight)
            && aspectWidth > 0
            && aspectHeight > 0)
        {
            aspectRatio = aspectWidth / aspectHeight;
        }

        if (rotated)
        {
            aspectRatio = 1 / aspectRatio;
        }

        int width;
        int height;
        if (aspectRatio >= maximumWidth.Value / (double)maximumHeight.Value)
        {
            width = maximumWidth.Value;
            height = 2 * ((int)Math.Floor(width / aspectRatio) / 2);
        }
        else
        {
            height = maximumHeight.Value;
            width = 2 * ((int)Math.Floor(height * aspectRatio) / 2);
        }

        if (width <= sourceWidth || height <= sourceHeight)
        {
            return (VideoUpscalingMode.None, null, null);
        }

        return (mode, width, height);
    }

    internal static TranscodingProfile? GetVideoTrueHdrProfile(
        MediaSourceInfo mediaSource,
        DeviceProfile profile,
        VideoUpscalingMode mode,
        int? outputWidth,
        int? outputHeight,
        float? outputFramerate = null)
    {
        var video = mediaSource.VideoStream;
        if (video?.Width is not > 0 || video.Height is not > 0 || video.VideoRange == VideoRange.HDR
            || (mode != VideoUpscalingMode.None && !EncodingHelper.IsNvidiaVsr(mode)))
        {
            return null;
        }

        var rotated = Math.Abs(video.Rotation ?? 0) == 90;
        var width = (rotated ? video.Height : video.Width).Value;
        var height = (rotated ? video.Width : video.Height).Value;
        var scale = EncodingHelper.IsNvidiaVsr(mode)
            ? EncodingHelper.GetNvidiaVsrScale(mode, width, height, outputWidth ?? width, outputHeight ?? height)
            : 1;
        if (width * scale > 3840 || height * scale > 2160)
        {
            return null;
        }

        bool SatisfiesOutput(ProfileCondition condition)
        {
            if (condition.Property == ProfileConditionValue.VideoProfile)
            {
                condition = new ProfileCondition
                {
                    Property = condition.Property,
                    Condition = condition.Condition,
                    IsRequired = condition.IsRequired,
                    Value = condition.Value.Replace(" ", string.Empty, StringComparison.Ordinal)
                };
            }

            return ConditionProcessor.IsVideoConditionSatisfied(
                condition,
                outputWidth ?? width,
                outputHeight ?? height,
                10,
                null,
                "main10",
                VideoRangeType.HDR10,
                null,
                outputFramerate ?? video.ReferenceFrameRate,
                null,
                mediaSource.Timestamp,
                false,
                false,
                null,
                mediaSource.MediaStreams.Count,
                1,
                mediaSource.GetStreamCount(MediaStreamType.Audio),
                "hvc1",
                false,
                0);
        }

        foreach (var transcode in profile.TranscodingProfiles)
        {
            if (transcode.Type != DlnaProfileType.Video || transcode.Context != EncodingContext.Streaming
                || transcode.Protocol != MediaStreamProtocol.hls
                || !string.Equals(transcode.Container, "mp4", StringComparison.OrdinalIgnoreCase)
                || !ContainerHelper.ContainsContainer(transcode.VideoCodec, false, "hevc"))
            {
                continue;
            }

            var conditions = profile.CodecProfiles
                .Where(codec => codec.Type == CodecType.Video && codec.ContainsAnyCodec("hevc", "mp4", true)
                    && codec.ApplyConditions.All(SatisfiesOutput))
                .SelectMany(codec => codec.Conditions)
                .Concat(transcode.Conditions)
                .ToArray();
            // An unconstrained HEVC profile is not evidence that the display supports HDR.
            if (conditions.Any(condition => condition.Property == ProfileConditionValue.VideoRangeType
                    && condition.Condition is ProfileConditionType.Equals or ProfileConditionType.EqualsAny
                    && SatisfiesOutput(condition))
                && conditions.Where(condition => condition.Property is ProfileConditionValue.VideoRangeType
                    or ProfileConditionValue.VideoProfile or ProfileConditionValue.VideoBitDepth
                    or ProfileConditionValue.Width or ProfileConditionValue.Height).All(SatisfiesOutput))
            {
                return transcode;
            }
        }

        return null;
    }
}
