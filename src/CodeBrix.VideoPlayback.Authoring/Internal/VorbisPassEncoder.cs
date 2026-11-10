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
    private OggVorbisEncoder encoder;

    /// <summary>Creates the Ogg file and writes its three header pages.</summary>
    /// <param name="settings">The audio settings: quality or bit rate.</param>
    /// <param name="sampleRate">The rate of the samples that will be written.</param>
    /// <param name="channels">Their channel count.</param>
    /// <param name="oggPath">Where the Ogg file goes.</param>
    /// <param name="flushEachWrite">True to hand every completed page to the operating system at once.</param>
    internal VorbisPassEncoder(
        AuthoringAudioSettings settings,
        int sampleRate,
        int channels,
        string oggPath,
        bool flushEachWrite)
    {
        this.flushEachWrite = flushEachWrite;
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
        encoder.Encode(interleaved);
        if (flushEachWrite) file.Flush();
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
