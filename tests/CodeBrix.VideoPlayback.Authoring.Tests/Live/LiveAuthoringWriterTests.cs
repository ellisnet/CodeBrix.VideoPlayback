using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodeBrix.VideoEncoding.Av1;
using CodeBrix.VideoPlayback.Authoring.Captions;
using CodeBrix.VideoPlayback.Authoring.Encoding;
using CodeBrix.VideoPlayback.Authoring.Live;
using CodeBrix.VideoPlayback.Captions;
using CodeBrix.VideoPlayback.Containers;
using CodeBrix.VideoPlayback.Containers.Cbv;
using CodeBrix.VideoPlayback.Containers.Matroska;
using CodeBrix.VideoPlayback.Decoding;
using CodeBrix.VideoPlayback.Sources;
using CodeBrix.VideoProcessing.Core.Frames;
using CodeBrix.VideoProcessing.Core.Media;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoPlayback.Authoring.Tests.Live;

/// <summary>
/// The frame-fed live writer in all three flavours - what it writes, how it reads back, and what it refuses -
/// with no video-processing engine anywhere in the picture.
/// </summary>
public class LiveAuthoringWriterTests
{
    #region Mode1 - the WebM profile

    [Fact]
    public void A_webm_profile_recording_is_av1_and_opus_in_webm_and_passes_the_profile()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-mode1");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.WebMProfile, "clip.webm");
        request.Title = "Live clip";
        request.Audio.Language = "en";

        //Act
        LiveAuthoringResult result;
        using (LiveAuthoringWriter writer = new LiveAuthoringWriter(request))
        {
            LiveTestMedia.Record(writer, 20);
            result = writer.Finish();
        }

        using MatroskaReader reader = new MatroskaReader(new FileMediaSource(result.OutputPath));
        Dictionary<int, int> packets = LiveTestMedia.CountPackets(reader);

        //Assert
        result.Recovered.Should().BeFalse();
        result.PassesProfile.Should().BeTrue();
        result.Authoring.Flavour.Should().Be(VideoAuthoringFlavour.WebMProfile);
        result.Authoring.MatroskaMux.Should().NotBeNull();
        result.Authoring.Commands.Count.Should().Be(3);
        result.Authoring.Commands[0].Arguments.Should().StartWith(
            "av1 i420 8-bit size 128x72 realtime cq-level 50 cpu-used 9 keyint 5 <- live frames -> ");
        result.Authoring.Commands[1].Arguments.Should().StartWith("opus 96 kbit/s 48000 Hz 2 channel(s)");
        result.Authoring.Commands[2].Arguments.Should().StartWith("mux webm cues-to-front 0 caption track(s) no chapters");
        result.Status.FramesWritten.Should().Be(20);
        result.Status.AudioFramesWritten.Should().Be(20 * 4800);
        result.Status.RecordedDuration.Should().Be(TimeSpan.FromSeconds(2));

        reader.DocType.Should().Be("webm");
        reader.Title.Should().Be("Live clip");
        MediaTrackInfo video = reader.Tracks[0];
        video.CodecId.Should().Be(VideoCodecIds.Av1);
        video.Width.Should().Be(128);
        video.Height.Should().Be(72);
        video.DefaultDuration.Should().Be(TimeSpan.FromMilliseconds(100));
        MediaTrackInfo audio = reader.Tracks[1];
        audio.CodecId.Should().Be(VideoCodecIds.Opus);
        audio.Channels.Should().Be(2);
        audio.Language.Should().Be("en");
        packets[video.Id].Should().Be(20);
        packets[audio.Id].Should().BeGreaterThan(90);

