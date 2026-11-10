using System;
using System.Collections.Generic;
using System.IO;
using CodeBrix.VideoPlayback.Authoring.Live;
using CodeBrix.VideoPlayback.Containers;
using CodeBrix.VideoProcessing.Core.Frames;
using CodeBrix.VideoProcessing.Core.Media;

namespace CodeBrix.VideoPlayback.Authoring.Tests.Live;

/// <summary>
/// Synthetic live input for the live writer's tests - small I420 frames with a moving gradient (and, on request, a
/// soft-edged disc of alpha), and a sine tone - plus the reading-back helpers.
/// </summary>
internal static class LiveTestMedia
{
    /// <summary>The frame rate every test records at: ten frames a second, so a frame lasts 100 ms.</summary>
    internal static readonly FrameRate Rate = new FrameRate(10, 1);

    /// <summary>The sample rate of the test tone.</summary>
    internal const int SampleRate = 48000;

    /// <summary>A request with fast, small settings, its output and intermediates in the work folder.</summary>
    /// <param name="work">The folder.</param>
    /// <param name="flavour">The flavour.</param>
    /// <param name="name">The output's file name.</param>
    /// <param name="width">The frame width.</param>
    /// <param name="height">The frame height.</param>
    /// <returns>The request.</returns>
    internal static LiveAuthoringRequest Request(
        WorkFolder work,
        VideoAuthoringFlavour flavour,
        string name,
        int width = 128,
        int height = 72)
    {
        LiveAuthoringRequest request = new LiveAuthoringRequest
        {
            Flavour = flavour,
            OutputPath = work.File(name),
            Width = width,
            Height = height,
            FrameRate = Rate,
        };

        request.Video.CpuUsed = 9;
        request.Video.ConstantRateFactor = 50;
        request.Video.KeyframeIntervalFrames = 5;
        request.Audio.BitrateKilobitsPerSecond = 96;
        return request;
    }

    /// <summary>One synthetic frame.</summary>
    /// <param name="width">The width.</param>
    /// <param name="height">The height.</param>
    /// <param name="index">The frame's index, which moves the gradient.</param>
    /// <param name="alpha">True to carry an alpha plane: a disc, opaque in the middle, transparent at the corners.</param>
    /// <param name="depth">8 or 10.</param>
    /// <returns>The frame (it owns its own arrays).</returns>
    internal static VideoFrameData Frame(int width, int height, long index, bool alpha = false, int depth = 8)
    {
        int bytes = depth > 8 ? 2 : 1;
        int chromaWidth = (width + 1) / 2;
        int chromaHeight = (height + 1) / 2;
        byte[] y = new byte[width * height * bytes];
        byte[] u = new byte[chromaWidth * chromaHeight * bytes];
        byte[] v = new byte[chromaWidth * chromaHeight * bytes];
        byte[] a = alpha ? new byte[width * height * bytes] : null;
        int maximum = (1 << depth) - 1;

        for (int row = 0; row < height; row++)
        {
            for (int x = 0; x < width; x++)
            {
                int luma = 16 + (int)(((x + (index * 3)) * 7 + (row * 2)) % 220);
                Put(y, (row * width) + x, depth > 8 ? luma << 2 : luma, bytes);

                if (a != null)
                {
                    double dx = (x - (width / 2.0)) / (width / 2.0);
                    double dy = (row - (height / 2.0)) / (height / 2.0);
                    double distance = Math.Sqrt((dx * dx) + (dy * dy));
                    int value = distance < 0.5 ? maximum : distance > 0.9 ? 0 : (int)(maximum * (0.9 - distance) / 0.4);
                    Put(a, (row * width) + x, value, bytes);
                }
            }
        }

        for (int i = 0; i < chromaWidth * chromaHeight; i++)
        {
            Put(u, i, depth > 8 ? 100 << 2 : 100, bytes);
            Put(v, i, depth > 8 ? 160 << 2 : 160, bytes);
        }

        return VideoFrameData.CreateI420(
            width,
            height,
            VideoPlane.FromArray(y, width * bytes, height),
            VideoPlane.FromArray(u, chromaWidth * bytes, chromaHeight),
            VideoPlane.FromArray(v, chromaWidth * bytes, chromaHeight),
            Rate.TimestampOf(index),
            index,
            a != null ? VideoPlane.FromArray(a, width * bytes, height) : default,
            depth);
    }

