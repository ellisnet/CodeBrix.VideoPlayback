using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CodeBrix.VideoPlayback.Authoring.Captions;
using CodeBrix.VideoPlayback.Authoring.Encoding;
using CodeBrix.VideoPlayback.Authoring.Live;
using CodeBrix.VideoPlayback.Containers;
using CodeBrix.VideoPlayback.Containers.Cbv;
using CodeBrix.VideoPlayback.Containers.Matroska;
using CodeBrix.VideoPlayback.Decoding;
using CodeBrix.VideoPlayback.Sources;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoPlayback.Authoring.Tests.Live;

/// <summary>
/// <see cref="LiveAuthoringWriter.Recover" />: a file completed from what a live recording leaves on disk when the
/// process dies - every whole frame and packet kept, a partly written tail cut off - in all three flavours, and
/// after a failure that kept the recording.
/// </summary>
/// <remarks>
/// A crash is simulated by copying the recording's files while it runs (<see cref="LiveTestMedia.SnapshotAsIfCrashed" />
/// - the bytes on disk at that moment), then damaging the copies' tails the way an interrupted write does.
/// </remarks>
public class LiveRecoveryTests
{
    [Fact]
    public void A_webm_profile_recording_is_recovered_from_its_ivf_and_its_opus_journal()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-recover-mode1");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.WebMProfile, "clip.webm");
        string recording = Crash(request, work, 20, false, out string crashed);
        LiveTestMedia.CutTail(Path.Combine(crashed, "clip.live.video.ivf"), 7);
        LiveTestMedia.AppendGarbage(Path.Combine(crashed, "clip.live.audio.packets"), 13);

        //Act
        LiveAuthoringResult result = LiveAuthoringWriter.Recover(recording);
        using MatroskaReader reader = new MatroskaReader(new FileMediaSource(result.OutputPath));
        Dictionary<int, int> packets = LiveTestMedia.CountPackets(reader);

