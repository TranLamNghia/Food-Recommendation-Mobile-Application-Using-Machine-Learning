using Api.Abstractions;
using Api.Http;

namespace Api.Ml;

/// <summary>
/// What each kind of ML failure means to a caller: the status, the stable
/// code the app branches on, and the Vietnamese sentence a person reads.
///
/// <para>In the application layer because it decides nothing about HTTP —
/// it reads a <c>MlFailureKind</c> and states the answer. The web layer
/// has a three-line wrapper that puts the result into the §2.5 envelope
/// with a trace id. Keeping the table here is what lets a use case refuse
/// an ML failure without a reference to ASP.NET.</para>
/// </summary>
public static class MlFailureMapping
{
    public static UseCaseError ToUseCaseError(
        this MlFailure failure, int? foodsBeforeF1 = null)
        => failure.Kind switch
        {
            // ── The ML layer is not available ──
            //
            // All of these are `IsDegradable`, and they all now become the
            // same thing the user sees: try again later. They are still
            // separate kinds because they are not the same thing in the LOG
            // — a missing key and a 2 s timeout need different fixing.
            MlFailureKind.Disabled
                or MlFailureKind.Timeout
                or MlFailureKind.Unreachable
                or MlFailureKind.Unauthorized
                or MlFailureKind.NoActiveModel
                or MlFailureKind.ServerError
                or MlFailureKind.MalformedResponse
                => new UseCaseError(
                    503,
                    ErrorCode.MlUnavailable,
                    "Hệ thống gợi ý đang tạm thời không khả dụng. Vui lòng "
                    + "thử lại sau ít phút."),

            // ── The ML layer answered, and the answer is no ──
            //
            // The F1 safety layer removed every food. Retrying changes
            // nothing, so this must NOT read as "the system is having
            // trouble" — that would have the user tap again all afternoon.
            MlFailureKind.NoScoreableCandidate
                => new UseCaseError(
                    422,
                    ErrorCode.NoFeasiblePlan,
                    "Các điều kiện sức khỏe đã khai báo loại hết số món "
                    + (foodsBeforeF1 is null
                        ? "hiện có"
                        : $"trong {foodsBeforeF1} món hiện có")
                    + ", nên chưa dựng được thực đơn. Vui lòng kiểm tra lại "
                    + "phần khai báo bệnh lý và dị ứng, hoặc liên hệ hỗ trợ."),

            // Not enough usable swipes to build a preference vector — §8.2's
            // own `422`. The catalogue already has a code for it, and the
            // answer is an action the user can take.
            MlFailureKind.InsufficientSignals
                => new UseCaseError(
                    422,
                    ErrorCode.OnboardingInsufficient,
                    "Chưa đủ dữ liệu về sở thích để dựng hồ sơ. Vui lòng "
                    + "chọn thêm món ở bước khảo sát khẩu vị."),

            MlFailureKind.UserNotFound
                => new UseCaseError(
                    404,
                    ErrorCode.NotFound,
                    "Không tìm thấy người dùng."),

            // ── The user has a step to complete first ──
            //
            // `409` rather than the `422` the ML service used, because §7.6.1
            // and §7.6.2 already define the public answer, and §4 tells the
            // frontend what to do with it: send the user to the profile form.
            // Reporting either of these as ML_UNAVAILABLE would put the user
            // on a "try again later" screen that can never succeed.
            MlFailureKind.ProfileRequired
                => new UseCaseError(
                    409,
                    ErrorCode.ProfileRequired,
                    "Chưa khai báo hồ sơ sức khỏe, nên chưa tính được hạn "
                    + "mức năng lượng để dựng thực đơn."),

            MlFailureKind.OnboardingRequired
                => new UseCaseError(
                    409,
                    ErrorCode.OnboardingRequired,
                    "Hồ sơ sức khỏe chưa đủ để tính hạn mức năng lượng. Vui "
                    + "lòng mở lại phần khai báo hồ sơ và lưu lại."),

            // ── Everything else is a bug on this side ──
            //
            // `BadRequest` means this backend sent a body the ML service
            // refused; `DatasetNotFound` and `TrainingInProgress` belong to
            // the admin retrain path, which has to handle them itself rather
            // than reach this helper — §8.4 answers `409`, and telling an
            // administrator "lỗi máy chủ" when a training run is simply
            // already going would hide the real reason.
            //
            // A generic 500 on purpose: the detail stays in the log. Anything
            // more specific sent to the client would be describing this
            // project's internals to whoever asked.
            _ => new UseCaseError(
                500,
                ErrorCode.InternalError,
                "Lỗi máy chủ, vui lòng thử lại"),
        };

    /// <summary>
    /// Whether this failure should be logged as a fault of the system rather
    /// than as a normal answer.
    ///
    /// <para><see cref="MlFailureKind.NoScoreableCandidate"/> and
    /// <see cref="MlFailureKind.InsufficientSignals"/> are not faults: the
    /// system worked and the answer was no. Logging them as errors trains
    /// everyone to ignore the error log, which is how the ones that matter
    /// get missed.</para>
    /// </summary>
    public static bool IsSystemFault(this MlFailure failure)
        => failure.Kind is not (MlFailureKind.NoScoreableCandidate
            or MlFailureKind.InsufficientSignals
            or MlFailureKind.ProfileRequired
            or MlFailureKind.OnboardingRequired
            or MlFailureKind.UserNotFound);
}