    /// <summary>A stretch of a 440 Hz sine tone, interleaved.</summary>
    /// <param name="frames">The sample frames.</param>
    /// <param name="channels">The channels.</param>
    /// <param name="startFrame">Where in the tone it starts, so consecutive stretches join up.</param>
    /// <param name="sampleRate">The rate.</param>
    /// <param name="noisy">True to add noise, which a codec cannot squeeze - for a sound file of some size.</param>
    /// <returns>The samples.</returns>
    internal static float[] Tone(int frames, int channels, long startFrame, int sampleRate = SampleRate, bool noisy = false)
    {
        float[] samples = new float[frames * channels];
        Random random = new Random((int)startFrame);
        for (int i = 0; i < frames; i++)
        {
            float value = (float)(0.25 * Math.Sin(2 * Math.PI * 440 * (startFrame + i) / sampleRate));
            if (noisy) value += (float)((random.NextDouble() - 0.5) * 0.4);
            for (int c = 0; c < channels; c++) samples[(i * channels) + c] = value;
        }

        return samples;
    }

    /// <summary>Writes frames, each followed by its tenth of a second of tone when the request has sound.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="frames">How many frames.</param>
    /// <param name="alpha">True for frames with an alpha plane.</param>
    /// <param name="depth">The frames' depth.</param>
    /// <param name="noisy">True for a noisy tone.</param>
    internal static void Record(LiveAuthoringWriter writer, int frames, bool alpha = false, int depth = 8, bool noisy = false)
    {
        LiveAuthoringRequest request = writer.Request;
        bool sound = request.Audio.Include && !request.Audio.Silent;
        int rate = request.Audio.SampleRateHz;
        int perFrame = rate / 10;
        long start = writer.FramesWritten;

        for (long i = start; i < start + frames; i++)
        {
            writer.WriteFrame(Frame(request.Width, request.Height, i, alpha, depth));
            if (sound) writer.WriteAudio(Tone(perFrame, request.Audio.Channels, i * perFrame, rate, noisy));
        }
    }

    /// <summary>Counts the packets of each track of a file.</summary>
    /// <param name="reader">The reader.</param>
    /// <returns>Track id to packet count.</returns>
    internal static Dictionary<int, int> CountPackets(IMediaContainerReader reader)
    {
        Dictionary<int, int> counts = new Dictionary<int, int>();
        while (reader.TryReadPacket(out MediaPacket packet))
        {
            counts.TryGetValue(packet.TrackId, out int count);
            counts[packet.TrackId] = count + 1;
        }

        return counts;
    }

    /// <summary>
    /// Copies a running recording's files - the recording file and every intermediate there is - into another
    /// folder, exactly as the disk holds them at this moment: what a process that died now would leave behind.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="folder">Where the copy goes.</param>
    /// <returns>The copied recording file.</returns>
    internal static string SnapshotAsIfCrashed(LiveAuthoringWriter writer, string folder)
    {
        Directory.CreateDirectory(folder);
        string source = Path.GetDirectoryName(writer.RecordingPath);
        string stem = Path.GetFileNameWithoutExtension(writer.RecordingPath);
        string copied = null;

        foreach (string file in Directory.GetFiles(source, stem + ".live*"))
        {
            string target = Path.Combine(folder, Path.GetFileName(file));
            using (FileStream from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (FileStream to = new FileStream(target, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                from.CopyTo(to);
            }

            if (file == writer.RecordingPath) copied = target;
        }

        return copied;
    }

    /// <summary>Cuts bytes off the end of a file.</summary>
    /// <param name="path">The file.</param>
    /// <param name="bytes">How many.</param>
    internal static void CutTail(string path, int bytes)
    {
        using FileStream file = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
        file.SetLength(file.Length - bytes);
    }

    /// <summary>Appends garbage to a file, as a write cut short by a crash can.</summary>
    /// <param name="path">The file.</param>
    /// <param name="bytes">How many bytes.</param>
    internal static void AppendGarbage(string path, int bytes)
    {
        using FileStream file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.None);
        byte[] junk = new byte[bytes];
        new Random(7).NextBytes(junk);
        file.Write(junk);
    }

    private static void Put(byte[] plane, int sample, int value, int bytes)
    {
        if (bytes == 1)
        {
            plane[sample] = (byte)value;
            return;
        }

        plane[2 * sample] = (byte)value;
        plane[(2 * sample) + 1] = (byte)(value >> 8);
    }
}
