using System;
using System.Collections.Generic;
using System.Threading;
using CodeBrix.GraphicsCore.Skia;
using CodeBrix.GraphicsCore.WebGpu.Native;
using CodeBrix.VideoPlayback.Color.Luts;
using CodeBrix.VideoPlayback.Effects;
using CodeBrix.VideoPlayback.Frames;
using CodeBrix.VideoPlayback.GraphicsCore.Internal;
using CodeBrix.VideoPlayback.Presentation;
using CodeBrix.VideoPlayback.Rendering;
using SilverAssertions;
using Xunit;

namespace CodeBrix.VideoPlayback.GraphicsCore.Tests;

/// <summary>Checks composing on a thread of the presenter's own.</summary>
public class OffThreadTests
{
    private const int Size = 32;

    /// <summary>The ways a presenter can compose, as a test asks for them.</summary>
    public enum Mode
    {
        /// <summary>On a thread of the presenter's own.</summary>
        OffThread,

        /// <summary>On the host's recorder.</summary>
        HostRecorder,

        /// <summary>On the drawing thread, on a recorder of the presenter's own.</summary>
        OwnRecorder,

        /// <summary>With no graphics context at all.</summary>
        Processor,
    }

    [Fact]
    public void Every_frame_arrives_as_itself() => OnDevice(graphics =>
    {
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using View view = new View(graphics);
        for (int i = 0; i < 60; i++)
        {
            byte luma = i % 3 == 1 ? (byte)16 : (byte)235;
            using VideoFrame frame = Flat(pool, luma);
            view.Show(frame).Should().Be(luma == 235 ? (byte)255 : (byte)0, "frame " + i);
        }

        view.Presenter.GetStatistics().SurfaceAllocations.Should().BeLessThanOrEqualTo(3L);
        view.Presenter.ActiveRenderPath.Should().Be(VideoRenderBackend.Gpu);
    });

    [Fact]
    public void A_newer_frame_replaces_a_finished_picture_nobody_took() => OnDevice(graphics =>
    {
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        using VideoFrame black = Flat(pool, 16);
        view.Show(black);
        using AutoResetEvent finished = new AutoResetEvent(false);
        view.Presenter.Invalidated += (sender, args) => finished.Set();
        for (int i = 0; i < 3; i++)
        {
            view.Presenter.Present(i == 2 ? white : black);
            finished.WaitOne(5000).Should().BeTrue("picture " + i + " has to be finished although the last one was not taken");
        }

        view.Paint().Should().Be((byte)255);
    });

    [Fact]
    public void A_window_drawn_rarely_still_gets_the_newest_frame() => OnDevice(graphics =>
    {
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        using VideoFrame black = Flat(pool, 16);
        view.Show(black);
        for (int i = 0; i < 12; i++)
        {
            view.Presenter.Present(black);
            Thread.Sleep(10);
        }

        view.Presenter.Present(white);
        Thread.Sleep(50);
        view.Paint().Should().Be((byte)255);
    });

    [Fact]
    public void The_first_paint_shows_the_first_frame() => OnDevice(graphics =>
    {
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using VideoFrame white = Flat(pool, 235);
        for (int i = 0; i < 20; i++)
        {
            using View view = new View(graphics);
            view.Presenter.Present(white);
            view.Paint().Should().Be((byte)255, "paint 1 of view " + i);
        }
    });

    [Fact]
    public void A_picture_finished_before_a_seek_is_not_shown_after_it() => OnDevice(graphics =>
    {
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using VideoFramePresenter mailbox = new VideoFramePresenter();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        using VideoFrame black = Flat(pool, 16);
        view.Presenter.Attach(mailbox);
        view.Show(white);
        view.Finish(black);

        mailbox.Clear();
        view.Presenter.HasNewerFrame.Should().BeFalse("what waits is out of date");
        view.Paint().Should().Be((byte)255, "the black picture belongs to the old position");
        mailbox.Post(black);
        Thread.Sleep(150);
        view.Paint().Should().Be((byte)0, "one paint after the seek has to be enough");
        Consistent(mailbox);
    });

    [Fact]
    public void A_picture_of_the_last_video_is_not_shown_after_another_one_is_attached() => OnDevice(graphics =>
    {
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using VideoFramePresenter first = new VideoFramePresenter();
        using VideoFramePresenter second = new VideoFramePresenter();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        using VideoFrame black = Flat(pool, 16);
        view.Presenter.Attach(first);
        view.Show(white);
        view.Finish(black);

        view.Presenter.Attach(second);
        view.Paint().Should().Be((byte)255);
        view.Show(black).Should().Be((byte)0);
        Consistent(first);
        Consistent(second);
    });

