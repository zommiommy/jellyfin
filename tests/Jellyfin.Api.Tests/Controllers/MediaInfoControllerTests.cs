using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Api.Controllers;
using Jellyfin.Api.Helpers;
using Jellyfin.Api.Models.MediaInfoDtos;
using Jellyfin.Database.Implementations.Entities;
using MediaBrowser.Common.Net;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Configuration;
using MediaBrowser.Controller.Devices;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.MediaInfo;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Jellyfin.Api.Tests.Controllers;

public class MediaInfoControllerTests
{
    private const string SourceId = "video-source";
    private readonly MediaInfoController _controller;
    private LiveStreamRequest? _openedRequest;

    public MediaInfoControllerTests()
    {
        var mediaSource = new MediaSourceInfo
        {
            Id = SourceId,
            Path = "/media/video.mkv",
            Protocol = MediaProtocol.File,
            Container = "mkv",
            RequiresOpening = true,
            OpenToken = "test-token"
        };
        var mediaSourceManager = new Mock<IMediaSourceManager>();
        mediaSourceManager
            .Setup(x => x.GetPlaybackMediaSources(It.IsAny<BaseItem>(), It.IsAny<User>(), true, true, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new[] { mediaSource });
        mediaSourceManager
            .Setup(x => x.OpenLiveStream(It.IsAny<LiveStreamRequest>(), It.IsAny<CancellationToken>()))
            .Callback<LiveStreamRequest, CancellationToken>((request, _) => _openedRequest = request)
            .ReturnsAsync(new LiveStreamResponse(mediaSource));

        var libraryManager = new Mock<ILibraryManager>();
        libraryManager.Setup(x => x.GetItemById<BaseItem>(It.IsAny<Guid>(), It.IsAny<User>())).Returns(new Movie());
        var userManager = Mock.Of<IUserManager>();
        var deviceManager = Mock.Of<IDeviceManager>();
        var helper = new MediaInfoHelper(
            userManager,
            libraryManager.Object,
            mediaSourceManager.Object,
            Mock.Of<IMediaEncoder>(),
            Mock.Of<IServerConfigurationManager>(),
            NullLogger<MediaInfoHelper>.Instance,
            Mock.Of<INetworkManager>(),
            deviceManager,
            Mock.Of<IServerApplicationHost>());

        _controller = new MediaInfoController(
            mediaSourceManager.Object,
            deviceManager,
            libraryManager.Object,
            NullLogger<MediaInfoController>.Instance,
            helper,
            userManager)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
    }

    [Theory]
    [InlineData(399, null, null, null)]
    [InlineData(2001, null, null, null)]
    [InlineData(null, -1, null, null)]
    [InlineData(null, 201, null, null)]
    [InlineData(null, null, -1, null)]
    [InlineData(null, null, 201, null)]
    [InlineData(null, null, null, 9)]
    [InlineData(null, null, null, 101)]
    public async Task VideoProcessing_InvalidTrueHdrValues_ReturnBadRequestRegardlessOfEnableFlag(int? peakBrightness, int? contrast, int? saturation, int? middleGray)
    {
        foreach (var enabled in new[] { false, true })
        {
            var playbackResult = await PostPlaybackInfo(new PlaybackInfoDto
            {
                VideoTrueHdr = enabled,
                VideoTrueHdrPeakBrightness = peakBrightness,
                VideoTrueHdrContrast = contrast,
                VideoTrueHdrSaturation = saturation,
                VideoTrueHdrMiddleGray = middleGray
            });
            var liveResult = await OpenLiveStream(new OpenLiveStreamDto
            {
                VideoTrueHdr = enabled,
                VideoTrueHdrPeakBrightness = peakBrightness,
                VideoTrueHdrContrast = contrast,
                VideoTrueHdrSaturation = saturation,
                VideoTrueHdrMiddleGray = middleGray
            });

            Assert.IsType<BadRequestObjectResult>(playbackResult.Result);
            Assert.IsType<BadRequestObjectResult>(liveResult.Result);
        }
    }

    [Theory]
    [InlineData(null, null, null, null)]
    [InlineData(400, 0, 0, 10)]
    [InlineData(2000, 200, 200, 100)]
    public async Task VideoProcessing_TrueHdrBoundaries_ReturnMediaSources(int? peakBrightness, int? contrast, int? saturation, int? middleGray)
    {
        var playbackResult = await PostPlaybackInfo(new PlaybackInfoDto
        {
            VideoTrueHdr = true,
            VideoTrueHdrPeakBrightness = peakBrightness,
            VideoTrueHdrContrast = contrast,
            VideoTrueHdrSaturation = saturation,
            VideoTrueHdrMiddleGray = middleGray
        });
        var liveResult = await OpenLiveStream(new OpenLiveStreamDto
        {
            VideoTrueHdr = true,
            VideoTrueHdrPeakBrightness = peakBrightness,
            VideoTrueHdrContrast = contrast,
            VideoTrueHdrSaturation = saturation,
            VideoTrueHdrMiddleGray = middleGray
        });

        Assert.Equal(SourceId, Assert.Single(Assert.IsType<PlaybackInfoResponse>(playbackResult.Value).MediaSources).Id);
        Assert.Equal(SourceId, Assert.IsType<LiveStreamResponse>(liveResult.Value).MediaSource.Id);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(25)]
    public async Task VideoProcessing_UndefinedUpscalingMode_ReturnsBadRequest(int mode)
    {
        var playbackResult = await PostPlaybackInfo(new PlaybackInfoDto
        {
            VideoUpscalingMode = (VideoUpscalingMode)mode,
            VideoUpscalingWidth = 3840,
            VideoUpscalingHeight = 2160
        });
        var liveResult = await OpenLiveStream(new OpenLiveStreamDto
        {
            VideoUpscalingMode = (VideoUpscalingMode)mode,
            VideoUpscalingWidth = 3840,
            VideoUpscalingHeight = 2160
        });

        Assert.IsType<BadRequestObjectResult>(playbackResult.Result);
        Assert.IsType<BadRequestObjectResult>(liveResult.Result);
    }

    [Theory]
    [InlineData(VideoUpscalingMode.NvidiaVsrLow)]
    [InlineData(VideoUpscalingMode.NvidiaVsrMedium)]
    [InlineData(VideoUpscalingMode.NvidiaVsrHigh)]
    [InlineData(VideoUpscalingMode.NvidiaVsrUltra)]
    [InlineData(VideoUpscalingMode.NvidiaVsrQLow)]
    [InlineData(VideoUpscalingMode.NvidiaVsrQMedium)]
    [InlineData(VideoUpscalingMode.NvidiaVsrQHigh)]
    [InlineData(VideoUpscalingMode.NvidiaVsrQUltra)]
    [InlineData(VideoUpscalingMode.Ls1Balanced)]
    [InlineData(VideoUpscalingMode.Ls1Performance)]
    [InlineData(VideoUpscalingMode.Nis)]
    [InlineData(VideoUpscalingMode.Sgsr)]
    [InlineData(VideoUpscalingMode.BicubicCas)]
    [InlineData(VideoUpscalingMode.Xbr)]
    [InlineData(VideoUpscalingMode.SharpBilinear)]
    [InlineData(VideoUpscalingMode.Integer)]
    [InlineData(VideoUpscalingMode.NearestNeighbor)]
    public async Task VideoProcessing_SupportedUpscalingMode_ReturnsMediaSources(VideoUpscalingMode mode)
    {
        var playbackResult = await PostPlaybackInfo(new PlaybackInfoDto
        {
            VideoUpscalingMode = mode,
            VideoUpscalingWidth = 3840,
            VideoUpscalingHeight = 2160
        });
        var liveResult = await OpenLiveStream(new OpenLiveStreamDto
        {
            VideoUpscalingMode = mode,
            VideoUpscalingWidth = 3840,
            VideoUpscalingHeight = 2160
        });

        Assert.Equal(SourceId, Assert.Single(Assert.IsType<PlaybackInfoResponse>(playbackResult.Value).MediaSources).Id);
        Assert.Equal(SourceId, Assert.IsType<LiveStreamResponse>(liveResult.Value).MediaSource.Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VideoProcessing_OpenLiveSource_PreservesFrameGenerationSettings(bool autoOpen)
    {
        var tuning = new Dictionary<string, string> { ["videoUpscalingSharpness"] = "4" };
        if (autoOpen)
        {
            await PostPlaybackInfo(new PlaybackInfoDto
            {
                AutoOpenLiveStream = true, VideoUpscalingMode = VideoUpscalingMode.Ls1Balanced, VideoUpscalingWidth = 1920, VideoUpscalingHeight = 1080,
                VideoUpscalingOptions = tuning, VideoFrameGeneration = VideoFrameGenerationMode.Lsfg3, VideoFrameGenerationMultiplier = 2.5,
                VideoFrameGenerationTargetFramerate = 60, VideoFrameGenerationFlowScale = 67, VideoFrameGenerationPerformance = true
            });
        }
        else
        {
            await OpenLiveStream(new OpenLiveStreamDto
            {
                VideoUpscalingMode = VideoUpscalingMode.Ls1Balanced, VideoUpscalingWidth = 1920, VideoUpscalingHeight = 1080,
                VideoUpscalingOptions = tuning, VideoFrameGeneration = VideoFrameGenerationMode.Lsfg3, VideoFrameGenerationMultiplier = 2.5,
                VideoFrameGenerationTargetFramerate = 60, VideoFrameGenerationFlowScale = 67, VideoFrameGenerationPerformance = true
            });
        }

        var opened = Assert.IsType<LiveStreamRequest>(_openedRequest);
        Assert.Equal(VideoUpscalingMode.Ls1Balanced, opened.VideoUpscalingMode);
        Assert.Equal("4", opened.VideoUpscalingOptions["videoUpscalingSharpness"]);
        Assert.Equal(VideoFrameGenerationMode.Lsfg3, opened.VideoFrameGeneration);
        Assert.Equal(2.5, opened.VideoFrameGenerationMultiplier);
        Assert.Equal(60.0, opened.VideoFrameGenerationTargetFramerate);
        Assert.Equal(67, opened.VideoFrameGenerationFlowScale);
        Assert.True(opened.VideoFrameGenerationPerformance);
    }

    [Theory]
    [InlineData((VideoFrameGenerationMode)4, null, null, null)]
    [InlineData(VideoFrameGenerationMode.Lsfg1, 3.0, null, null)]
    [InlineData(VideoFrameGenerationMode.Lsfg2, 2.5, null, null)]
    [InlineData(VideoFrameGenerationMode.Lsfg2, null, 60.0, null)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, 21.0, null, null)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, null, 241.0, null)]
    [InlineData(VideoFrameGenerationMode.Lsfg3, null, null, 9)]
    public async Task VideoProcessing_InvalidFrameGeneration_ReturnsBadRequest(VideoFrameGenerationMode mode, double? multiplier, double? target, int? flow)
    {
        var playback = await PostPlaybackInfo(new PlaybackInfoDto
        {
            VideoFrameGeneration = mode,
            VideoFrameGenerationMultiplier = multiplier,
            VideoFrameGenerationTargetFramerate = target,
            VideoFrameGenerationFlowScale = flow
        });
        var live = await OpenLiveStream(new OpenLiveStreamDto
        {
            VideoFrameGeneration = mode,
            VideoFrameGenerationMultiplier = multiplier,
            VideoFrameGenerationTargetFramerate = target,
            VideoFrameGenerationFlowScale = flow
        });

        Assert.IsType<BadRequestObjectResult>(playback.Result);
        Assert.IsType<BadRequestObjectResult>(live.Result);
    }

    [Theory]
    [InlineData(VideoUpscalingMode.Ls1Balanced, "5")]
    [InlineData(VideoUpscalingMode.Ls1Performance, "1.5")]
    [InlineData(VideoUpscalingMode.Nis, "-1")]
    [InlineData(VideoUpscalingMode.BicubicCas, "11")]
    [InlineData(VideoUpscalingMode.Sgsr, "")]
    [InlineData(VideoUpscalingMode.Xbr, "3")]
    [InlineData(VideoUpscalingMode.None, "0")]
    public async Task VideoProcessing_InvalidSharpness_ReturnsBadRequest(VideoUpscalingMode mode, string sharpness)
    {
        var options = new Dictionary<string, string> { ["videoUpscalingSharpness"] = sharpness };
        var playback = await PostPlaybackInfo(new PlaybackInfoDto
        {
            VideoUpscalingMode = mode, VideoUpscalingWidth = 1920, VideoUpscalingHeight = 1080, VideoUpscalingOptions = options
        });
        var live = await OpenLiveStream(new OpenLiveStreamDto
        {
            VideoUpscalingMode = mode, VideoUpscalingWidth = 1920, VideoUpscalingHeight = 1080, VideoUpscalingOptions = options
        });

        Assert.IsType<BadRequestObjectResult>(playback.Result);
        Assert.IsType<BadRequestObjectResult>(live.Result);
    }

    private Task<ActionResult<PlaybackInfoResponse>> PostPlaybackInfo(PlaybackInfoDto request)
        => _controller.GetPostedPlaybackInfo(
            itemId: Guid.Empty,
            userId: null,
            maxStreamingBitrate: null,
            startTimeTicks: null,
            audioStreamIndex: null,
            subtitleStreamIndex: null,
            maxAudioChannels: null,
            mediaSourceId: null,
            liveStreamId: null,
            autoOpenLiveStream: null,
            enableDirectPlay: null,
            enableDirectStream: null,
            enableTranscoding: null,
            allowVideoStreamCopy: null,
            allowAudioStreamCopy: null,
            playbackInfoDto: request);

    private Task<ActionResult<LiveStreamResponse>> OpenLiveStream(OpenLiveStreamDto request)
        => _controller.OpenLiveStream(
            openToken: null,
            userId: null,
            playSessionId: null,
            maxStreamingBitrate: null,
            startTimeTicks: null,
            audioStreamIndex: null,
            subtitleStreamIndex: null,
            maxAudioChannels: null,
            itemId: null,
            openLiveStreamDto: request,
            enableDirectPlay: null,
            enableDirectStream: null,
            alwaysBurnInSubtitleWhenTranscoding: null);
}
