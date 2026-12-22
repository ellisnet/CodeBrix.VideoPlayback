using System;
using System.IO;
using CodeBrix.Audio.Vorbis;
using CodeBrix.VideoPlayback.Authoring.Encoding;

namespace CodeBrix.VideoPlayback.Authoring.Internal;

/// <summary>
/// The bespoke flavour's sound (and Vorbis in a Matroska document), push-fed: interleaved float samples in, an
/// Ogg Vorbis file out - the file the bespoke muxer and the managed Matroska muxer have always taken. The
/// file-fed pass (<see cref="InProcessAuthoring.EncodeVorbis" />) and the live writer both drive this one class.
/// </summary>
internal sealed class VorbisPassEncoder : IDisposable
{
    private readonly FileStream file;
    private readonly bool flushEachWrite;
    private readonly long framesPerPage;
    private readonly int channels;
    private OggVorbisEncoder encoder;
    private long framesSincePage;

    /// <summary>Creates the Ogg file and writes its three header pages.</summary>
    /// <param name="settings">The audio settings: quality or bit rate.</param>
    /// <param name="sampleRate">The rate of the samples that will be written.</param>
    /// <param name="channels">Their channel count.</param>
    /// <param name="oggPath">Where the Ogg file goes.</param>
    /// <param name="flushEachWrite">
    /// True to hand every completed page to the operating system at once, and to complete one at least every half
    /// second of sound whatever its size - so a crash costs a live recording that much at most, not the several
    /// seconds a quiet sound takes to fill a page.
    /// </param>
    internal VorbisPassEncoder(
        AuthoringAudioSettings settings,
        int sampleRate,
        int channels,
        string oggPath,
        bool flushEachWrite)
    {
        this.flushEachWrite = flushEachWrite;
        this.channels = channels;
        framesPerPage = Math.Max(1, sampleRate / 2);
        file = new FileStream(oggPath, FileMode.Create, FileAccess.Write, flushEachWrite ? FileShare.Read : FileShare.None);
        try
        {
            encoder = new OggVorbisEncoder(file, channels, sampleRate, InProcessAuthoring.VorbisOptionsFor(settings));
            if (flushEachWrite) file.Flush();
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>Encodes samples and writes every page that completes.</summary>
    /// <param name="interleaved">Interleaved float samples, a whole number of frames.</param>
    internal void Write(ReadOnlySpan<float> interleaved)
    {
        if (!flushEachWrite)
        {
            encoder.Encode(interleaved);
            return;
        }

        // In half-second steps, so that one long write leaves whole pages behind it too.
        while (!interleaved.IsEmpty)
        {
            int frames = (int)Math.Min(interleaved.Length / channels, framesPerPage - framesSincePage);
            if (frames == 0) throw new ArgumentException("The samples are not a whole number of frames.", nameof(interleaved));

            encoder.Encode(interleaved.Slice(0, frames * channels));
            interleaved = interleaved.Slice(frames * channels);
            framesSincePage += frames;
            if (framesSincePage < framesPerPage) continue;

            encoder.FlushPage();
            framesSincePage = 0;
        }

        file.Flush();
    }

    /// <summary>Ends the stream - the last page flagged end-of-stream - and closes the file.</summary>
    internal void Complete()
    {
        if (encoder == null) return;
        encoder.Flush();
        Dispose();
    }

    /// <summary>Releases the encoder and closes the file.</summary>
    public void Dispose()
    {
        encoder?.Dispose();
        encoder = null;
        file.Dispose();
    }
}