    [Fact]
    public void Only_a_picture_that_reached_the_window_counts_as_presented() => OnDevice(graphics =>
    {
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using VideoFramePresenter mailbox = new VideoFramePresenter();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        view.Presenter.Attach(mailbox);
        view.Show(white);
        view.Finish(white);
        view.Finish(white);
        view.Finish(white);
        mailbox.GetStatistics().Presented.Should().Be(1);
        mailbox.GetStatistics().Superseded.Should().Be(2);

        view.Presenter.HasNewerFrame.Should().BeTrue("a finished picture waits");
        view.Paint();
        view.Presenter.HasNewerFrame.Should().BeFalse("it is on screen now");
        mailbox.GetStatistics().Presented.Should().Be(2);
        mailbox.GetStatistics().Posted.Should().Be(4);
        Consistent(mailbox);
    });

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void A_finished_picture_survives_the_end_of_composing_off_the_drawing_thread(int how) => OnDevice(graphics =>
    {
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using VideoFramePresenter mailbox = new VideoFramePresenter();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        using VideoFrame black = Flat(pool, 16);
        view.Presenter.Attach(mailbox);
        view.Show(black);
        view.Finish(white);
        switch (how)
        {
            case 0: view.Presenter.Composing += (sender, args) => { }; break;
            case 1: view.Presenter.ComposeOffThread = false; break;
            case 2: view.Presenter.UseGpu(graphics, view.Recorder); break;
            case 3: view.Presenter.RenderPath = VideoRenderPath.Cpu; break;
        }

        view.Paint().Should().Be((byte)255, "no other frame will come, so this one has to be shown now");
        mailbox.GetStatistics().Presented.Should().Be(2);
        Consistent(mailbox);
    });

    [Theory]
    [InlineData(Mode.OffThread, Mode.HostRecorder)]
    [InlineData(Mode.OffThread, Mode.OwnRecorder)]
    [InlineData(Mode.OffThread, Mode.Processor)]
    [InlineData(Mode.HostRecorder, Mode.OffThread)]
    [InlineData(Mode.HostRecorder, Mode.OwnRecorder)]
    [InlineData(Mode.HostRecorder, Mode.Processor)]
    [InlineData(Mode.OwnRecorder, Mode.OffThread)]
    [InlineData(Mode.OwnRecorder, Mode.HostRecorder)]
    [InlineData(Mode.Processor, Mode.OffThread)]
    [InlineData(Mode.Processor, Mode.HostRecorder)]
    public void A_paused_video_keeps_its_last_frame_from_one_mode_to_another_and_back(Mode from, Mode to) => OnDevice(graphics =>
    {
        //Arrange - the last frame has arrived and has not been painted
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using VideoFramePresenter mailbox = new VideoFramePresenter();
        using VideoFrame white = Flat(pool, 235);
        using VideoFrame black = Flat(pool, 16);
        using (View view = new View(graphics))
        {
            view.Presenter.Attach(mailbox);
            view.Switch(from);
            view.Show(black).Should().Be((byte)0);
            view.IsComposingOffThread(black).Should().Be(from == Mode.OffThread);
            view.Paint();
            long shown = mailbox.GetStatistics().Presented;
            view.Finish(white);

            //Act & Assert
            view.Switch(to);
            view.Paint().Should().Be((byte)255, "no other frame will come, so this one has to be shown now");
            mailbox.GetStatistics().Presented.Should().Be(shown + 1);

            view.Switch(from);
            view.Paint().Should().Be((byte)255, "the picture on screen has to survive the way back");
            mailbox.GetStatistics().Presented.Should().Be(shown + 1, "it is the same frame");
            Consistent(mailbox);

            view.Switch(to);
            view.Paint().Should().Be((byte)255);
            view.IsComposingOffThread(black).Should().Be(to == Mode.OffThread);
            view.Paint().Should().Be((byte)0, "the video goes on in the new mode");
            Consistent(mailbox);
        }

        white.ReferenceCount.Should().Be(1, "only this test still holds it");
        black.ReferenceCount.Should().Be(1, "only this test still holds it");
    });

