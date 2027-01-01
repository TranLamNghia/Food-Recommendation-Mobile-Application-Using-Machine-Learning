using Api.Shared;
using Api.Http;
using Api.Ml;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Admin;

/// <summary>
/// The retraining loop, reachable by an administrator — §7.11.10 and
/// §7.11.11.
///
/// <para>Both actions already existed on the ML service (§8.3, §8.4). They
/// are repeated here for one reason: <b>the ML service is private.</b> It
/// runs with <c>--no-allow-unauthenticated</c>, so only the backend's
/// service account may call it, and a scheduler living outside Google
/// Cloud is refused at the gate — a 403 produced by the platform, before
/// any application code runs, which looks nothing like a permission
/// problem inside the system.</para>
///
/// <para>The alternative was a service-account key file handed to the
/// scheduler. That is a long-lived credential for a project whose
/// repository is public, and it would have been a second way of proving
/// who you are alongside the admin JWT that already works. These two
/// endpoints need no new kind of secret: an administrator signs in the way
/// administrators already sign in, and the ML service stays shut.</para>
///
/// <para><b>Order matters, and so does waiting.</b> Training fits a model
/// to a <c>dataset_version</c> that already exists. Call §7.11.11 on its
/// own and it refits the same frozen rows — every rating collected since
/// the last build stays invisible, the run costs the same, and nothing
/// reports that nothing was learned. Build first, wait for it, then train.
/// Both answer <c>202</c> and work on a background thread, and the ML
/// service holds <b>one lock across both</b>, so calling them back to back
/// answers <c>409</c>.</para>
/// </summary>
[ApiController]
[Route("api/v1/admin/models")]
[Authorize]
[AdminOnly]
public sealed class AdminModelController(
    IMlClient ml, ILogger<AdminModelController> log) : ApiController
{
    /// <summary>
    /// §7.11.10 — rebuild <c>ml_training_samples</c> from every signal now
    /// in the database.
    /// </summary>
    [HttpPost("dataset")]
    public async Task<IActionResult> BuildDataset(
        AdminBuildDatasetRequest? req, CancellationToken ct = default)
    {
        req ??= new AdminBuildDatasetRequest();

        var result = await ml.BuildDatasetAsync(
            new MlBuildDatasetRequest
            {
                Version = string.IsNullOrWhiteSpace(req.Version)
                    ? null
                    : req.Version.Trim(),
                NegativeRatio = req.NegativeRatio ?? 0.5,
                NegativePool = req.NegativePool ?? MlNegativePool.Catalogue,
                Folds = req.Folds ?? 5,
                Seed = req.Seed ?? 42,
            },
            ct);

        if (!result.Ok)
        {
            return Explain(result.Failure!);
        }

        // Logged at Information, with the version. This is the thread a
        // person pulls on months later when `ml_evaluations` disagrees with
        // what they remember: which build produced the rows a model was
        // fitted to, and when.
        log.LogInformation(
            "Dataset build {JobId} started by {User}, writing "
            + "dataset_version {Version}.",
            result.Value!.JobId, User.Identity?.Name ?? "admin",
            result.Value!.DatasetVersion);

        return Accepted(result.Value);
    }

    /// <summary>
    /// §7.11.11 — fit a model to a dataset version that already exists.
    /// </summary>
    [HttpPost("train")]
    public async Task<IActionResult> Train(
        AdminTrainRequest req, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(req.DatasetVersion))
        {
            return Invalid(
                "datasetVersion",
                "Thiếu phiên bản tập huấn luyện. Gọi "
                + "POST /admin/models/dataset trước để tạo.");
        }

        var result = await ml.TrainAsync(
            new MlTrainRequest
            {
                DatasetVersion = req.DatasetVersion.Trim(),
                Algorithm = req.Algorithm ?? MlAlgorithm.GradientBoosting,
                Activate = req.Activate ?? false,
            },
            ct);

        if (!result.Ok)
        {
            return Explain(result.Failure!);
        }

        log.LogInformation(
            "Training {JobId} started by {User} on dataset_version "
            + "{Version}, algorithm {Algorithm}, activate {Activate}.",
            result.Value!.JobId, User.Identity?.Name ?? "admin",
            req.DatasetVersion, req.Algorithm ?? MlAlgorithm.GradientBoosting,
            req.Activate ?? false);

        return Accepted(result.Value);
    }

    /// <summary>
    /// The two answers this path owns; everything else handed on.
    ///
    /// <para><c>MlFailure.ToUseCaseError</c> deliberately does NOT map these
    /// two — its own comment says they "belong to the admin retrain path,
    /// which has to handle them itself". Until this method existed, nothing
    /// did: both arrived as the generic <c>500 Lỗi máy chủ</c>, so an
    /// administrator who pressed the second button a moment too early was
    /// told the server was broken rather than that the first job was still
    /// running. Found by driving the console against a live ML service.
    /// §7.11.10 and §7.11.11 both list <c>409</c>; training also lists
    /// <c>404</c>.</para>
    /// </summary>
    private ObjectResult Explain(MlFailure failure) => failure.Kind switch
    {
        // One lock across both jobs.
        MlFailureKind.TrainingInProgress => ApiProblem.Make(
            409, ErrorCode.RequestInProgress,
            "Dịch vụ ML đang chạy một việc khác. Đợi nó xong rồi thử lại — "
            + "dựng tập huấn luyện và huấn luyện dùng chung một khóa.",
            HttpContext.TraceIdentifier),

        MlFailureKind.DatasetNotFound => ApiProblem.Make(
            404, ErrorCode.NotFound,
            "Không có tập huấn luyện nào mang phiên bản đó. Dựng lại tập "
            + "huấn luyện trước, đợi xong, rồi huấn luyện trên phiên bản nó trả về.",
            HttpContext.TraceIdentifier),

        _ => failure.ToActionResult(HttpContext.TraceIdentifier),
    };
}
