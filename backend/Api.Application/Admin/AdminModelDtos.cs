using System.ComponentModel.DataAnnotations;
using Api.Ml;

namespace Api.Admin;

/// <summary>§7.11.10 — every field optional.</summary>
public sealed class AdminBuildDatasetRequest
{
    /// <summary>
    /// At most <b>15</b> characters, not the column's 20.
    ///
    /// <para>Training names its model <c>{algorithm}-{version}-{n}</c> into
    /// <c>ml_models.version</c>, which is also 20 wide. A version that
    /// fills its own column overflows that one — and it does so inside a
    /// background thread, long after this call answered <c>202</c>, as a
    /// MySQL <c>Data too long</c> nobody is watching for. Refused here
    /// instead.</para>
    ///
    /// <para>Omitted means the ML service names it for the minute, which
    /// is what a schedule wants: a fresh frozen version each run, and no
    /// name to invent.</para>
    /// </summary>
    [StringLength(15, MinimumLength = 1,
        ErrorMessage = "Phiên bản tập huấn luyện tối đa 15 ký tự, để chừa "
                       + "chỗ cho tên mô hình sinh ra từ nó")]
    public string? Version { get; init; }

    /// <summary>
    /// Random negatives per person, as a ratio of that person's signal
    /// count. A model trained only on what people reacted to learns that
    /// everything is worth suggesting.
    /// </summary>
    [Range(0.0, 10.0, ErrorMessage = "Tỷ lệ mẫu âm từ 0 đến 10")]
    public double? NegativeRatio { get; init; }

    /// <summary><c>catalogue</c> | <c>shown</c>.</summary>
    [InMlNegativePool]
    public string? NegativePool { get; init; }

    [Range(2, 20, ErrorMessage = "Số fold từ 2 đến 20")]
    public int? Folds { get; init; }

    public int? Seed { get; init; }
}

/// <summary>§7.11.11.</summary>
public sealed class AdminTrainRequest
{
    /// <summary>
    /// Which frozen dataset to fit. There is no default on purpose: a
    /// train call that quietly picked "the newest" would refit yesterday's
    /// rows whenever a build failed, and report success.
    /// </summary>
    [Required(ErrorMessage = "Thiếu phiên bản tập huấn luyện")]
    public string? DatasetVersion { get; init; }

    /// <summary>One of <see cref="MlAlgorithm.All"/>.</summary>
    [InMlAlgorithm]
    public string? Algorithm { get; init; }

    /// <summary>
    /// Whether the new model goes live at once. Defaults to <c>false</c>:
    /// a model becomes active after <c>ml/training/evaluate.py</c> has something to
    /// say about it, not because training finished.
    /// </summary>
    public bool? Activate { get; init; }
}

/// <summary>Validates against <see cref="MlAlgorithm.All"/>.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class InMlAlgorithmAttribute : ValidationAttribute
{
    public override bool IsValid(object? value)
    {
        if (value is not string s || string.IsNullOrWhiteSpace(s))
        {
            return true;
        }

        if (MlAlgorithm.All.Contains(s))
        {
            return true;
        }

        ErrorMessage = "Thuật toán phải là một trong: "
                       + string.Join(", ", MlAlgorithm.All);
        return false;
    }
}

/// <summary>Validates against <see cref="MlNegativePool.All"/>.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class InMlNegativePoolAttribute : ValidationAttribute
{
    public override bool IsValid(object? value)
    {
        if (value is not string s || string.IsNullOrWhiteSpace(s))
        {
            return true;
        }

        if (MlNegativePool.All.Contains(s))
        {
            return true;
        }

        ErrorMessage = "Nguồn mẫu âm phải là một trong: "
                       + string.Join(", ", MlNegativePool.All);
        return false;
    }
}
