using Api.Abstractions;
using Api.Http;

namespace Api.Assistant;

/// <summary>
/// A recorded sentence — specification §7.12.2.
/// </summary>
///
/// <remarks>
/// Two model calls: speech to text, then exactly what a typed sentence gets.
/// One call doing both was measured and rejected, see
/// <c>docs/VOICE_AGENT_DESIGN.md</c>. The recording is held in memory for
/// the length of the request and stored nowhere.
/// </remarks>
public sealed class RunVoiceCommand(
    ISpeechToText speech,
    IAssistantQuota quota,
    AssistantFunctions functions,
    RunTextCommand commands)
{
    public async Task<UseCaseResult<TextCommandResponse>> HandleAsync(
        string uid, string? requestId, byte[] clip, CancellationToken ct,
        string? contextToken = null)
    {
        if (RunTextCommand.Normalise(requestId) is not { } id)
        {
            return RunTextCommand.BadRequestId;
        }
        if (clip.Length > VoiceClip.MaxBytes)
        {
            return UseCaseError.Invalid("audio", "Đoạn ghi âm quá dài");
        }
        if (VoiceClip.MimeOf(clip) is not { } mime)
        {
            return UseCaseError.Invalid(
                "audio", "Thiếu đoạn ghi âm, hoặc không phải WAV hay M4A");
        }

        // Before the model, as for text: two hearings of one recording can
        // differ, and a retry must not depend on the second.
        if (await functions.ReplayAsync(uid, id, ct) is { } done)
        {
            return done;
        }
        // One command, though it is two calls: the user said one thing.
        if (!quota.TryTake(uid))
        {
            return RunTextCommand.OutOfQuota;
        }

        if (await speech.TranscribeAsync(clip, mime, ct) is not { } heard)
        {
            return RunTextCommand.Unavailable;
        }
        heard = heard.Trim();
        if (heard.Length is 0 or > TextCommandRequest.MaxTextLength)
        {
            return new TextCommandResponse
            {
                RequestId = id,
                Status = AssistantStatus.ClarificationRequired,
                Message = heard.Length == 0
                    ? "Mình chưa nghe rõ. Bạn nói lại giúp nhé."
                    : "Câu lệnh hơi dài. Bạn nói ngắn lại giúp nhé.",
                Transcript = heard.Length == 0 ? null : heard,
            };
        }

        // Answering the assistant's own question needs no model: the
        // context says what was asked. It also halves the work — a voice
        // command normally makes two model calls, and this leaves only the
        // transcription that has already happened.
        var result =
            await commands.TryResumeAsync(uid, id, heard, contextToken, ct)
            ?? await commands.CarryOutAsync(uid, id, heard, ct);
        if (result.Value is { } answer)
        {
            answer.Transcript = heard;
        }
        return result;
    }
}