        //Assert
        result.Recovered.Should().BeTrue();
        result.PassesProfile.Should().BeTrue();
        result.Status.FramesWritten.Should().Be(19);
        result.Status.ProcessingTime.Should().Be(TimeSpan.Zero);
        string notes = string.Join("\n", result.Notes);
        notes.Should().Contain("this file was RECOVERED from the unfinished live recording");
        notes.Should().Contain("19 whole frame(s) (00:00:01.9000000) of picture");
        notes.Should().Contain("byte(s) of partly written tail were cut off");
        packets[reader.Tracks[0].Id].Should().Be(19);
        reader.Tracks[1].CodecId.Should().Be(VideoCodecIds.Opus);
        packets[reader.Tracks[1].Id].Should().BeGreaterThan(80);
        Directory.GetFiles(crashed).Should().BeEmpty();
    }

    [Fact]
    public void A_bespoke_recording_is_recovered_from_its_ivf_and_its_ogg_file()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-recover-mode2");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "clip.cbv");
        request.Captions.Add(new AuthoringCaptionInput(SyntheticSource.WriteCaptions(work.File("en.vtt"), "Hi"), "en"));
        request.Audio.BitrateKilobitsPerSecond = 192;
        string recording = Crash(request, work, 20, false, out string crashed, noisy: true);
        long whole = new FileInfo(Path.Combine(crashed, "clip.live.audio.ogg")).Length;
        LiveTestMedia.CutTail(Path.Combine(crashed, "clip.live.audio.ogg"), 10);

        //Act
        LiveAuthoringResult result = LiveAuthoringWriter.Recover(recording);
        List<ShapedFrames.Snapshot> frames = MasterFrameDecoder.Decode(result.OutputPath, out _);
        using CbvReader reader = new CbvReader(new FileMediaSource(result.OutputPath));

        //Assert
        result.Recovered.Should().BeTrue();
        result.PassesProfile.Should().BeTrue();
        frames.Count.Should().Be(20);
        reader.Tracks.Single(track => track.Kind == MediaTrackKind.Audio).CodecId.Should().Be(VideoCodecIds.Vorbis);
        reader.CaptionTracks.Count.Should().Be(1);
        whole.Should().BeGreaterThan(20_000);
        result.Status.AudioFramesWritten.Should().BeGreaterThan(48000);
        result.Status.AudioFramesWritten.Should().BeLessThan(2 * 48000);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(30)]
    public void A_crash_costs_quiet_vorbis_sound_no_more_than_about_half_a_second(int writes)
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-recover-quiet-vorbis");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "clip.cbv");
        string recording;

        //Act
        using (LiveAuthoringWriter writer = new LiveAuthoringWriter(request))
        {
            for (int i = 0; i < 30; i++) writer.WriteFrame(LiveTestMedia.Frame(request.Width, request.Height, i));
            int frames = 3 * LiveTestMedia.SampleRate / writes;
            for (int i = 0; i < writes; i++) writer.WriteAudio(new float[frames * request.Audio.Channels]);
            recording = LiveTestMedia.SnapshotAsIfCrashed(writer, work.File("crashed"));
        }

        LiveAuthoringResult result = LiveAuthoringWriter.Recover(recording);

        //Assert
        result.Status.AudioFramesWritten.Should().BeGreaterThan(3 * LiveTestMedia.SampleRate * 4 / 5);
        result.Status.AudioFramesWritten.Should().BeLessThanOrEqualTo(3 * LiveTestMedia.SampleRate);
    }

    [Fact]
    public void A_master_with_alpha_is_recovered_with_both_planes_cut_to_the_frames_they_both_hold()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-recover-mode3-alpha");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Master, "clip.cbvmaster");
        string recording = Crash(request, work, 12, true, out string crashed);
        LiveTestMedia.CutTail(Path.Combine(crashed, "clip.live.alpha.ivf"), 3);

        //Act
        LiveAuthoringResult result = LiveAuthoringWriter.Recover(recording);
        List<ShapedFrames.Snapshot> frames = MasterFrameDecoder.Decode(result.OutputPath, out List<ShapedFrames.Snapshot> alpha);
        using CbvReader reader = new CbvReader(new FileMediaSource(result.OutputPath));

        //Assert
        result.PassesProfile.Should().BeTrue();
        frames.Count.Should().Be(11);
        alpha.Count.Should().Be(11);
        reader.Tracks.Any(track => track.CodecId == VideoCodecIds.Flac).Should().BeTrue();
        string.Join("\n", result.Notes).Should().Contain("of picture and of alpha plane");
        result.Authoring.Commands[0].Arguments.Should().Contain("fill-transparent-pixels");
    }

    [Fact]
    public void A_master_whose_opaque_plane_was_still_to_come_gets_it_made_on_recovery()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-recover-mode3-opaque");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Master, "clip.cbvmaster");
        request.Video.Alpha = AuthoringAlphaMode.Include;
        request.Audio.Silent = true;
        string recording = Crash(request, work, 8, false, out string crashed);

        //Act
        LiveAuthoringResult result = LiveAuthoringWriter.Recover(recording);
        MasterFrameDecoder.Decode(result.OutputPath, out List<ShapedFrames.Snapshot> alpha);
        using CbvReader reader = new CbvReader(new FileMediaSource(result.OutputPath));

        //Assert
        result.PassesProfile.Should().BeTrue();
        reader.IsSilent.Should().BeTrue();
        alpha.Count.Should().Be(8);
        alpha.SelectMany(frame => frame.Y).Min().Should().BeGreaterThan(250);
        result.Authoring.Commands[1].Arguments.Should().Contain("fully-opaque-plane");
    }

    [Fact]
    public void A_flac_journal_cut_mid_packet_still_gives_a_stream_header_with_the_right_totals()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-recover-flac");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Master, "clip.cbvmaster");
        string recording = Crash(request, work, 10, false, out string crashed);
        LiveTestMedia.CutTail(Path.Combine(crashed, "clip.live.audio.packets"), 100);

        //Act
        LiveAuthoringResult result = LiveAuthoringWriter.Recover(recording);
        using CbvReader reader = new CbvReader(new FileMediaSource(result.OutputPath));
        MediaTrackInfo flac = reader.Tracks.First(track => track.CodecId == VideoCodecIds.Flac);

        //Assert
        result.PassesProfile.Should().BeTrue();
        flac.SampleRate.Should().Be(48000);
        result.Status.AudioFramesWritten.Should().BeGreaterThan(0);
        result.Status.AudioFramesWritten.Should().BeLessThan(10 * 4800);
        (result.Status.AudioFramesWritten % 4096).Should().Be(0);
    }

    [Fact]
    public void A_sound_intermediate_with_no_whole_packet_gives_a_file_without_sound()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-recover-no-sound");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "clip.cbv");
        string recording = Crash(request, work, 6, false, out string crashed);
        File.WriteAllBytes(Path.Combine(crashed, "clip.live.audio.ogg"), new byte[] { 1, 2, 3 });

        //Act
        LiveAuthoringResult result = LiveAuthoringWriter.Recover(recording);
        using CbvReader reader = new CbvReader(new FileMediaSource(result.OutputPath));

        //Assert
        result.PassesProfile.Should().BeTrue();
        reader.Tracks.Count.Should().Be(1);
        string.Join("\n", result.Notes).Should().Contain("written WITHOUT sound");
    }

    [Fact]
    public void A_recording_with_no_whole_frame_cannot_be_recovered_and_says_so()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-recover-nothing");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.WebMProfile, "clip.webm");
        string recording = Crash(request, work, 0, false, out _);

        //Act
        Action recover = () => LiveAuthoringWriter.Recover(recording);
        Action nowhere = () => LiveAuthoringWriter.Recover(work.File("missing.live-recording"));
        Action notOne = () => LiveAuthoringWriter.Recover(SyntheticSource.WriteCaptions(work.File("x.vtt"), "x"));

        //Assert
        recover.Should().Throw<VideoAuthoringException>().WithMessage("*holds no whole frame of picture*");
        nowhere.Should().Throw<VideoAuthoringException>().WithMessage("There is no live recording at*");
        notOne.Should().Throw<VideoAuthoringException>().WithMessage("*is not a live recording file*");
    }

    [Fact]
    public void A_failed_finish_keeps_the_recording_and_recover_completes_it_once_the_cause_is_fixed()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-recover-failed-finish");
        string captions = SyntheticSource.WriteCaptions(work.File("en.vtt"), "Hello");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "clip.cbv");
        request.Captions.Add(new AuthoringCaptionInput(captions, "en"));
        LiveAuthoringWriter writer = new LiveAuthoringWriter(request);
        LiveTestMedia.Record(writer, 6);
        File.Delete(captions);

        //Act
        Action finish = () => writer.Finish();
        finish.Should().Throw<VideoAuthoringException>().WithMessage("*The recording so far was kept: complete it with LiveAuthoringWriter.Recover(*");
        Action again = () => writer.WriteFrame(LiveTestMedia.Frame(128, 72, 6));
        writer.Dispose();
        bool kept = File.Exists(writer.RecordingPath);
        SyntheticSource.WriteCaptions(captions, "Hello");
        LiveAuthoringResult result = LiveAuthoringWriter.Recover(writer.RecordingPath);

        //Assert
        again.Should().Throw<ObjectDisposedException>();
        kept.Should().BeTrue();
        result.PassesProfile.Should().BeTrue();
        result.Status.FramesWritten.Should().Be(6);
        File.Exists(writer.RecordingPath).Should().BeFalse();
    }

    [Fact]
    public void An_unfinished_recording_blocks_a_new_one_of_the_same_output_and_is_found_in_its_folder()
    {
        //Arrange
        using WorkFolder work = new WorkFolder("live-recover-blocks");
        LiveAuthoringRequest request = LiveTestMedia.Request(work, VideoAuthoringFlavour.Bespoke, "clip.cbv");
        using LiveAuthoringWriter first = new LiveAuthoringWriter(request);

        //Act
        Action second = () => new LiveAuthoringWriter(request).Dispose();
        IReadOnlyList<string> found = LiveAuthoringWriter.FindUnfinishedRecordings(work.Path);

        //Assert
        second.Should().Throw<VideoAuthoringException>().WithMessage("An unfinished live recording for*");
        found.Count.Should().Be(1);
        found[0].Should().Be(first.RecordingPath);
        LiveAuthoringWriter.FindUnfinishedRecordings(work.File("nowhere")).Should().BeEmpty();
    }

    // Records, copies the files as a crash would leave them, then abandons the real recording.
    private static string Crash(
        LiveAuthoringRequest request,
        WorkFolder work,
        int frames,
        bool alpha,
        out string crashed,
        bool noisy = false)
    {
        crashed = work.File("crashed");
        using LiveAuthoringWriter writer = new LiveAuthoringWriter(request);
        LiveTestMedia.Record(writer, frames, alpha, noisy: noisy);
        return LiveTestMedia.SnapshotAsIfCrashed(writer, crashed);
    }
}
