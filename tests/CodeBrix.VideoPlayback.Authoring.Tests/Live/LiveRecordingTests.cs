using System;
using System.IO;
using CodeBrix.VideoEncoding.Av1;
using CodeBrix.VideoPlayback.Authoring.Captions;
using CodeBrix.VideoPlayback.Authoring.Encoding;
using CodeBrix.VideoPlayback.Authoring.Internal;
using CodeBrix.VideoPlayback.Authoring.Live;
using CodeBrix.VideoPlayback.Captions;
using CodeBrix.VideoProcessing.Core.Media;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoPlayback.Authoring.Tests.Live;

/// <summary>
/// The recording file brings back every setting a recording was started with - it is the request a recovery
/// completes the file with.
/// </summary>
public class LiveRecordingTests
{
    [Fact]
    public void Save_and_Load_round_trip_every_setting_including_awkward_text()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("recording-round-trip");
        LiveAuthoringRequest request = new LiveAuthoringRequest
        {
            Flavour = VideoAuthoringFlavour.Master,
            OutputPath = work.File("take one.cbvmaster"),
            Width = 1280,
            Height = 720,
            FrameRate = new FrameRate(30000, 1001),
            ColorRange = VideoColorRange.Full,
            ColorMatrix = VideoColorMatrix.Bt709,
            ColorPrimaries = VideoColorPrimaries.Bt709,
            ColorTransfer = VideoColorTransfer.Bt709,
            ChaptersPath = work.File("chapters.ffmeta"),
            Title = "Line one\nline two \\ with a tab\there",
            Container = AuthoringContainerFormat.Matroska,
            CuesToFront = false,
            RequireNoExtraPlaybackPackages = true,
            ValidateProfile = false,
            FailWhenProfileFails = false,
            TemporaryFolder = work.Path,
            RealTimeWindow = TimeSpan.FromMilliseconds(1500),
        };
        request.Video.Usage = Av1EncoderUsage.GoodQuality;
        request.Video.CpuUsed = 4;
        request.Video.Threads = 3;
        request.Video.ConstantRateFactor = 22;
        request.Video.KeyframeIntervalFrames = 60;
        request.Video.TrackName = "Cam\t1";
        request.Video.Alpha = AuthoringAlphaMode.Include;
        request.Video.FillTransparentPixels = false;
        request.Video.AlphaConstantRateFactor = 12;
        request.Video.BitDepth = 10;
        request.Audio.Codec = AuthoringAudioCodec.Flac;
        request.Audio.BitrateKilobitsPerSecond = 160;
        request.Audio.VorbisQuality = 4.25;
        request.Audio.SampleRateHz = 44100;
        request.Audio.Channels = 1;
        request.Audio.Language = "de-CH";
        request.Audio.Name = "Mic";
        request.Audio.FlacBitDepth = 24;
        request.Captions.Add(new AuthoringCaptionInput(work.File("a\tb.vtt"), "en", "English\tSDH", CaptionTrackFlags.HearingImpaired));
        request.Captions.Add(new AuthoringCaptionInput(work.File("c.vtt"), "fr"));
        LiveRecording recording = LiveRecording.For(request);
        recording.AlphaState = LiveRecording.AlphaOpaque;

        //Act
        recording.Save();
        LiveRecording loaded = LiveRecording.Load(recording.Path);
        LiveAuthoringRequest back = loaded.Request;

        //Assert
        loaded.Path.Should().Be(work.File("take one.live-recording"));
        loaded.VideoPath.Should().Be(work.File("take one.live.video.ivf"));
        loaded.AlphaState.Should().Be(LiveRecording.AlphaOpaque);
        back.Flavour.Should().Be(VideoAuthoringFlavour.Master);
        back.OutputPath.Should().Be(Path.GetFullPath(request.OutputPath));
        back.Width.Should().Be(1280);
        back.Height.Should().Be(720);
        back.FrameRate.Should().Be(new FrameRate(30000, 1001));
        back.ColorRange.Should().Be(VideoColorRange.Full);
        back.ColorMatrix.Should().Be(VideoColorMatrix.Bt709);
        back.ColorPrimaries.Should().Be(VideoColorPrimaries.Bt709);
        back.ColorTransfer.Should().Be(VideoColorTransfer.Bt709);
        back.ChaptersPath.Should().Be(request.ChaptersPath);
        back.Title.Should().Be(request.Title);
        back.Container.Should().Be(AuthoringContainerFormat.Matroska);
        back.CuesToFront.Should().BeFalse();
        back.RequireNoExtraPlaybackPackages.Should().BeTrue();
        back.ValidateProfile.Should().BeFalse();
        back.FailWhenProfileFails.Should().BeFalse();
        back.RealTimeWindow.Should().Be(TimeSpan.FromMilliseconds(1500));
        back.Video.Usage.Should().Be(Av1EncoderUsage.GoodQuality);
        back.Video.CpuUsed.Should().Be(4);
        back.Video.Threads.Should().Be(3);
        back.Video.ConstantRateFactor.Should().Be(22);
        back.Video.KeyframeIntervalFrames.Should().Be(60);
        back.Video.TrackName.Should().Be("Cam\t1");
        back.Video.Alpha.Should().Be(AuthoringAlphaMode.Include);
        back.Video.FillTransparentPixels.Should().BeFalse();
        back.Video.AlphaConstantRateFactor.Should().Be(12);
        back.Video.BitDepth.Should().Be(10);
        back.Audio.Codec.Should().Be(AuthoringAudioCodec.Flac);
        back.Audio.BitrateKilobitsPerSecond.Should().Be(160);
        back.Audio.VorbisQuality.Should().Be(4.25);
        back.Audio.SampleRateHz.Should().Be(44100);
        back.Audio.Channels.Should().Be(1);
        back.Audio.Language.Should().Be("de-CH");
        back.Audio.Name.Should().Be("Mic");
        back.Audio.FlacBitDepth.Should().Be(24);
        back.Captions.Count.Should().Be(2);
        back.Captions[0].Path.Should().Be(work.File("a\tb.vtt"));
        back.Captions[0].Name.Should().Be("English\tSDH");
        back.Captions[0].Flags.Should().Be(CaptionTrackFlags.HearingImpaired);
        back.Captions[1].Language.Should().Be("fr");
        back.Captions[1].Name.Should().Be(string.Empty);
    }

    [Fact]
    public void Load_refuses_a_file_that_is_not_a_recording_or_is_damaged()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("recording-damaged");
        string wrongName = work.File("x.txt");
        File.WriteAllText(wrongName, LiveRecording.FirstLine + "\n");
        string wrongStart = work.File("y.live-recording");
        File.WriteAllText(wrongStart, "something else\n");
        string missingKey = work.File("z.live-recording");
        File.WriteAllText(missingKey, LiveRecording.FirstLine + "\nflavour=Master\n");

        //Act / Assert
        ((Action)(() => LiveRecording.Load(wrongName))).Should().Throw<VideoAuthoringException>().WithMessage("*its name does not end in*");
        ((Action)(() => LiveRecording.Load(wrongStart))).Should().Throw<VideoAuthoringException>().WithMessage("*does not begin*");
        ((Action)(() => LiveRecording.Load(missingKey))).Should().Throw<VideoAuthoringException>().WithMessage("*is damaged: it has no 'output' line*");
    }
}
