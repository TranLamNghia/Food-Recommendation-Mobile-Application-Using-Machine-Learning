using Api.Abstractions;
using Api.Entities;
using Api.Http;
using Api.Nutrition;
using Api.Planning;
using Api.Progress;
using Api.Time;

namespace Api.Profile;

/// <summary>Read my profile — specification §7.2.1.</summary>
public sealed class GetProfile(IProfileRepository profiles)
{
    public async Task<UseCaseResult<ProfileResponse>> HandleAsync(
        string uid, CancellationToken ct)
    {
        var profile = await profiles.FindAsync(uid, ct);
        if (profile is null)
        {
            // 404, not a 200 with an empty body: the frontend uses this very
            // code to decide whether to send the user to the profile form.
            return UseCaseError.NotFound("Chưa khai báo hồ sơ sức khỏe");
        }
        return ProfileFigures.Build(
            profile, await profiles.ReadConditionsAsync(uid, ct));
    }
}

/// <summary>Create or update the profile — specification §7.2.2.</summary>
public sealed class UpsertProfile(
    IProfileRepository profiles,
    IWeightLogRepository logs,
    IMealPlanRepository plans,
    IUnitOfWork uow)
{
    /// <summary>
    /// <c>Created</c> says whether the row is new, so the transport can
    /// answer <c>201</c> rather than <c>200</c>.
    /// </summary>
    public sealed record Written(UpsertProfileResponse Body, bool Created);

    public async Task<UseCaseResult<Written>> HandleAsync(
        string uid, UpsertProfileRequest req, CancellationToken ct)
    {
        var dateOfBirth = req.DateOfBirth!.Value;
        var today = Clock.Today;
        var age = NutritionTargets.Age(dateOfBirth, today);

        // The 13–100 age range in §7.2.2 has NO matching database constraint
        // — `health_profiles` only has chk_height and chk_weight. So this
        // check is the only layer stopping it, and dropping it would apply
        // the Mifflin formula to a five-year-old, where it does not hold.
        if (age is < 13 or > 100)
        {
            return UseCaseError.Invalid(
                "dateOfBirth",
                $"Tuổi tính ra {age}, phải trong khoảng 13 đến 100");
        }

        var profile = await profiles.FindAsync(uid, ct);
        var isNew = profile is null;
        if (profile is null)
        {
            profile = new HealthProfiles
            {
                Id = Guid.NewGuid().ToString(),
                UserId = uid,
                // The three macro percentages take the SCHEMA'S DEFAULTS
                // rather than being hard-coded here. 15/60/25 is the
                // `DEFAULT` of the three target_*_pct columns, and
                // `chk_macro_sum` forces them to add up to exactly 100.
                TargetProteinPct = 15,
                TargetCarbsPct = 60,
                TargetFatPct = 25,
                CreatedAt = Clock.Now,
            };
            profiles.Add(profile);
        }

        profile.Gender = req.Gender;
        profile.DateOfBirth = dateOfBirth;
        profile.HeightCm = req.HeightCm!.Value;
        profile.WeightKg = req.WeightKg!.Value;
        // Assigned straight through, including a null: §7.2.2 replaces the
        // whole profile, so leaving the field out clears the target. That is
        // what the app does when the goal changes to one that has none.
        profile.TargetWeightKg = req.TargetWeightKg;
        profile.ActivityLevel = req.ActivityLevel;
        profile.Goal = req.Goal;
        profile.UpdatedAt = Clock.Now;

        // Step 1 is recomputed on EVERY call. All six fields the user can
        // edit feed into the formula, so there is no case where an edit
        // leaves the targets unchanged.
        var oldTarget = profile.DailyCaloriesTarget;
        var step1 = ProfileFigures.ComputeStep1(profile, today);
        profile.BmrKcal = ProfileFigures.Round(step1.BmrKcal);
        profile.TdeeKcal = ProfileFigures.Round(step1.TdeeKcal);
        profile.DailyCaloriesTarget =
            ProfileFigures.Round(step1.DailyCaloriesTarget);

        // Only when the target really moved: saving the same answers again
        // must not throw away the swaps the user has made in the week ahead.
        if (profile.DailyCaloriesTarget != oldTarget)
        {
            await UpcomingPlans.DiscardAsync(plans, uid, today, ct);
        }

        // The weight typed here is a weighing too, so it goes into today's
        // row of `body_logs`. Without it the §7.9.1 trend of a new user
        // starts empty and the weight they registered with is on no chart.
        await WeightHistory.WriteAsync(
            logs, uid, today, profile.WeightKg, note: null, keepNote: true, ct);

        await uow.SaveChangesAsync(ct);

        // `bmi` is a GENERATED VIRTUAL column — the database computes it on
        // read, so the in-memory value is still the one from the previous
        // read. Reload so the response carries exactly the number the
        // database will return later.
        await uow.ReloadAsync(profile, ct);

        return new Written(
            new UpsertProfileResponse
            {
                Profile = ProfileFigures.Build(
                    profile, await profiles.ReadConditionsAsync(uid, ct)),
                NutritionTargets = ProfileFigures.BuildTargets(profile, step1),
            },
            isNew);
    }
}

