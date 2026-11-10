using System;
using CodeBrix.VideoPlayback.Authoring.Captions;
using CodeBrix.VideoPlayback.Authoring.Encoding;
using CodeBrix.VideoPlayback.Containers.Cbv;
using CodeBrix.VideoPlayback.Containers.Matroska;

namespace CodeBrix.VideoPlayback.Authoring.Internal;

/// <summary>
/// How each flavour's container is written from its finished intermediates - the bespoke muxer for Mode2, the
/// bespoke muxer at format version 1 for the Mode3 master, the managed WebM / Matroska muxer for Mode1 in process -
/// in ONE place, shared by <see cref="CbvAuthor" /> (file-fed) and the live writer, including its recovery.
/// </summary>
internal static class FlavourMuxing
{
    /// <summary>The bespoke muxer's request for a flavour request: the tracks' names and languages, captions and chapters.</summary>
    /// <param name="request">The request.</param>
    /// <param name="ivfPath">The picture.</param>
    /// <param name="oggPath">The Vorbis sound, or null.</param>
    /// <returns>The mux request.</returns>
    internal static CbvAuthoringRequest BuildCbvMuxRequest(VideoAuthoringRequest request, string ivfPath, string oggPath)
    {
        CbvAuthoringRequest muxRequest = new CbvAuthoringRequest
        {
            OutputPath = request.OutputPath,
            VideoIvfPath = ivfPath,
            AudioOggPath = oggPath,
            ChaptersPath = request.ChaptersPath,
            AudioLanguage = request.Audio.Language,
            AudioName = request.Audio.Name,
            VideoName = request.Video.TrackName,
        };

        foreach (AuthoringCaptionInput caption in request.Captions)
        {
            muxRequest.Captions.Add(new CbvCaptionInput(caption.Path, caption.Language, caption.Name, caption.Flags));
        }

        return muxRequest;
    }

    /// <summary>Muxes a bespoke (Mode2) file from its two intermediates.</summary>
    /// <param name="request">The request.</param>
    /// <param name="ivfPath">The picture.</param>
    /// <param name="oggPath">The Vorbis sound, or null.</param>
    /// <returns>The muxer's summary.</returns>
    /// <exception cref="VideoAuthoringException">The streams could not be muxed.</exception>
    internal static CbvAuthoringResult MuxBespoke(VideoAuthoringRequest request, string ivfPath, string oggPath)
    {
        CbvAuthoringRequest muxRequest = BuildCbvMuxRequest(request, ivfPath, oggPath);

        try
        {
            return CbvAuthoring.Write(muxRequest);
        }
        catch (VideoAuthoringException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new VideoAuthoringException(
                "The two encoded streams could not be muxed into '" + request.OutputPath + "': " + ex.Message,
                ex);
        }
    }

    /// <summary>Muxes a master (Mode3) file: the picture, the alpha plane when there is one, and the FLAC packets.</summary>
    /// <param name="request">The request.</param>
    /// <param name="ivfPath">The picture.</param>
    /// <param name="alphaIvfPath">The alpha plane, or null.</param>
    /// <param name="audio">The FLAC packets, or null for a file without sound.</param>
    /// <returns>The muxer's summary.</returns>
    /// <exception cref="VideoAuthoringException">The streams could not be muxed.</exception>
    internal static CbvAuthoringResult MuxMaster(
        VideoAuthoringRequest request,
        string ivfPath,
        string alphaIvfPath,
        CbvPacketAudioInput audio)
    {
        CbvAuthoringRequest muxRequest = BuildCbvMuxRequest(request, ivfPath, null);
        muxRequest.AlphaIvfPath = alphaIvfPath;
        muxRequest.PacketAudio = audio;
        muxRequest.Silent = request.Audio.Silent;

        try
        {
            return CbvAuthoring.Write(muxRequest);
        }
        catch (Exception ex) when (ex is not VideoAuthoringException)
        {
            throw new VideoAuthoringException(
                "The encoded streams could not be muxed into '" + request.OutputPath + "': " + ex.Message,
                ex);
        }
    }

    /// <summary>
    /// Muxes a WebM-profile (Mode1) file - or, with <c>Container = Matroska</c>, a Matroska one - with the managed
    /// muxer: the captions with their language, name and flags, the chapters, the title, the index in front, and
    /// the streamable profile judged on the way out when the request asks for it.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="ivfPath">The picture.</param>
    /// <param name="oggPath">The Vorbis sound as an Ogg file, or null.</param>
    /// <param name="packets">The Opus sound as packets, or null.</param>
    /// <returns>The muxer's summary.</returns>
    /// <exception cref="VideoAuthoringException">The streams could not be muxed.</exception>
    internal static MatroskaAuthoringResult MuxMatroska(
        VideoAuthoringRequest request,
        string ivfPath,
        string oggPath,
        MatroskaPacketAudioInput packets)
    {
        MatroskaAuthoringRequest muxRequest = new MatroskaAuthoringRequest
        {
            OutputPath = request.OutputPath,
            DocType = request.Container == AuthoringContainerFormat.Matroska ? MatroskaDocType.Matroska : MatroskaDocType.WebM,
            VideoIvfPath = ivfPath,
            VideoName = request.Video.TrackName,
            AudioOggPath = oggPath,
            PacketAudio = packets,
            AudioName = request.Audio.Name,
            AudioLanguage = request.Audio.Language,
            ChaptersPath = string.IsNullOrWhiteSpace(request.ChaptersPath) ? null : request.ChaptersPath,
            Title = string.IsNullOrEmpty(request.Title) ? null : request.Title,
            CuesToFront = request.CuesToFront,
            EvaluateProfile = request.ValidateProfile,
        };

        foreach (AuthoringCaptionInput caption in request.Captions)
        {
            muxRequest.Captions.Add(new MatroskaCaptionInput(caption.Path, caption.Language, caption.Name, caption.Flags));
        }

        try
        {
            return MatroskaMuxer.Write(muxRequest);
        }
        catch (Exception ex) when (ex is not VideoAuthoringException)
        {
            throw new VideoAuthoringException(
                "The encoded streams could not be muxed into '" + request.OutputPath + "': " + ex.Message,
                ex);
        }
    }
}
