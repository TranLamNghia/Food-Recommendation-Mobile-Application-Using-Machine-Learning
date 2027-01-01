using System.ComponentModel.DataAnnotations;
using Api.Admin;
using Api.Http;
using Api.Ml;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

namespace Api.Tests;

/// <summary>
/// §7.11.10 and §7.11.11 — the retraining loop, as an administrator reaches
/// it.
/// </summary>
///
/// <remarks>
/// <para>These two endpoints exist on the backend only because the ML
/// service is private: a scheduler outside Google Cloud is refused at the
/// platform gate, before any application code runs. So what matters here
/// is that the backend refuses the same things the ML service would, and
/// refuses them <b>at the call</b> — a job that fails on a background
/// thread minutes later has already answered <c>202</c>, and nobody is
/// still watching.</para>
/// </remarks>
public class AdminModelTests
{
    private static List<ValidationResult> Check(object request)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(
            request, new ValidationContext(request), results,
            validateAllProperties: true);
        return results;
    }

    // ── §7.11.10 — building the dataset ──────────────────────────────

    /// <summary>
    /// Every field optional, because a schedule should not have to invent
    /// a version name each run.
    /// </summary>
    [Fact]
    public void An_empty_build_request_is_valid()
        => Assert.Empty(Check(new AdminBuildDatasetRequest()));

    /// <summary>
    /// 15, not the column's 20. Training names its model
    /// `{algorithm}-{version}-{n}` into `ml_models.version`, also 20 wide,
    /// so a version that fills its own column overflows that one — inside
    /// a background thread, as a MySQL `Data too long` long after the 202.
    /// </summary>
    [Fact]
    public void A_version_of_fifteen_characters_passes()
        => Assert.Empty(
            Check(new AdminBuildDatasetRequest { Version = new string('x', 15) }));

    [Fact]
    public void A_version_of_sixteen_characters_is_refused()
    {
        var error = Assert.Single(
            Check(new AdminBuildDatasetRequest
            {
                Version = new string('x', 16),
            }));
        Assert.Contains("15", error.ErrorMessage);
    }

    [Theory]
    [InlineData("catalogue")]
    [InlineData("shown")]
    [InlineData(null)]
    public void The_two_negative_pools_and_nothing_pass(string? pool)
        => Assert.Empty(
            Check(new AdminBuildDatasetRequest { NegativePool = pool }));

    [Fact]
    public void An_unknown_negative_pool_is_refused_and_lists_the_real_ones()
    {
        var error = Assert.Single(
            Check(new AdminBuildDatasetRequest { NegativePool = "nowhere" }));
        Assert.Contains("catalogue", error.ErrorMessage);
        Assert.Contains("shown", error.ErrorMessage);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(10.1)]
    public void A_negative_ratio_outside_its_range_is_refused(double ratio)
        => Assert.NotEmpty(
            Check(new AdminBuildDatasetRequest { NegativeRatio = ratio }));

    [Theory]
    [InlineData(1)]
    [InlineData(21)]
    public void A_fold_count_outside_its_range_is_refused(int folds)
        => Assert.NotEmpty(
            Check(new AdminBuildDatasetRequest { Folds = folds }));

    // ── §7.11.11 — training ──────────────────────────────────────────

    /// <summary>
    /// No default dataset version, deliberately. One that quietly picked
    /// "the newest" would refit yesterday's rows every time a build
    /// failed, and report success for a run that learned nothing.
    /// </summary>
    [Fact]
    public void Training_without_a_dataset_version_is_refused()
    {
        var error = Assert.Single(Check(new AdminTrainRequest()));
        Assert.Equal("DatasetVersion", Assert.Single(error.MemberNames));
    }

    [Theory]
    [InlineData("logistic_regression")]
    [InlineData("random_forest")]
    [InlineData("gradient_boosting")]
    [InlineData(null)]
    public void Each_algorithm_ml_train_implements_passes(string? algorithm)
        => Assert.Empty(Check(new AdminTrainRequest
        {
            DatasetVersion = "v1",
            Algorithm = algorithm,
        }));

    [Fact]
    public void An_unknown_algorithm_is_refused_and_lists_the_real_ones()
    {
        var error = Assert.Single(Check(new AdminTrainRequest
        {
            DatasetVersion = "v1",
            Algorithm = "xgboost",
        }));
        foreach (var known in MlAlgorithm.All)
        {
            Assert.Contains(known, error.ErrorMessage);
        }
    }

    /// <summary>
    /// The DTO's constants and the ML client's must be the same list. Two
    /// hand-typed copies drift, and the drift shows up as a request the
    /// backend accepts and the ML service rejects.
    /// </summary>
    [Fact]
    public void The_algorithm_names_match_what_the_ml_client_sends()
    {
        Assert.Equal(
            ["logistic_regression", "random_forest", "gradient_boosting"],
            MlAlgorithm.All);
        Assert.Equal(["catalogue", "shown"], MlNegativePool.All);
    }

    /// <summary>
    /// `gradient_boosting` is the default on both sides. If the DTO's
    /// default and the contract's ever differ, an omitted algorithm trains
    /// a different model than the specification says it does.
    /// </summary>
    [Fact]
    public void The_default_algorithm_is_the_same_on_both_sides()
        => Assert.Equal(
            MlAlgorithm.GradientBoosting,
            new MlTrainRequest { DatasetVersion = "v1" }.Algorithm);

    /// <summary>
    /// A new model does not go live because training finished. It goes
    /// live after `ml/training/evaluate.py` has something to say about it.
    /// </summary>
    [Fact]
    public void A_trained_model_is_not_activated_unless_asked()
    {
        Assert.False(new AdminTrainRequest { DatasetVersion = "v1" }
            .Activate ?? false);
        Assert.False(new MlTrainRequest { DatasetVersion = "v1" }.Activate);
    }

    // ── What the administrator is told when the ML service says no ──

    /// <summary>
    /// A controller whose ML service answers nothing but <paramref
    /// name="kind"/>.
    /// </summary>
    private static AdminModelController Refusing(MlFailureKind kind)
        => new(
            AssistantTests.Stub.Of<IMlClient>((m, _) => m switch
            {
                nameof(IMlClient.BuildDatasetAsync) => Task.FromResult(
                    MlResult<MlBuildDatasetResponse>.Fail(kind, null, null, "x")),
                nameof(IMlClient.TrainAsync) => Task.FromResult(
                    MlResult<MlTrainResponse>.Fail(kind, null, null, "x")),
                _ => throw new NotSupportedException(m),
            }),
            NullLogger<AdminModelController>.Instance)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext(),
            },
        };

    private static (int Status, string Message) Read(IActionResult got)
    {
        var result = Assert.IsAssignableFrom<ObjectResult>(got);
        var problem = Assert.IsType<ApiError>(result.Value);
        return (result.StatusCode ?? 0, problem.Error.Message);
    }

    /// <summary>
    /// Both jobs share one lock on the ML service, so starting the second
    /// too early is an ordinary, expected answer — §7.11.10 and §7.11.11
    /// both list <c>409</c>.
    ///
    /// <para>It used to arrive as <c>500 Lỗi máy chủ, vui lòng thử lại</c>:
    /// <c>MlFailure.ToUseCaseError</c> does not map this kind, on purpose,
    /// and nothing in this controller mapped it either. An administrator
    /// who pressed the second button a moment too early was told the server
    /// was broken. Found by driving the console against a live ML
    /// service.</para>
    /// </summary>
    [Fact]
    public async Task A_job_already_running_is_reported_as_a_conflict()
    {
        foreach (var got in new IActionResult[]
                 {
                     await Refusing(MlFailureKind.TrainingInProgress)
                         .BuildDataset(new AdminBuildDatasetRequest()),
                     await Refusing(MlFailureKind.TrainingInProgress)
                         .Train(new AdminTrainRequest { DatasetVersion = "v1" }),
                 })
        {
            var (status, message) = Read(got);
            Assert.Equal(409, status);
            Assert.Contains("đợi nó xong", message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Lỗi máy chủ", message);
        }
    }

    /// <summary>
    /// Training names a version that has to exist. §7.11.11 lists
    /// <c>404</c>, and the answer says which button to press first.
    /// </summary>
    [Fact]
    public async Task An_unknown_dataset_version_is_a_404_that_says_what_to_do()
    {
        var (status, message) = Read(
            await Refusing(MlFailureKind.DatasetNotFound)
                .Train(new AdminTrainRequest { DatasetVersion = "không-có" }));

        Assert.Equal(404, status);
        Assert.Contains("Dựng lại tập huấn luyện trước", message);
    }

    /// <summary>
    /// Everything else still goes through the shared mapping — this method
    /// owns two answers, not all of them.
    /// </summary>
    [Fact]
    public async Task An_unreachable_service_is_still_the_shared_503()
    {
        var (status, _) = Read(
            await Refusing(MlFailureKind.Unreachable)
                .BuildDataset(new AdminBuildDatasetRequest()));

        Assert.Equal(503, status);
    }
}