/// <summary>Read the nutrition targets — specification §7.2.3.</summary>
public sealed class GetNutritionTargets(IProfileRepository profiles)
{
    public async Task<UseCaseResult<NutritionTargetsResponse>> HandleAsync(
        string uid, CancellationToken ct)
    {
        var profile = await profiles.FindAsync(uid, ct);
        if (profile is null)
        {
            // 409 PROFILE_REQUIRED rather than 404: the "targets" resource is
            // not the thing that is missing — it cannot be computed because
            // an earlier step is missing. §4 says the frontend has to send
            // the user to the profile form.
            return new UseCaseError(
                409, ErrorCode.ProfileRequired, "Chưa khai báo hồ sơ sức khỏe");
        }

        // Recomputed rather than read from the three stored columns. Those
        // three are a SNAPSHOT so that an older meal plan keeps its own
        // targets; this endpoint returns the CURRENT targets, and it has to
        // include the part that is not stored at all — neither the macro
        // grams nor the meal split has a column.
        return ProfileFigures.BuildTargets(
            profile, ProfileFigures.ComputeStep1(profile, Clock.Today));
    }
}

/// <summary>Read my conditions — specification §7.2.4.</summary>
public sealed class GetMyConditions(IProfileRepository profiles)
{
    public async Task<UseCaseResult<List<UserConditionDto>>> HandleAsync(
        string uid, CancellationToken ct)
        => await profiles.ReadConditionsAsync(uid, ct);
}

/// <summary>Replace my conditions — specification §7.2.5.</summary>
public sealed class ReplaceMyConditions(
    IProfileRepository profiles,
    IMealPlanRepository plans,
    IUnitOfWork uow)
{
    public async Task<UseCaseResult<List<UserConditionDto>>> HandleAsync(
        string uid, UpsertConditionsRequest req, CancellationToken ct)
    {
        var incoming = req.Conditions!;

        // A repeated `conditionId` within one request: `uq_user_condition`
        // would stop it, but with a `MySqlException` that cannot say which
        // field was wrong.
        var duplicates = incoming.GroupBy(c => c.ConditionId)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key!.Value)
            .ToList();
        if (duplicates.Count > 0)
        {
            return UseCaseError.Invalid(
                "conditions",
                "conditionId lặp lại: " + string.Join(", ", duplicates));
        }

        var ids = incoming.Select(c => c.ConditionId!.Value).ToList();
        var existing = await profiles.ExistingConditionIdsAsync(ids, ct);
        var missing = ids.Except(existing).ToList();
        if (missing.Count > 0)
        {
            return UseCaseError.Invalid(
                "conditions",
                "conditionId không tồn tại: " + string.Join(", ", missing));
        }

        // "Replaces the whole list" (§7.2.5) has to be ONE transaction.
        // Deleting and then inserting without one would leave the user with
        // no conditions at all if the insert failed — which means the F1
        // filter stops excluding dishes, and someone allergic to seafood
        // gets recommended shrimp.
        var before = (await profiles.ReadConditionsAsync(uid, ct))
            .Select(c => (c.ConditionId, c.Severity))
            .ToHashSet();

        await using var tx = await uow.BeginTransactionAsync(ct);

        await profiles.DeleteDeclaredConditionsAsync(uid, ct);

        foreach (var c in incoming)
        {
            profiles.AddCondition(new UserConditions
            {
                Id = Guid.NewGuid().ToString(),
                UserId = uid,
                ConditionId = c.ConditionId!.Value,
                Severity = c.Severity,
                Note = string.IsNullOrWhiteSpace(c.Note) ? null : c.Note,
                CreatedAt = Clock.Now,
            });
        }

        // Inside the same transaction: a declared allergy and a stored week
        // that ignores it must never both be true.
        if (!before.SetEquals(
                incoming.Select(c => (c.ConditionId!.Value, c.Severity))))
        {
            await UpcomingPlans.DiscardAsync(plans, uid, Clock.Today, ct);
        }

        await uow.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return await profiles.ReadConditionsAsync(uid, ct);
    }
}
