using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using CodeBrix.VideoPlayback.Authoring.Captions;
using CodeBrix.VideoPlayback.Authoring.Encoding;
using CodeBrix.VideoPlayback.Containers;
using CodeBrix.VideoPlayback.Containers.Cbv;

namespace CodeBrix.VideoPlayback.Authoring.Internal;

/// <summary>
/// The rules of the three flavours that are judged from the request alone - every refusal that happens before
/// anything runs, the Mode1 sound refusals of the in-process path, the alpha decision and the notes that go with
/// them - in ONE place, shared by <see cref="CbvAuthor" /> (file-fed) and the live writer.
/// </summary>
internal static class AuthoringRules
{
    /// <summary>True when a run encodes sound: asked for, and not ruled out by the master flavour's Silent flag.</summary>
    /// <param name="request">The request.</param>
    /// <returns>True when there is an audio pass.</returns>
    internal static bool EncodesSound(VideoAuthoringRequest request) => request.Audio.Include && !request.Audio.Silent;

    /// <summary>
    /// Checks a request against every flavour rule that can be judged before anything runs - the refusals the
    /// file-fed entry points and the live writer share.
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="forRunning">True for a real run: the files the request names must exist.</param>
    /// <param name="fromSourceFile">
    /// True when the request authors from <c>SourcePath</c> (the file-fed entry points); false for the live writer,
    /// whose frames and samples arrive through calls.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="request" /> is null.</exception>
    /// <exception cref="VideoAuthoringException">The request breaks a rule; the message names it.</exception>
    internal static void Validate(VideoAuthoringRequest request, bool forRunning, bool fromSourceFile)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));

        if (fromSourceFile && string.IsNullOrWhiteSpace(request.SourcePath))
        {
            throw new VideoAuthoringException("The request states no source file to encode from.");
        }

        if (string.IsNullOrWhiteSpace(request.OutputPath))
        {
            throw new VideoAuthoringException("The request states no output path to write to.");
        }

        // SILENT IS A MASTER-FILE FLAG. Only the master flavour's bespoke container has a header flag to carry it;
        // a WebM-profile or bespoke (Mode2) file without sound is authored with Audio.Include = false.
        if (request.Audio.Silent && request.Flavour != VideoAuthoringFlavour.Master)
        {
            throw new VideoAuthoringException(
                "Audio.Silent is a master-file flag: it is carried by the master ('.cbvmaster', Mode3) container's "
                + "header, and the " + (request.Flavour == VideoAuthoringFlavour.Bespoke
                    ? "bespoke (Mode2)"
                    : "WebM-profile (Mode1)")
                + " flavour has no field for it. Set Audio.Include to false for a file without sound, or author "
                + "VideoAuthoringFlavour.Master.");
        }

        // TEN BITS IS A MASTER-FILE SETTING. The WebM-profile (Mode1) and bespoke (Mode2) files are 8-bit 4:2:0 by
        // decision - the profile every player decodes without a conversion.
        if (request.Video.BitDepth != AuthoringVideoSettings.DefaultBitDepth && request.Flavour != VideoAuthoringFlavour.Master)
        {
            throw new VideoAuthoringException(
                "Video.BitDepth = " + request.Video.BitDepth.ToString(CultureInfo.InvariantCulture) + " is a master-file "
                + "setting: the " + (request.Flavour == VideoAuthoringFlavour.Bespoke
                    ? "bespoke (Mode2) '.cbv'"
                    : "WebM-profile (Mode1)")
                + " flavour is 8-bit 4:2:0 by decision, the profile every player decodes without a conversion. Set "
                + "Video.BitDepth to 8, or author VideoAuthoringFlavour.Master ('.cbvmaster') for a 10-bit file.");
        }

        if (fromSourceFile && forRunning && !File.Exists(request.SourcePath))
        {
            throw new VideoAuthoringException("There is no source file at '" + request.SourcePath + "'.");
        }

        string audioEncoder = EncodesSound(request)
            ? FFmpegVocabulary.AudioEncoderNameFor(request.Audio.Codec, request.Flavour)
            : null;

        bool opus = string.Equals(audioEncoder, AuthoringEncoderNames.LibOpus, StringComparison.Ordinal);
        bool flac = string.Equals(audioEncoder, AuthoringEncoderNames.Flac, StringComparison.Ordinal);

        // THE MASTER FILE'S SOUND IS LOSSLESS. FLAC is its only codec, and FLAC is refused everywhere else:
        // the WebM profile and the bespoke Mode2 file promise Opus or Vorbis to every player, and a FLAC track
        // needs a CodeBrix.Audio.Core with FLAC packet support on the playing machine.
        if (EncodesSound(request) && request.Flavour == VideoAuthoringFlavour.Master && !flac)
        {
            throw new VideoAuthoringException(
                "The request asks for " + audioEncoder + " audio in a master ('.cbvmaster') file. A master file's "
                + "sound is lossless: FLAC is the only codec it carries. Leave Audio.Codec at Default or set it to "
                + "AuthoringAudioCodec.Flac, or author VideoAuthoringFlavour.Bespoke for Vorbis.");
        }

        if (EncodesSound(request) && request.Flavour != VideoAuthoringFlavour.Master && flac)
        {
            throw new VideoAuthoringException(
                "The request asks for FLAC audio in a " + (request.Flavour == VideoAuthoringFlavour.Bespoke
                    ? "bespoke (Mode2)"
                    : "WebM-profile (Mode1)")
                + " file. FLAC is carried only by the master flavour (VideoAuthoringFlavour.Master, '.cbvmaster'); "
                + "this flavour promises Opus or Vorbis to every player.");
        }

        // THE BESPOKE FILE'S REASON TO EXIST. A ".cbv" in the bespoke flavour must play with
        // CodeBrix.VideoPlayback - whose CodeBrix.Audio dependency has Vorbis built in - plus a video decoder
        // package, and nothing else. Opus would need a third package on the playing machine, so it never goes
        // into a bespoke file through this surface. This refusal is UNCONDITIONAL: it is not what
        // RequireNoExtraPlaybackPackages is for, and that switch stays what it was - an opt-in for
        // WebM-profile authors who want Vorbis-only output. Opus itself is fully supported, and is the
        // default, in the WebM-profile flavour.
        if (opus && request.Flavour == VideoAuthoringFlavour.Bespoke)
        {
            throw new VideoAuthoringException(
                "The request asks for Opus audio in a bespoke '.cbv' file. A bespoke file has to play with "
                + "CodeBrix.VideoPlayback and a video decoder package and NOTHING else, and Opus needs the "
                + "application to reference CodeBrix.Audio.Opus and call CodeBrixAudioOpus.Register(); Vorbis "
                + "plays with the core package alone. Choose AuthoringAudioCodec.LibVorbis, which is what the "
                + "bespoke flavour uses by default, or author VideoAuthoringFlavour.WebMProfile, where Opus is "
                + "the default and is fully supported.");
        }

        if (EncodesSound(request) && request.RequireNoExtraPlaybackPackages && opus)
        {
            throw new VideoAuthoringException(
                "The request asks for Opus audio and also asks that the finished file need no extra package to "
                + "play. Opus needs the application to reference CodeBrix.Audio.Opus and call "
                + "CodeBrixAudioOpus.Register(); Vorbis needs neither. Choose AuthoringAudioCodec.LibVorbis, or "
                + "clear RequireNoExtraPlaybackPackages.");
        }

        // libvorbis opens only inside a BAND of bit rates that depends on BOTH the sample rate and the
        // channel count, and it refuses at setup - so a request naming a bit rate outside that band would die
        // part-way through the encode with FFmpeg's own message. The bands are measured rather than assumed;
        // see VorbisBitrateBands. Above 48 kHz the bit-rate mode mostly does not open at all, which is the
        // third refusal below. The quality path is untouched by every one of them: -q:a has no band.
        if (EncodesSound(request)
            && !request.Audio.VorbisQuality.HasValue
            && string.Equals(audioEncoder, AuthoringEncoderNames.LibVorbis, StringComparison.Ordinal)
            && VorbisBitrateBands.TryGetBand(
                request.Audio.SampleRateHz, request.Audio.Channels, out int floor, out int ceiling))
        {
            string asked = request.Audio.BitrateKilobitsPerSecond.ToString(CultureInfo.InvariantCulture);
            string rate = request.Audio.SampleRateHz.ToString(CultureInfo.InvariantCulture);
            string channels = request.Audio.Channels.ToString(CultureInfo.InvariantCulture);

            if (floor == 0)
            {
                // Measured, and libvorbis accepted no bit rate whatsoever there. This is a statement about
                // the SAMPLE RATE rather than about the number asked for, so the message says so and does not
                // suggest a different bit rate - there isn't one.
                throw new VideoAuthoringException(
                    "The request asks libvorbis for " + asked + " kbit/s at " + rate + " Hz in " + channels
                    + " channel(s), and libvorbis's bit-rate mode does not open at that sample rate at all - "
                    + "no bit rate in this library's whole range was accepted there - so the encode would fail "
                    + "as the encoder was being set up. Set VorbisQuality to rate-control by quality instead, "
                    + "which does open at every sample rate measured, or choose a sample rate of 48000 Hz or "
                    + "below.");
            }

            if (request.Audio.BitrateKilobitsPerSecond < floor)
            {
                throw new VideoAuthoringException(
                    "The request asks libvorbis for " + asked + " kbit/s at " + rate + " Hz in " + channels
                    + " channel(s), and libvorbis will not open below "
                    + floor.ToString(CultureInfo.InvariantCulture)
                    + " kbit/s for that rate and channel count - the encode would fail as the encoder was being "
                    + "set up. Ask for " + floor.ToString(CultureInfo.InvariantCulture)
                    + " kbit/s or more, set VorbisQuality to rate-control by quality instead, which has no such "
                    + "floor, or use fewer channels.");
            }

            if (request.Audio.BitrateKilobitsPerSecond > ceiling)
            {
                throw new VideoAuthoringException(
                    "The request asks libvorbis for " + asked + " kbit/s at " + rate + " Hz in " + channels
                    + " channel(s), and libvorbis opens only between "
                    + floor.ToString(CultureInfo.InvariantCulture) + " and "
                    + ceiling.ToString(CultureInfo.InvariantCulture)
                    + " kbit/s for that rate and channel count - the encode would fail as the encoder was being "
                    + "set up. Ask for " + ceiling.ToString(CultureInfo.InvariantCulture)
                    + " kbit/s or less, set VorbisQuality to rate-control by quality instead, which has no such "
                    + "ceiling, or use a higher sample rate.");
            }
        }

        if (request.Audio.Language != null
            && request.Audio.Language.Length > 0
            && !BcpLanguageTag.IsWellFormed(request.Audio.Language))
        {
            throw new VideoAuthoringException(
                "'" + request.Audio.Language + "' is not a well-formed BCP 47 language tag for the audio track. "
                + "A tag looks like 'en', 'en-GB' or 'zh-Hant-TW' - letters and digits separated by hyphens, "
                + "never an underscore.");
        }

        for (int i = 0; i < request.Captions.Count; i++)
        {
            AuthoringCaptionInput caption = request.Captions[i];

            if (caption == null)
            {
                throw new VideoAuthoringException(
                    "Caption track " + i.ToString(CultureInfo.InvariantCulture) + " is null.");
            }

            if (caption.Language.Length == 0 || !BcpLanguageTag.IsWellFormed(caption.Language))
            {
                throw new VideoAuthoringException(
                    "Caption track " + i.ToString(CultureInfo.InvariantCulture) + " ('" + caption.Path + "') has "
                    + (caption.Language.Length == 0 ? "no language tag" : "the language tag '" + caption.Language + "'")
                    + ". Every caption track needs a well-formed BCP 47 tag - 'en', 'en-GB', 'zh-Hant-TW' - "
                    + "because that is how a player's subtitle menu names it.");
            }

            if (request.Flavour == VideoAuthoringFlavour.WebMProfile && !caption.IsWebVtt)
            {
                throw new VideoAuthoringException(
                    "Caption track " + i.ToString(CultureInfo.InvariantCulture) + " ('" + caption.Path + "') is not "
                    + "a '.vtt' file. The WebM-profile flavour copies caption tracks into the container "
                    + "unaltered, and a WebM document carries WebVTT only. Convert it, or author the bespoke "
                    + "flavour, which reads SubRip too.");
            }

            if (forRunning && !File.Exists(caption.Path))
            {
                throw new VideoAuthoringException("There is no caption file at '" + caption.Path + "'.");
            }
        }

        if (forRunning
            && !string.IsNullOrWhiteSpace(request.ChaptersPath)
            && !File.Exists(request.ChaptersPath))
        {
            throw new VideoAuthoringException("There is no chapter file at '" + request.ChaptersPath + "'.");
        }
    }

    // MODE1 IS WEBM WITH OPUS. The in-process WebM-profile path writes Opus in a WebM document and nothing else;
    // a Matroska document (Container = Matroska) takes what the FFmpeg path takes there - Opus or Vorbis. The
    // in-process Opus encoder codes mono and stereo only (channel mapping family 0), where libopus through FFmpeg
    // also codes surround. Both refusals name the way round them. FLAC was refused before this point already.
    /// <summary>Refuses the sound an in-process WebM-profile (Mode1) file cannot carry.</summary>
    /// <param name="request">The request.</param>
    /// <exception cref="VideoAuthoringException">Vorbis in a WebM document, or Opus in more than two channels.</exception>
    internal static void RefuseInProcessWebMSound(VideoAuthoringRequest request)
    {
        if (!request.Audio.Include) return;

        bool opus = InProcessAuthoring.IsOpus(request);
        if (!opus && request.Container == AuthoringContainerFormat.WebM)
        {
            throw new VideoAuthoringException(
                "The request asks for Vorbis audio in a WebM-profile (Mode1) file encoded in process. Mode1 is WebM "
                + "with Opus, and the in-process path writes exactly that: leave Audio.Codec at Default or set it to "
                + "AuthoringAudioCodec.LibOpus, set Container to AuthoringContainerFormat.Matroska for Vorbis in a "
                + "Matroska document, or author through FFmpeg (Video.Encoder LibSvtAv1 or LibAomAv1 on a machine "
                + "with ffmpeg).");
        }

        if (opus && request.Audio.Channels > InProcessAuthoring.MaximumOpusChannels)
        {
            throw new VideoAuthoringException(
                "The request asks for Opus audio in " + request.Audio.Channels.ToString(CultureInfo.InvariantCulture)
                + " channels encoded in process, and the in-process Opus encoder codes mono and stereo only. Set "
                + "Audio.Channels to 1 or 2, or author through FFmpeg (Video.Encoder LibSvtAv1 or LibAomAv1 on a "
                + "machine with ffmpeg), whose libopus codes surround.");
        }
    }

    // The bespoke container (Mode2 and the Mode3 master) has chapter titles but no file title, and the format is
    // not changed for it - so a Title asked of either flavour is said to be dropped rather than silently lost.
    /// <summary>Notes that a Title asked of the bespoke or master flavour has nowhere to go.</summary>
    /// <param name="request">The request.</param>
    /// <param name="notes">The run's notes.</param>
    internal static void NoteTitleWithoutField(VideoAuthoringRequest request, IList<string> notes)
    {
        if (string.IsNullOrEmpty(request.Title) || request.Flavour == VideoAuthoringFlavour.WebMProfile) return;

        notes.Add(
            "Title has no field in the bespoke container: the " + (request.Flavour == VideoAuthoringFlavour.Master
                ? "master (Mode3)"
                : "bespoke (Mode2)")
            + " file carries chapter titles but no file title, so Title '" + request.Title + "' was NOT written. "
            + "The WebM-profile flavour writes it.");
    }

    /// <summary>What a run that wrote a file failing the streamable profile says.</summary>
    /// <param name="path">The file.</param>
    /// <param name="profile">The report.</param>
    /// <returns>The message, naming every failed rule.</returns>
    internal static string ProfileFailureMessage(string path, StreamableProfileReport profile)
    {
        List<string> failures = new List<string>();
        foreach (StreamableProfileRule rule in profile.FailedRules()) failures.Add(rule.ToString());

        return "'" + path + "' was written but does not pass the streamable profile: "
            + string.Join("; ", failures)
            + ". Set FailWhenProfileFails to false to author a file that deliberately misses a rule.";
    }

    /// <summary>Notes that a master file's name does not end in the conventional extension.</summary>
    /// <param name="request">The request.</param>
    /// <param name="notes">The run's notes.</param>
    internal static void NoteMasterExtension(VideoAuthoringRequest request, IList<string> notes)
    {
        if (string.Equals(
                Path.GetExtension(request.OutputPath), CbvFormat.MasterFileExtension, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        notes.Add(
            "the output is a master (Mode3) file and its name does not end in '" + CbvFormat.MasterFileExtension
            + "'. Readers sniff the content, so it plays either way; the extension is the convention.");
    }

    /// <summary>Notes the even-size crop of an odd-sized picture, with the file-fed advice.</summary>
    /// <param name="picture">What the video pass wrote.</param>
    /// <param name="notes">The run's notes.</param>
    internal static void NoteCrop(VideoPassResult picture, IList<string> notes)
    {
        string note = InProcessAuthoring.DescribeCrop(picture.Info.Width, picture.Info.Height);
        if (note != null) notes.Add(note);
    }

    /// <summary>Notes that a 10-bit master of an 8-bit picture was widened, not improved.</summary>
    /// <param name="request">The request.</param>
    /// <param name="picture">What the video pass wrote.</param>
    /// <param name="notes">The run's notes.</param>
    internal static void NoteWidenedPicture(VideoAuthoringRequest request, VideoPassResult picture, IList<string> notes)
    {
        if (request.Video.BitDepth <= 8) return;

        int sourceDepth = picture.Info.SourceBitDepth;
        if (!picture.Widened && (sourceDepth <= 0 || sourceDepth >= request.Video.BitDepth)) return;

        notes.Add(
            "the source's picture is " + (sourceDepth > 0 ? sourceDepth.ToString(CultureInfo.InvariantCulture) : "8")
            + "-bit and was WIDENED to " + request.Video.BitDepth.ToString(CultureInfo.InvariantCulture)
            + " bits for this master" + (picture.Widened
                ? " here (picture value << 2, alpha value << 2 | value >> 6 so fully opaque stays 1023)"
                : " by the engine")
            + "; a 10-bit file of an 8-bit picture holds nothing an 8-bit master would not.");
    }

    /// <summary>
    /// Decides whether a master file carries an alpha plane, and notes why when it does not.
    /// </summary>
    /// <param name="mode">What the request asked for.</param>
    /// <param name="sourceHasAlpha">Whether the source's picture has an alpha channel.</param>
    /// <param name="deliversAlpha">Whether whatever hands the frames over can deliver that channel.</param>
    /// <param name="deliveredBy">Who hands the frames over, for the messages: the engine's name.</param>
    /// <param name="sourceWithoutAlpha">
    /// How the note names the source when it has no alpha, for example <c>the source's pixel format 'yuv420p'</c>.
    /// </param>
    /// <param name="notes">The run's notes.</param>
    /// <returns>True when the file carries an alpha plane.</returns>
    /// <exception cref="VideoAuthoringException">Include on a source whose alpha cannot be delivered.</exception>
    internal static bool ResolveAlpha(
        AuthoringAlphaMode mode,
        bool sourceHasAlpha,
        bool deliversAlpha,
        string deliveredBy,
        string sourceWithoutAlpha,
        IList<string> notes)
    {
        switch (mode)
        {
            case AuthoringAlphaMode.Include:
                if (sourceHasAlpha && !deliversAlpha)
                {
                    throw new VideoAuthoringException(
                        "The request includes the source's alpha channel, and the '" + deliveredBy + "' engine cannot "
                        + "deliver an alpha plane, so the plane would come out fully opaque. Author on an engine that "
                        + "can, or set Video.Alpha to Exclude.");
                }

                return true;

            case AuthoringAlphaMode.Exclude:
                return false;
        }

        if (!sourceHasAlpha)
        {
            notes.Add(
                sourceWithoutAlpha + " has no alpha channel, so no alpha "
                + "plane was written and the file plays as an opaque picture. Set Video.Alpha to Include to carry a "
                + "fully opaque plane regardless.");
            return false;
        }

        if (!deliversAlpha)
        {
            notes.Add(
                "the source has an alpha channel and the '" + deliveredBy + "' engine cannot deliver it, so no alpha "
                + "plane was written and the file plays as an opaque picture.");
            return false;
        }

        return true;
    }
}