    [Fact]
    public void ComposeOffThread_waits_while_the_host_lends_its_recorder() => OnDevice(graphics =>
    {
        //Arrange
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        using VideoFrame black = Flat(pool, 16);
        view.Switch(Mode.OwnRecorder);
        view.Switch(Mode.HostRecorder);
        view.Show(white);

        //Act & Assert - set while the recorder is in use: nothing changes
        view.Presenter.ComposeOffThread = true;
        for (int i = 0; i < 5; i++)
        {
            view.IsComposingOffThread(i % 2 == 0 ? black : white).Should().BeFalse("the host's recorder comes first");
            view.Paint().Should().Be(i % 2 == 0 ? (byte)0 : (byte)255);
        }

        ReferenceEquals(view.Presenter.GraphicsRecorder, view.Recorder).Should().BeTrue();

        //Act & Assert - the recorder is taken back: now it applies, from the next paint on
        view.Presenter.UseGpu(graphics);
        view.Presenter.ComposeOffThread.Should().BeTrue();
        view.Paint().Should().Be((byte)0, "the picture on screen stays");
        view.IsComposingOffThread(white).Should().BeTrue();
        view.Paint().Should().Be((byte)255);
    });

    [Theory]
    [InlineData(Mode.HostRecorder, Mode.OffThread)]
    [InlineData(Mode.Processor, Mode.OffThread)]
    [InlineData(Mode.OffThread, Mode.HostRecorder)]
    [InlineData(Mode.OffThread, Mode.OwnRecorder)]
    [InlineData(Mode.OffThread, Mode.Processor)]
    public void A_paused_picture_can_be_captured_after_a_change_of_mode_without_a_paint(Mode from, Mode to) => OnDevice(graphics =>
    {
        //Arrange
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        view.Switch(from);
        view.Show(white);

        //Act
        view.Switch(to);
        bool newer = view.Presenter.Update();
        using SKImage captured = view.Presenter.CaptureComposedFrame();

        //Assert
        newer.Should().BeFalse("no frame has come");
        (captured != null).Should().BeTrue("the picture is still the one on screen");
        using SKPixmap map = captured.PeekPixels();
        map.GetPixelColor(8, 8).Blue.Should().Be((byte)255);
    });

