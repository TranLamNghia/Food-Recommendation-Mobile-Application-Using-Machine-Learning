namespace Api.Assistant;

/// <summary>What a recording has to be before it is sent anywhere.</summary>
public static class VoiceClip
{
    /// <summary>
    /// Thirty seconds of the 16 kHz WAV the app sends is under 1 MB. This is
    /// a ceiling on abuse, not on speech.
    /// </summary>
    public const int MaxBytes = 2 * 1024 * 1024;

    /// <summary>
    /// The type read from the file's first bytes, or <c>null</c> for one not
    /// accepted. Never from the client's header, which is only a claim: the
    /// two formats here are the two that were tried against the model.
    /// </summary>
    public static string? MimeOf(ReadOnlySpan<byte> clip)
    {
        if (clip.Length < 12)
        {
            return null;
        }
        if (clip[..4].SequenceEqual("RIFF"u8) && clip[8..12].SequenceEqual("WAVE"u8))
        {
            return "audio/wav";
        }
        return clip[4..8].SequenceEqual("ftyp"u8) ? "audio/m4a" : null;
    }
}