        AssertNoRecordingLeft(work, "clip");
    }

    [Fact]
    public void A_webm_profile_recording_without_sound_has_no_audio_track()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-mode1-silent");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.WebMProfile, "clip.webm");
        request.Audio.Include = false;

        //Act
        LiveAuthoringResult result;
        using (LiveAuthoringWriter writer = new LiveAuthoringWriter(request))
        {
            LiveTestMedia.Record(writer, 6);
            result = writer.Finish();
        }

        using MatroskaReader reader = new MatroskaReader(new FileMediaSource(result.OutputPath));

        //Assert
        result.PassesProfile.Should().BeTrue();
        result.Authoring.Commands.Count.Should().Be(2);
        result.Authoring.Commands[1].Arguments.Should().StartWith("mux webm");
        reader.Tracks.Count.Should().Be(1);
        reader.Tracks[0].Kind.Should().Be(MediaTrackKind.Video);
    }

    [Fact]
    public void A_matroska_document_takes_vorbis_through_an_ogg_intermediate()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-mode1-mkv");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.WebMProfile, "clip.mkv");
        request.Container = AuthoringContainerFormat.Matroska;
        request.Audio.Codec = AuthoringAudioCodec.LibVorbis;

        //Act
        LiveAuthoringResult result;
        using (LiveAuthoringWriter writer = new LiveAuthoringWriter(request))
        {
            LiveTestMedia.Record(writer, 10);
            result = writer.Finish();
        }

        using MatroskaReader reader = new MatroskaReader(new FileMediaSource(result.OutputPath));

        //Assert
        result.PassesProfile.Should().BeTrue();
        result.Authoring.Commands[1].Arguments.Should().StartWith("vorbis 96 kbit/s 48000 Hz 2 channel(s) <- live audio -> ");
        reader.DocType.Should().Be("matroska");
        reader.Tracks[1].CodecId.Should().Be(VideoCodecIds.Vorbis);
    }

    [Fact]
    public void Opus_at_another_rate_is_resampled_and_says_so()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-mode1-44k");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.WebMProfile, "clip.webm");
        request.Audio.SampleRateHz = 44100;
        request.Audio.Channels = 1;

        //Act
        LiveAuthoringResult result;
        using (LiveAuthoringWriter writer = new LiveAuthoringWriter(request))
        {
            LiveTestMedia.Record(writer, 10);
            result = writer.Finish();
        }

        //Assert
        result.PassesProfile.Should().BeTrue();
        string.Join("\n", result.Notes).Should().Contain("the sound arrives at 44100 Hz and Opus codes at 48000 Hz");
        result.Status.AudioDuration.Should().Be(TimeSpan.FromSeconds(1));
    }

    #endregion

    #region Mode2 - the bespoke flavour

    [Fact]
    public void A_bespoke_recording_is_av1_and_vorbis_with_its_captions_and_chapters()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-mode2");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "clip.cbv");
        request.ChaptersPath = SyntheticSource.WriteMultilingualChapters(work.File("chapters.ffmeta"));
        request.Captions.Add(new AuthoringCaptionInput(
            SyntheticSource.WriteCaptions(work.File("en.vtt"), "Hello there"), "en", "English", CaptionTrackFlags.Default));
        request.Video.TrackName = "Camera";

        //Act
        LiveAuthoringResult result;
        using (LiveAuthoringWriter writer = new LiveAuthoringWriter(request))
        {
            LiveTestMedia.Record(writer, 20);
            result = writer.Finish();
        }

        List<ShapedFrames.Snapshot> frames = MasterFrameDecoder.Decode(result.OutputPath, out List<ShapedFrames.Snapshot> alpha);
        using CbvReader reader = new CbvReader(new FileMediaSource(result.OutputPath));

        //Assert
        result.PassesProfile.Should().BeTrue();
        result.Authoring.Mux.Should().NotBeNull();
        result.Authoring.Commands.Count.Should().Be(2);
        result.Authoring.Commands[1].Arguments.Should().StartWith("vorbis 96 kbit/s 48000 Hz 2 channel(s) <- live audio -> ");
        reader.Version.Should().NotBe(CbvFormat.MasterVersion);
        reader.Tracks[0].DefaultDuration.Should().Be(TimeSpan.FromMilliseconds(100));
        reader.Tracks[0].Name.Should().Be("Camera");
        reader.Tracks[1].CodecId.Should().Be(VideoCodecIds.Vorbis);
        reader.CaptionTracks.Count.Should().Be(1);
        reader.Chapters.Count.Should().Be(2);
        reader.Chapters[0].Titles["de"].Should().Be("Anfang");
        frames.Count.Should().Be(20);
        alpha.Should().BeNull();
        AssertNoRecordingLeft(work, "clip");
    }

    [Fact]
    public void A_bespoke_recording_without_sound_has_only_the_picture()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-mode2-silent");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "clip.cbv");
        request.Audio.Include = false;

        //Act
        LiveAuthoringResult result;
        using (LiveAuthoringWriter writer = new LiveAuthoringWriter(request))
        {
            LiveTestMedia.Record(writer, 6);
            result = writer.Finish();
        }

        using CbvReader reader = new CbvReader(new FileMediaSource(result.OutputPath));

        //Assert
        result.PassesProfile.Should().BeTrue();
        result.Authoring.Commands.Count.Should().Be(1);
        reader.Tracks.Count.Should().Be(1);
    }

    #endregion

    #region Mode3 - the master flavour

    [Fact]
    public void A_master_from_frames_without_alpha_follows_the_alpha_less_rules_with_flac_sound()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-mode3");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Master, "clip.cbvmaster");

        //Act
        LiveAuthoringResult result;
        using (LiveAuthoringWriter writer = new LiveAuthoringWriter(request))
        {
            LiveTestMedia.Record(writer, 12);
            result = writer.Finish();
        }

        List<ShapedFrames.Snapshot> frames = MasterFrameDecoder.Decode(result.OutputPath, out List<ShapedFrames.Snapshot> alpha);
        using CbvReader reader = new CbvReader(new FileMediaSource(result.OutputPath));

        //Assert
        result.PassesProfile.Should().BeTrue();
        result.Authoring.Mux.FormatVersion.Should().Be(CbvFormat.MasterVersion);
        result.Authoring.Commands.Count.Should().Be(2);
        result.Authoring.Commands[1].Arguments.Should().StartWith("flac 16-bit 48000 Hz 2 channel(s) compression-level 5 <- live audio -> ");
        string.Join("\n", result.Notes).Should().Contain(
            "the frames written (the first one carried no alpha plane) has no alpha channel, so no alpha plane was written");
        reader.AlphaPlaneTrack.Should().BeNull();
        reader.Tracks[1].CodecId.Should().Be(VideoCodecIds.Flac);
        reader.IsSilent.Should().BeFalse();
        frames.Count.Should().Be(12);
        alpha.Should().BeNull();
    }

    [Fact]
    public void A_silent_master_carries_the_silent_flag_and_no_audio_track()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-mode3-silent");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Master, "clip.cbvmaster");
        request.Audio.Silent = true;

        //Act
        LiveAuthoringResult result;
        using (LiveAuthoringWriter writer = new LiveAuthoringWriter(request))
        {
            LiveTestMedia.Record(writer, 6);
            result = writer.Finish();
        }

        using CbvReader reader = new CbvReader(new FileMediaSource(result.OutputPath));

        //Assert
        result.PassesProfile.Should().BeTrue();
        result.Authoring.Commands[1].Arguments.Should().StartWith("silent");
        reader.IsSilent.Should().BeTrue();
        reader.Tracks.Count.Should().Be(1);
    }

    [Fact]
    public void A_master_takes_its_alpha_plane_from_the_frames_in_lock_step()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-mode3-alpha");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Master, "clip.cbvmaster");
        request.Video.AlphaConstantRateFactor = 10;

        //Act
        LiveAuthoringResult result;
        using (LiveAuthoringWriter writer = new LiveAuthoringWriter(request))
        {
            LiveTestMedia.Record(writer, 12, alpha: true);
            result = writer.Finish();
        }

        List<ShapedFrames.Snapshot> frames = MasterFrameDecoder.Decode(result.OutputPath, out List<ShapedFrames.Snapshot> alpha);
        using CbvReader reader = new CbvReader(new FileMediaSource(result.OutputPath));

        //Assert
        result.PassesProfile.Should().BeTrue();
        result.Authoring.Commands.Count.Should().Be(3);
        result.Authoring.Commands[0].Arguments.Should().Contain(" fill-transparent-pixels <- live frames");
        result.Authoring.Commands[1].Label.Should().Be("alpha pass");
        result.Authoring.Commands[1].Arguments.Should().Contain("<- live frames -> ");
        reader.AlphaPlaneTrack.Should().NotBeNull();
        frames.Count.Should().Be(12);
        alpha.Count.Should().Be(12);
        int middle = (36 * 128) + 64;
        int corner = 0;
        alpha[5].Y[middle].Should().BeGreaterThan(240);
        alpha[5].Y[corner].Should().BeLessThan(15);
    }

    [Fact]
    public void With_a_look_ahead_the_alpha_planes_wait_for_the_pictures_key_frames_and_stay_in_lock_step()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-mode3-lookahead");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Master, "clip.cbvmaster");
        request.Video.Usage = Av1EncoderUsage.GoodQuality;
        request.Video.CpuUsed = 8;

        //Act
        LiveAuthoringResult result;
        using (LiveAuthoringWriter writer = new LiveAuthoringWriter(request))
        {
            LiveTestMedia.Record(writer, 14, alpha: true);
            result = writer.Finish();
        }

        List<ShapedFrames.Snapshot> frames = MasterFrameDecoder.Decode(result.OutputPath, out List<ShapedFrames.Snapshot> alpha);

        //Assert
        result.PassesProfile.Should().BeTrue();
        result.Authoring.Commands[0].Arguments.Should().Contain(" good-quality cq-level 50 cpu-used 8 ");
        frames.Count.Should().Be(14);
        alpha.Count.Should().Be(14);
    }

    [Fact]
    public void A_ten_bit_master_takes_ten_bit_frames_with_alpha_as_they_are()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-mode3-10bit-native");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Master, "clip.cbvmaster");
        request.Video.BitDepth = 10;

        //Act
        LiveAuthoringResult result;
        using (LiveAuthoringWriter writer = new LiveAuthoringWriter(request))
        {
            LiveTestMedia.Record(writer, 6, alpha: true, depth: 10);
            result = writer.Finish();
        }

        List<ShapedFrames.Snapshot> frames = MasterFrameDecoder.Decode(result.OutputPath, out List<ShapedFrames.Snapshot> alpha);

        //Assert
        result.PassesProfile.Should().BeTrue();
        string.Join("\n", result.Notes).Should().NotContain("WIDENED");
        frames[0].BitDepth.Should().Be(10);
        alpha.Count.Should().Be(6);
        alpha[2].Y[(36 * 128) + 64].Should().BeGreaterThan(1000);
    }

    [Fact]
    public void Include_on_frames_without_alpha_writes_a_fully_opaque_plane()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-mode3-opaque");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Master, "clip.cbvmaster");
        request.Video.Alpha = AuthoringAlphaMode.Include;

        //Act
        LiveAuthoringResult result;
        using (LiveAuthoringWriter writer = new LiveAuthoringWriter(request))
        {
            LiveTestMedia.Record(writer, 8);
            result = writer.Finish();
        }

        MasterFrameDecoder.Decode(result.OutputPath, out List<ShapedFrames.Snapshot> alpha);

        //Assert
        result.PassesProfile.Should().BeTrue();
        result.Authoring.Commands[1].Arguments.Should().Contain("<- fully-opaque-plane -> ");
        alpha.Count.Should().Be(8);
        alpha.SelectMany(frame => frame.Y).Min().Should().BeGreaterThan(250);
    }

    [Fact]
    public void Exclude_writes_no_alpha_plane_even_when_the_frames_carry_one()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-mode3-exclude");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Master, "clip.cbvmaster");
        request.Video.Alpha = AuthoringAlphaMode.Exclude;

        //Act
        LiveAuthoringResult result;
        using (LiveAuthoringWriter writer = new LiveAuthoringWriter(request))
        {
            LiveTestMedia.Record(writer, 6, alpha: true);
            result = writer.Finish();
        }

        using CbvReader reader = new CbvReader(new FileMediaSource(result.OutputPath));

        //Assert
        result.Authoring.Commands[0].Arguments.Should().NotContain("fill-transparent-pixels");
        reader.AlphaPlaneTrack.Should().BeNull();
    }

    [Fact]
    public void A_ten_bit_master_from_eight_bit_frames_is_widened_and_says_so()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-mode3-10bit");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Master, "clip.cbvmaster");
        request.Video.BitDepth = 10;
        request.Audio.FlacBitDepth = 24;

        //Act
        LiveAuthoringResult result;
        using (LiveAuthoringWriter writer = new LiveAuthoringWriter(request))
        {
            LiveTestMedia.Record(writer, 6);
            result = writer.Finish();
        }

        using CbvReader reader = new CbvReader(new FileMediaSource(result.OutputPath));

        //Assert
        result.PassesProfile.Should().BeTrue();
        result.Authoring.Commands[0].Arguments.Should().StartWith("av1 i420 10-bit");
        string.Join("\n", result.Notes).Should().Contain("WIDENED to 10 bits for this master here");
        reader.Tracks[0].BitDepth.Should().Be(10);
    }

    [Fact]
    public void An_odd_frame_size_is_cropped_to_even_and_says_so()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-odd");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "clip.cbv", 129, 73);

        //Act
        LiveAuthoringResult result;
        using (LiveAuthoringWriter writer = new LiveAuthoringWriter(request))
        {
            LiveTestMedia.Record(writer, 6);
            result = writer.Finish();
        }

        using CbvReader reader = new CbvReader(new FileMediaSource(result.OutputPath));

        //Assert
        result.Authoring.Commands[0].Arguments.Should().Contain("size 128x72 cropped-from 129x73");
        string.Join("\n", result.Notes).Should().Contain(
            "the last column and the last row were cropped away (not resampled) and it was encoded at 128x72. Hand "
            + "the writer frames of even size to keep every pixel.");
        reader.Tracks[0].Width.Should().Be(128);
        reader.Tracks[0].Height.Should().Be(72);
    }

    #endregion

    #region No engine

    [Fact]
    public void The_live_writer_needs_no_registered_engine_in_any_flavour()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-no-engine");
        using NothingRegisteredScope nothing = NothingRegisteredScope.Begin();
        VideoAuthoringRequest fileFed = new VideoAuthoringRequest { SourcePath = "/nowhere/source.mov", OutputPath = work.File("x.webm") };
        List<LiveAuthoringResult> results = new List<LiveAuthoringResult>();

        //Act
        Action fileFedDryRun = () => CbvAuthor.RenderCommands(fileFed);
        foreach ((VideoAuthoringFlavour flavour, string name) in new[]
        {
            (VideoAuthoringFlavour.WebMProfile, "a.webm"),
            (VideoAuthoringFlavour.Bespoke, "b.cbv"),
            (VideoAuthoringFlavour.Master, "c.cbvmaster"),
        })
        {
            using LiveAuthoringWriter writer = new LiveAuthoringWriter(LiveTestMedia.Request(work, flavour, name));
            LiveTestMedia.Record(writer, 4);
            results.Add(writer.Finish());
        }

        //Assert
        fileFedDryRun.Should().Throw<VideoAuthoringException>().WithMessage("*none is registered*");
        results.Count.Should().Be(3);
        foreach (LiveAuthoringResult result in results) result.PassesProfile.Should().BeTrue();
    }

    #endregion

    #region Refusals

    [Fact]
    public void Opus_in_a_bespoke_file_is_refused_by_the_flavour_rule()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-refuse-opus");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "clip.cbv");
        request.Audio.Codec = AuthoringAudioCodec.LibOpus;

        //Act
        Action create = () => new LiveAuthoringWriter(request).Dispose();

        //Assert
        create.Should().Throw<VideoAuthoringException>().WithMessage("*Opus audio in a bespoke '.cbv' file*");
        Directory.GetFiles(work.Path).Should().BeEmpty();
    }

    [Theory]
    [InlineData(VideoAuthoringFlavour.WebMProfile, AuthoringAudioCodec.Flac, "*FLAC audio in a WebM-profile (Mode1) file*")]
    [InlineData(VideoAuthoringFlavour.Master, AuthoringAudioCodec.LibVorbis, "*libvorbis audio in a master*")]
    [InlineData(VideoAuthoringFlavour.WebMProfile, AuthoringAudioCodec.LibVorbis, "*Vorbis audio in a WebM-profile (Mode1) file encoded in process*")]
    public void Sound_a_flavour_does_not_carry_is_refused(
        VideoAuthoringFlavour flavour,
        AuthoringAudioCodec codec,
        string message)
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-refuse-sound");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, flavour, "clip.x");
        request.Audio.Codec = codec;

        //Act
        Action create = () => new LiveAuthoringWriter(request).Dispose();

        //Assert
        create.Should().Throw<VideoAuthoringException>().WithMessage(message);
    }

    [Fact]
    public void The_other_flavour_rules_are_the_file_fed_ones()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-refuse-rules");
        LiveAuthoringRequest silent = LiveTestMedia.Request(work, VideoAuthoringFlavour.WebMProfile, "a.webm");
        silent.Audio.Silent = true;
        LiveAuthoringRequest deep = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "b.cbv");
        deep.Video.BitDepth = 10;
        LiveAuthoringRequest surround = LiveTestMedia.Request(work, VideoAuthoringFlavour.WebMProfile, "c.webm");
        surround.Audio.Channels = 6;
        LiveAuthoringRequest band = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "d.cbv");
        band.Audio.BitrateKilobitsPerSecond = 20;
        LiveAuthoringRequest srt = LiveTestMedia.Request(work, VideoAuthoringFlavour.WebMProfile, "e.webm");
        srt.Captions.Add(new AuthoringCaptionInput(work.File("en.srt"), "en"));
        LiveAuthoringRequest language = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "f.cbv");
        language.Audio.Language = "en_GB";

        //Act / Assert
        ((Action)(() => new LiveAuthoringWriter(silent).Dispose())).Should().Throw<VideoAuthoringException>()
            .WithMessage("Audio.Silent is a master-file flag*");
        ((Action)(() => new LiveAuthoringWriter(deep).Dispose())).Should().Throw<VideoAuthoringException>()
            .WithMessage("Video.BitDepth = 10 is a master-file setting*");
        ((Action)(() => new LiveAuthoringWriter(surround).Dispose())).Should().Throw<VideoAuthoringException>()
            .WithMessage("*mono and stereo only*");
        ((Action)(() => new LiveAuthoringWriter(band).Dispose())).Should().Throw<VideoAuthoringException>()
            .WithMessage("*will not open below 45 kbit/s*");
        ((Action)(() => new LiveAuthoringWriter(srt).Dispose())).Should().Throw<VideoAuthoringException>()
            .WithMessage("*is not a '.vtt' file*");
        ((Action)(() => new LiveAuthoringWriter(language).Dispose())).Should().Throw<VideoAuthoringException>()
            .WithMessage("*'en_GB' is not a well-formed BCP 47 language tag*");
    }

    [Fact]
    public void A_request_without_a_size_a_rate_or_an_output_is_refused()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-refuse-shape");
        LiveAuthoringRequest noSize = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "a.cbv", 0, 0);
        LiveAuthoringRequest tiny = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "b.cbv", 1, 72);
        LiveAuthoringRequest noRate = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "c.cbv");
        noRate.FrameRate = default;
        LiveAuthoringRequest rgb = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "d.cbv");
        rgb.ColorMatrix = VideoColorMatrix.Rgb;
        LiveAuthoringRequest noOutput = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "e.cbv");
        noOutput.OutputPath = " ";

        //Act / Assert
        ((Action)(() => new LiveAuthoringWriter(noSize).Dispose())).Should().Throw<VideoAuthoringException>()
            .WithMessage("The request states no frame size*");
        ((Action)(() => new LiveAuthoringWriter(tiny).Dispose())).Should().Throw<VideoAuthoringException>()
            .WithMessage("*one pixel wide or high*");
        ((Action)(() => new LiveAuthoringWriter(noRate).Dispose())).Should().Throw<VideoAuthoringException>()
            .WithMessage("The request states no frame rate*");
        ((Action)(() => new LiveAuthoringWriter(rgb).Dispose())).Should().Throw<VideoAuthoringException>()
            .WithMessage("*RGB (identity) colour matrix*");
        ((Action)(() => new LiveAuthoringWriter(noOutput).Dispose())).Should().Throw<VideoAuthoringException>()
            .WithMessage("The request states no output path to write to.");
        ((Action)(() => new LiveAuthoringWriter(null))).Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Frames_and_samples_that_do_not_match_the_request_are_refused_and_the_recording_goes_on()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-refuse-input");
        using LiveAuthoringWriter writer = new LiveAuthoringWriter(
            LiveTestMedia.Request(work, VideoAuthoringFlavour.WebMProfile, "clip.webm"));

        //Act
        Action wrongSize = () => writer.WriteFrame(LiveTestMedia.Frame(64, 36, 0));
        Action wrongDepth = () => writer.WriteFrame(LiveTestMedia.Frame(128, 72, 0, depth: 10));
        Action gray = () => writer.WriteFrame(VideoFrameData.CreateGray(
            128, 72, VideoPlane.FromArray(new byte[128 * 72], 128, 72), TimeSpan.Zero, 0, default, 8));
        Action oddSamples = () => writer.WriteAudio(new float[3]);
        Action finishEmpty = () => writer.Finish();

        //Assert
        wrongSize.Should().Throw<ArgumentException>().WithMessage("The frame is 64x36 and the request states 128x72*");
        wrongDepth.Should().Throw<ArgumentException>().WithMessage("The frame is 10-bit*");
        gray.Should().Throw<ArgumentException>().WithMessage("The live writer takes I420*");
        oddSamples.Should().Throw<ArgumentException>().WithMessage("*multiple of that*");
        finishEmpty.Should().Throw<InvalidOperationException>().WithMessage("No frame was written.");

        LiveTestMedia.Record(writer, 3);
        writer.Finish().PassesProfile.Should().BeTrue();
    }

    [Fact]
    public void Sound_is_refused_when_the_request_has_none_and_required_when_it_has_some()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-refuse-audio");
        LiveAuthoringRequest silentRequest = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "a.cbv");
        silentRequest.Audio.Include = false;
        using LiveAuthoringWriter silent = new LiveAuthoringWriter(silentRequest);
        using LiveAuthoringWriter sounding = new LiveAuthoringWriter(
            LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "b.cbv"));

        //Act
        Action write = () => silent.WriteAudio(new float[2]);
        sounding.WriteFrame(LiveTestMedia.Frame(128, 72, 0));
        Action finish = () => sounding.Finish();

        //Assert
        write.Should().Throw<InvalidOperationException>().WithMessage("The request has no sound - Audio.Include is false*");
        finish.Should().Throw<InvalidOperationException>().WithMessage("No sound was written*");
        sounding.WriteAudio(LiveTestMedia.Tone(4800, 2, 0));
        sounding.Finish().PassesProfile.Should().BeTrue();
    }

    #endregion

    #region Lifecycle

    [Fact]
    public void Disposing_without_finishing_abandons_the_recording_and_deletes_its_files()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-abandon");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Master, "clip.cbvmaster");
        LiveAuthoringWriter writer = new LiveAuthoringWriter(request);
        LiveTestMedia.Record(writer, 4, alpha: true);
        bool recordingWhileRunning = File.Exists(writer.RecordingPath);
        int filesWhileRunning = Directory.GetFiles(work.Path, "clip.live*").Length;

        //Act
        writer.Dispose();
        writer.Dispose();
        Action afterDispose = () => writer.WriteFrame(LiveTestMedia.Frame(128, 72, 4));

        //Assert
        recordingWhileRunning.Should().BeTrue();
        filesWhileRunning.Should().Be(4);
        Directory.GetFiles(work.Path).Should().BeEmpty();
        afterDispose.Should().Throw<ObjectDisposedException>();
    }

    [Fact]
    public void Finish_twice_returns_the_same_result_and_nothing_more_goes_in()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-finish-twice");
        using LiveAuthoringWriter writer = new LiveAuthoringWriter(
            LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "clip.cbv"));
        LiveTestMedia.Record(writer, 3);

        //Act
        LiveAuthoringResult first = writer.Finish();
        LiveAuthoringResult second = writer.Finish();
        Action more = () => writer.WriteFrame(LiveTestMedia.Frame(128, 72, 3));

        //Assert
        second.Should().BeSameAs(first);
        more.Should().Throw<InvalidOperationException>().WithMessage("The recording has been finished*");
        File.Exists(first.OutputPath).Should().BeTrue();
    }

    [Fact]
    public void The_writer_keeps_its_own_copy_of_the_request()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-copy");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "clip.cbv");
        using LiveAuthoringWriter writer = new LiveAuthoringWriter(request);

        //Act
        request.Width = 64;
        request.Video.ConstantRateFactor = 10;

        //Assert
        writer.Request.Should().NotBeSameAs(request);
        writer.Request.Width.Should().Be(128);
        writer.Request.Video.ConstantRateFactor.Should().Be(50);
    }

    [Fact]
    public void The_intermediates_go_beside_the_output_unless_a_temporary_folder_is_named()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-folder");
        LiveAuthoringRequest beside = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "clip.cbv");
        LiveAuthoringRequest elsewhere = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "clip.cbv");
        elsewhere.TemporaryFolder = work.File("scratch");

        //Act
        string besidePath = LiveAuthoringWriter.RecordingPathFor(beside);
        string elsewherePath = LiveAuthoringWriter.RecordingPathFor(elsewhere);

        //Assert
        besidePath.Should().Be(work.File("clip.live-recording"));
        elsewherePath.Should().Be(Path.Combine(work.File("scratch"), "clip.live-recording"));
    }

    #endregion

    private static void AssertNoRecordingLeft(WorkFolder work, string stem)
    {
        Directory.GetFiles(work.Path, stem + ".live*").Should().BeEmpty();
    }
}