    [Theory]
    [InlineData(Mode.OffThread)]
    [InlineData(Mode.HostRecorder)]
    [InlineData(Mode.OwnRecorder)]
    [InlineData(Mode.Processor)]
    public void The_mode_may_be_changed_and_the_presenter_disposed_while_frames_keep_coming(Mode last) => OnDevice(graphics =>
    {
        //Arrange
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using VideoFramePresenter mailbox = new VideoFramePresenter();
        using VideoFrame white = Flat(pool, 235);
        Mode[] tour =
        {
            Mode.OffThread, Mode.OwnRecorder, Mode.OffThread, Mode.HostRecorder, Mode.OffThread, Mode.Processor,
            Mode.HostRecorder, Mode.OwnRecorder, Mode.HostRecorder, Mode.Processor, Mode.OwnRecorder, Mode.Processor,
        };
        bool stop = false;
        Exception failure = null;
        Thread decoder = new Thread(() =>
        {
            try
            {
                while (!Volatile.Read(ref stop))
                {
                    mailbox.Post(white);
                    Thread.Sleep(1);
                }
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });

        //Act
        try
        {
            using View view = new View(graphics);
            view.Presenter.Attach(mailbox);
            view.Show(white);
            decoder.Start();
            for (int i = 0; i < 120; i++)
            {
                view.Switch(tour[i % tour.Length]);
                for (int paint = 0; paint <= i % 3; paint++)
                {
                    view.Paint().Should().Be((byte)255, "every paint shows the video, change " + i);
                    Thread.Sleep(i % 4);
                }
            }

            view.Switch(last);
            for (int paint = 0; paint < 5; paint++, Thread.Sleep(2)) view.Paint().Should().Be((byte)255);
        }
        finally
        {
            // The presenter is disposed by now, and frames came until after that.
            Volatile.Write(ref stop, true);
            if (decoder.IsAlive) decoder.Join();
        }

        //Assert
        (failure == null).Should().BeTrue(failure?.ToString() ?? string.Empty);
        Consistent(mailbox);
        mailbox.Clear();
        white.ReferenceCount.Should().Be(1, "only this test still holds it");
    });

    [Fact]
    public void Layers_and_handlers_may_come_and_go_while_a_video_plays() => OnDevice(graphics =>
    {
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using VideoFramePresenter mailbox = new VideoFramePresenter();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        using VideoFrame black = Flat(pool, 16);
        view.Presenter.Attach(mailbox);
        view.Show(white);
        bool stop = false;
        Thread decoder = new Thread(() =>
        {
            while (!Volatile.Read(ref stop))
            {
                mailbox.Post(white);
                Thread.Sleep(2);
            }
        });
        int painted = 0;
        EventHandler<Composition.VideoComposingEventArgs> handler = (sender, args) =>
        {
            painted++;
            args.Canvas.Clear(SKColors.Red);
        };
        RedLayer layer = new RedLayer();
        decoder.Start();
        try
        {
            for (int round = 0; round < 40; round++)
            {
                if (round % 2 == 0) view.Presenter.Composing += handler;
                else view.Presenter.Layers.Add(layer);
                long before = view.Presenter.GetStatistics().FramesComposed;
                for (int i = 0; i < 200 && view.Presenter.GetStatistics().FramesComposed == before; i++, Thread.Sleep(1)) view.Paint();
                view.Paint().Should().Be((byte)0, "blue is read, and red is painted over the video, round " + round);

                if (round % 2 == 0) view.Presenter.Composing -= handler;
                else view.Presenter.Layers.Remove(layer);
                before = view.Presenter.GetStatistics().FramesComposed;
                for (int i = 0; i < 200 && view.Presenter.GetStatistics().FramesComposed == before; i++, Thread.Sleep(1)) view.Paint();
                view.Paint().Should().Be((byte)255, "nothing is painted over the video any more, round " + round);
            }
        }
        finally
        {
            Volatile.Write(ref stop, true);
            decoder.Join();
        }

        painted.Should().BeGreaterThanOrEqualTo(20);
        for (int i = 0; i < 20; i++, Thread.Sleep(5)) view.Paint();
        Consistent(mailbox);
        view.Show(black).Should().Be((byte)0);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_host_may_destroy_its_device_once_it_has_taken_it_away(bool takenAway) => OnDevice(graphics =>
    {
        // takenAway: UseGpu(null), then WebGpu.DeviceDestroy. Otherwise: everything released, and not a word to the presenter.
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using VideoFrame frame = TestFrames.CreateFlat(pool, 1920, 1080, 235, 128, 128, TestFrames.Bt709Limited);
        for (int round = 0; round < 12; round++)
        {
            WebGpuDevice.TryCreate(new WebGpuDeviceOptions { Label = "to go away" }, out WebGpuDevice device, out string reason)
                .Should().BeTrue(reason ?? string.Empty);
            SKGraphiteContext context;
            using (SKGraphiteDawnBackendContext backend = new SKGraphiteDawnBackendContext
            {
                WgpuInstance = (IntPtr)device.Instance.Handle,
                WgpuDevice = (IntPtr)device.Device.Handle,
                WgpuQueue = (IntPtr)device.Queue.Handle,
            })
            {
                context = SKGraphiteContext.CreateDawn(backend);
            }

            GraphicsCoreVideoPresenter presenter = new GraphicsCoreVideoPresenter(context) { ComposeOffThread = true };
            presenter.Present(frame);
            presenter.Update().Should().BeTrue();
            bool stop = false;
            Thread decoder = new Thread(() =>
            {
                while (!Volatile.Read(ref stop)) presenter.Present(frame);
            });
            decoder.Start();
            for (int i = 0; i < 5; i++, Thread.Sleep(3)) presenter.Update();
            Thread.Sleep(round % 4);

            if (takenAway)
            {
                presenter.UseGpu(null);
                WebGpu.DeviceDestroy(device.Device);
            }

            context.Dispose();
            device.Dispose();
            Thread.Sleep(10);
            presenter.Update();
            presenter.ActiveRenderPath.Should().Be(VideoRenderBackend.Cpu);
            presenter.CaptureComposedFrame()?.Dispose();

            Volatile.Write(ref stop, true);
            decoder.Join();
            presenter.Dispose();
        }

        frame.ReferenceCount.Should().Be(1);
    });

    [Fact]
    public void The_drawing_thread_does_not_compose() => OnDevice(graphics =>
    {
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using View view = new View(graphics);
        int raisedOn = 0;
        view.Presenter.Invalidated += (sender, args) => raisedOn = Environment.CurrentManagedThreadId;
        using VideoFrame frame = Flat(pool, 235);
        view.Show(frame);
        Thread.Sleep(20);
        view.Paint();
        view.Finish(frame);
        raisedOn.Should().NotBe(Environment.CurrentManagedThreadId);
    });

    [Fact]
    public void A_grade_edited_while_paused_reaches_the_picture_on_Recompose() => OnDevice(graphics =>
    {
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        view.Show(white);
        view.Presenter.Effects.Add(new LutEffect(Inverting()));
        view.Presenter.Recompose();
        view.Paint().Should().BeLessThan((byte)5);
        using SKImage captured = view.Presenter.CaptureComposedFrame();
        using SKPixmap map = captured.PeekPixels();
        map.GetPixelColor(8, 8).Red.Should().BeLessThan((byte)5);
        view.Presenter.Effects.Clear();
        view.Presenter.Recompose();
        view.Paint().Should().Be((byte)255);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_grade_survives_when_the_first_graded_picture_is_never_shown(bool leavesTheMode) => OnDevice(graphics =>
    {
        //Arrange
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        using VideoFrame black = Flat(pool, 16);
        view.Show(white);
        view.Presenter.Effects.Add(new LutEffect(Inverting()));

        //Act - the first graded picture is replaced, or thrown away with the mode, and its recording never reaches the device
        view.Finish(black);
        if (leavesTheMode) view.Presenter.ComposeOffThread = false;
        else view.Finish(black);

        //Assert
        view.Paint().Should().BeGreaterThan((byte)250, "inverted black is white");
        view.Show(white).Should().BeLessThan((byte)5, "and the grade stays for the pictures after it");
    });

    [Fact]
    public void A_handler_or_a_layer_brings_the_composition_back_to_the_drawing_thread() => OnDevice(graphics =>
    {
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        using VideoFrame black = Flat(pool, 16);
        view.Show(white);
        int thread = 0;
        EventHandler<Composition.VideoComposingEventArgs> handler = (sender, args) =>
        {
            thread = Environment.CurrentManagedThreadId;
            args.Canvas.Clear(SKColors.Red);
        };
        view.Presenter.Composing += handler;
        for (int i = 0; i < 4; i++)
        {
            view.Presenter.Present(i % 2 == 0 ? black : white);
            view.Paint();
        }

        view.Paint().Should().Be((byte)0, "blue is read, and the handler painted red");
        thread.Should().Be(Environment.CurrentManagedThreadId);
        view.Presenter.Composing -= handler;
        view.Show(white);
        view.Show(white).Should().Be((byte)255);
    });

    [Fact]
    public void A_refused_video_goes_to_the_processor_and_the_next_one_comes_back() => OnDevice(graphics =>
    {
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        using VideoFrame tooWide = TestFrames.CreateFlat(pool, 40000, 16, 235, 128, 128, TestFrames.Bt709Limited);
        view.Show(white);
        view.Show(tooWide).Should().Be((byte)255);
        view.Presenter.ActiveRenderPath.Should().Be(VideoRenderBackend.Cpu);
        view.Presenter.Present(white);
        view.Paint().Should().Be((byte)255);
        view.Show(white).Should().Be((byte)255);
        view.Presenter.ActiveRenderPath.Should().Be(VideoRenderBackend.Gpu);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GpuAuto_moves_a_video_to_the_processor_when_the_context_refuses_its_recording(bool offThread) => OnDevice(graphics =>
    {
        // Both ways of composing go through the same assertions: they have to behave alike.
        //Arrange - paused: the refused frame is the last one
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using VideoFramePresenter mailbox = new VideoFramePresenter();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        using VideoFrame black = Flat(pool, 16);
        using VideoFrame larger = TestFrames.CreateFlat(pool, Size * 2, Size * 2, 235, 128, 128, TestFrames.Bt709Limited);
        view.Presenter.Attach(mailbox);
        view.Switch(offThread ? Mode.OffThread : Mode.OwnRecorder);
        view.Show(black);
        List<string> reasons = new List<string>();
        view.Presenter.RenderPathChanged += (sender, args) => reasons.Add(args.Reason);
        view.Finish(white);

        //Act
        view.RefuseRecordings(1);
        byte shown = view.Paint();

        //Assert
        shown.Should().Be((byte)255, "the refused frame itself is shown");
        view.Presenter.ActiveRenderPath.Should().Be(VideoRenderBackend.Cpu);
        reasons.Should().ContainSingle().Which.Should().Contain("could not compose this video").And.Contain("InvalidRecording");
        view.Presenter.LastRenderPathReport.Should().Contain("composing on the CPU").And.Contain("could not compose this video");
        mailbox.GetStatistics().Presented.Should().Be(2);
        view.Paint().Should().Be((byte)255, "and it stays");
        view.IsComposingOffThread(black).Should().BeFalse("the worker is out of it");
        view.Paint().Should().Be((byte)0);
        reasons.Should().ContainSingle("the device is not asked again for this video");

        view.Show(larger).Should().Be((byte)255);
        view.Presenter.ActiveRenderPath.Should().Be(VideoRenderBackend.Gpu, "the next video gets the device again");
        view.IsComposingOffThread(larger).Should().Be(offThread);
        view.Paint();
        Consistent(mailbox);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GpuNoFallback_fails_when_the_context_refuses_a_recording(bool offThread) => OnDevice(graphics =>
    {
        //Arrange - the refused recording is the one that brings the grade
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using VideoFramePresenter mailbox = new VideoFramePresenter();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        using VideoFrame black = Flat(pool, 16);
        view.Presenter.RenderPath = VideoRenderPath.GpuNoFallback;
        view.Presenter.Attach(mailbox);
        view.Switch(offThread ? Mode.OffThread : Mode.OwnRecorder);
        view.Show(white);
        view.Presenter.Effects.Add(new LutEffect(Inverting()));
        view.Finish(black);

        //Act
        view.RefuseRecordings(1);
        Action update = () => view.Presenter.Update();

        //Assert
        update.Should().Throw<VideoPlaybackException>().WithMessage("*would not take the composed frame*InvalidRecording*");
        view.Presenter.ActiveRenderPath.Should().Be(VideoRenderBackend.Gpu);
        view.Presenter.Recompose();
        view.Paint().Should().BeGreaterThan((byte)250, "the frame is still there, and so is its grade: inverted black");
        Consistent(mailbox);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GpuAuto_moves_a_video_to_the_processor_when_the_context_makes_no_recorder(bool offThread) => OnDevice(graphics =>
    {
        //Arrange - paused, coming from the host's recorder, so the presenter needs one of its own now
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using VideoFramePresenter mailbox = new VideoFramePresenter();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        using VideoFrame black = Flat(pool, 16);
        using VideoFrame larger = TestFrames.CreateFlat(pool, Size * 2, Size * 2, 235, 128, 128, TestFrames.Bt709Limited);
        view.Presenter.Attach(mailbox);
        view.Switch(Mode.OwnRecorder);
        view.Switch(Mode.HostRecorder);
        view.Show(white);
        List<string> reasons = new List<string>();
        view.Presenter.RenderPathChanged += (sender, args) => reasons.Add(args.Reason);
        bool refuses = true;
        view.Presenter.RecorderRefusalForTests = () => refuses;

        //Act
        view.Switch(offThread ? Mode.OffThread : Mode.OwnRecorder);
        byte shown = view.Paint();

        //Assert
        shown.Should().Be((byte)255, "the picture on screen has to stay");
        view.Presenter.ActiveRenderPath.Should().Be(VideoRenderBackend.Cpu);
        reasons.Should().ContainSingle().Which.Should().Contain("would not make a recorder");
        view.IsComposingOffThread(black).Should().BeFalse();
        view.Paint().Should().Be((byte)0, "the video goes on");
        using (SKImage captured = view.Presenter.CaptureComposedFrame())
        using (SKPixmap map = captured.PeekPixels())
        {
            map.GetPixelColor(8, 8).Blue.Should().Be((byte)0);
        }

        refuses = false;
        view.Show(larger).Should().Be((byte)255);
        view.Presenter.ActiveRenderPath.Should().Be(VideoRenderBackend.Gpu);
        view.IsComposingOffThread(larger).Should().Be(offThread);
        view.Paint();
        Consistent(mailbox);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_first_frame_of_all_meets_a_context_that_makes_no_recorder(bool offThread) => OnDevice(graphics =>
    {
        //Arrange
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        view.Presenter.ComposeOffThread = offThread;
        view.Presenter.RecorderRefusalForTests = () => true;
        view.Presenter.RenderPath = VideoRenderPath.GpuNoFallback;
        view.Presenter.Present(white);

        //Act & Assert
        Action update = () => view.Presenter.Update();
        update.Should().Throw<VideoPlaybackException>().WithMessage("*would not make a recorder*");

        view.Presenter.RenderPath = VideoRenderPath.GpuAuto;
        view.Presenter.Present(white);
        view.Paint().Should().Be((byte)255);
        view.Presenter.ActiveRenderPath.Should().Be(VideoRenderBackend.Cpu);
    });

    [Fact]
    public void A_refused_frame_is_not_mistaken_for_the_older_one_the_worker_left() => OnDevice(graphics =>
    {
        //Arrange
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using VideoFramePresenter mailbox = new VideoFramePresenter();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        using VideoFrame black = Flat(pool, 16);
        using VideoFrame blackTooWide = TestFrames.CreateFlat(pool, 40000, 16, 16, 128, 128, TestFrames.Bt709Limited);
        view.Presenter.Attach(mailbox);
        view.Show(black);
        view.Finish(white);
        view.Switch(Mode.OwnRecorder);

        //Act - the newest frame, and the device cannot compose it
        view.Presenter.Present(blackTooWide);
        byte shown = view.Paint();

        //Assert
        shown.Should().Be((byte)0, "the newest frame is the black one");
        view.Presenter.ActiveRenderPath.Should().Be(VideoRenderBackend.Cpu);
        Consistent(mailbox);
    });

    [Fact]
    public void The_device_may_be_changed_and_taken_away_while_frames_keep_coming() => OnDevice(graphics =>
    {
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        using View view = new View(graphics);
        using VideoFrame white = Flat(pool, 235);
        bool stop = false;
        Exception failure = null;
        Thread decoder = new Thread(() =>
        {
            try
            {
                while (!Volatile.Read(ref stop))
                {
                    view.Presenter.Present(white);
                    Thread.Sleep(1);
                }
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        decoder.Start();
        try
        {
            for (int i = 0; i < 200; i++)
            {
                switch (i % 8)
                {
                    case 1: view.Presenter.UseGpu(graphics, view.Recorder); break;
                    case 3: view.Presenter.UseGpu(graphics); break;
                    case 4: view.Presenter.Effects.Add(new LutEffect(Lut3D.CreateIdentity(5))); break;
                    case 5: view.Presenter.CaptureComposedFrame()?.Dispose(); break;
                    case 6: view.Presenter.Effects.Clear(); break;
                    case 7: view.Presenter.Recompose(); break;
                }

                view.Paint();
                Thread.Sleep(1);
            }

            for (int i = 0; i < 50 && view.Paint() < 250; i++) Thread.Sleep(5);
            view.Paint().Should().BeGreaterThan((byte)250);
        }
        finally
        {
            Volatile.Write(ref stop, true);
            decoder.Join();
        }

        (failure == null).Should().BeTrue();
    });

    [Fact]
    public void Disposing_while_frames_keep_coming_ends_the_thread_and_frees_every_frame() => OnDevice(graphics =>
    {
        using PinnedFrameBufferPool pool = new PinnedFrameBufferPool();
        List<VideoFrame> frames = new List<VideoFrame>();
        for (int i = 0; i < 4; i++) frames.Add(Flat(pool, 235));
        for (int round = 0; round < 25; round++)
        {
            using View view = new View(graphics);
            for (int i = 0; i < 1 + (round % 5); i++)
            {
                view.Presenter.Present(frames[i % 4]);
                if (round % 2 == 0) view.Paint();
            }
        }

        foreach (VideoFrame frame in frames)
        {
            frame.Buffer.IsFenceSignaled().Should().BeTrue();
            frame.ReferenceCount.Should().Be(1, "only this test still holds it");
            frame.Dispose();
        }
    });

    // Every frame that was posted has met one end, and one only.
    private static void Consistent(VideoFramePresenter mailbox)
    {
        VideoFramePresenterStatistics counted = mailbox.GetStatistics();
        (counted.Presented + counted.Superseded + (mailbox.HasFrame ? 1 : 0)).Should().Be(counted.Posted, counted.ToString());
    }

    private static VideoFrame Flat(PinnedFrameBufferPool pool, byte luma) =>
        TestFrames.CreateFlat(pool, Size, Size, luma, 128, 128, TestFrames.Bt709Limited);

    private static Lut3D Inverting()
    {
        const int size = 9;
        float[] values = new float[size * size * size * 3];
        int index = 0;
        for (int blue = 0; blue < size; blue++)
        for (int green = 0; green < size; green++)
        for (int red = 0; red < size; red++)
        {
            values[index++] = 1f - (red / (size - 1f));
            values[index++] = 1f - (green / (size - 1f));
            values[index++] = 1f - (blue / (size - 1f));
        }

        return new Lut3D(size, values);
    }

    private static void OnDevice(Action<SKGraphiteContext> test)
    {
        Assert.SkipUnless(
            HeadlessGraphicsContext.IsAvailable,
            "No headless graphics context: " + HeadlessGraphicsContext.UnavailableReason);
        HeadlessGraphicsContext.Run(test);
    }

    private sealed class RedLayer : Composition.IVideoLayer
    {
        public void Draw(SKCanvas canvas, VideoCompositionContext context) => canvas.Clear(SKColors.Red);
    }

    // A host view: repaints when it is told to, with a recorder of its own that can draw host-memory images.
    private sealed class View : IDisposable
    {
        private readonly SKGraphiteContext graphics;
        private readonly SKSurface window;
        private readonly OverlayImageCache images = new OverlayImageCache();
        private readonly AutoResetEvent invalidated = new AutoResetEvent(false);

        internal View(SKGraphiteContext graphics)
        {
            this.graphics = graphics;
            Recorder = graphics.CreateRecorder(-1, images.FindOrCreate, images.Dispose);
            window = SKSurface.Create(Recorder, new SKImageInfo(Size, Size, SKColorType.Bgra8888, SKAlphaType.Premul));
            Presenter = new GraphicsCoreVideoPresenter(graphics) { ComposeOffThread = true };
            Presenter.Invalidated += (sender, args) => invalidated.Set();
        }

        internal SKGraphiteRecorder Recorder { get; }

        internal GraphicsCoreVideoPresenter Presenter { get; }

        internal byte Show(VideoFrame frame)
        {
            long before = Presenter.GetStatistics().FramesComposed;
            invalidated.Reset();
            Presenter.Present(frame);
            byte middle = 0;
            for (int i = 0; i < 50 && Presenter.GetStatistics().FramesComposed == before; i++)
            {
                invalidated.WaitOne(100);
                middle = Paint();
            }

            return middle;
        }

        // Presents a frame and waits until the worker has its picture ready, without painting.
        internal void Finish(VideoFrame frame)
        {
            invalidated.Reset();
            Presenter.Present(frame);
            invalidated.WaitOne(5000).Should().BeTrue("the worker has to finish the picture without being asked twice");
        }

        internal void RefuseRecordings(int count) => Presenter.InsertStatusForTests =
            () => count-- > 0 ? SKGraphiteInsertStatus.InvalidRecording : SKGraphiteInsertStatus.Success;

        // Changes nothing but what the mode needs, so ComposeOffThread stays set while the host lends its recorder.
        internal void Switch(Mode mode)
        {
            switch (mode)
            {
                case Mode.OffThread:
                    Presenter.ComposeOffThread = true;
                    Presenter.UseGpu(graphics);
                    break;
                case Mode.HostRecorder:
                    Presenter.UseGpu(graphics, Recorder);
                    break;
                case Mode.OwnRecorder:
                    Presenter.ComposeOffThread = false;
                    Presenter.UseGpu(graphics);
                    break;
                case Mode.Processor:
                    Presenter.UseGpu(null);
                    break;
            }
        }

        // Presents a frame. Whoever asks for the repaint is who composes: the presenter's thread, when its picture is ready,
        // or nobody yet, and then the thread that presents asks.
        internal bool IsComposingOffThread(VideoFrame frame)
        {
            int raisedOn = 0;
            EventHandler handler = (sender, args) => Volatile.Write(ref raisedOn, Environment.CurrentManagedThreadId);
            Presenter.Invalidated += handler;
            Finish(frame);
            Presenter.Invalidated -= handler;
            return Volatile.Read(ref raisedOn) != Environment.CurrentManagedThreadId;
        }

        // Clears first, so that a paint that draws no picture is seen. Without a context it needs a host-memory canvas.
        internal byte Paint()
        {
            if (Presenter.GraphicsContext == null)
            {
                using SKBitmap bitmap = new SKBitmap(new SKImageInfo(Size, Size, SKColorType.Bgra8888, SKAlphaType.Premul));
                using SKCanvas canvas = new SKCanvas(bitmap);
                canvas.Clear(SKColors.Gray);
                Presenter.Draw(canvas, SKRect.Create(Size, Size), VideoStretch.Fill);
                return bitmap.GetPixel(Size / 2, Size / 2).Blue;
            }

            window.Canvas.Clear(SKColors.Gray);
            Presenter.Draw(window.Canvas, SKRect.Create(Size, Size), VideoStretch.Fill);
            using SKGraphiteRecording recording = Recorder.Snap();
            graphics.InsertRecording(recording).Should().Be(SKGraphiteInsertStatus.Success);
            return HeadlessGraphicsContext.ReadPixels(graphics, window, Size, Size)[((Size / 2 * Size) + (Size / 2)) * 4];
        }

        public void Dispose()
        {
            Presenter.Dispose();
            window.Dispose();
            Recorder.Dispose();
        }
    }
}
