using Api.Entities;
using Api.Nutrition;
using Api.Time;

namespace Api.Profile;

/// <summary>
/// Step 1 over a stored profile, and the two response shapes built from it.
/// </summary>
///
/// <remarks>
/// <para>In the application layer because none of it touches a database or
/// an HTTP request: it reads a <c>health_profiles</c> row, calls the
/// formulas in <c>Api.Domain</c>, and fills in a DTO. Two slices use it —
/// §7.2 writes the profile, and §7.10.1 recomputes the targets after a
/// weighing — and a second copy of the rounding rule is exactly the kind
/// of drift the parity checks exist to catch.</para>
/// </remarks>
public static class ProfileFigures
{

    public static Step1Result ComputeStep1(HealthProfiles h, DateOnly today)
        => NutritionTargets.Compute(
            h.Gender, h.DateOfBirth, h.HeightCm, h.WeightKg,
            h.ActivityLevel, h.Goal,
            h.TargetProteinPct, h.TargetCarbsPct, h.TargetFatPct,
            today);

    /// <summary>
    /// Rounds to the schema's <c>SMALLINT UNSIGNED</c>.
    ///
    /// <para><c>MidpointRounding.AwayFromZero</c> rather than the default:
    /// .NET's <c>Math.Round</c> rounds to even by default (2.5 becomes 2),
    /// while Dart and Python both round away from zero. That difference only
    /// shows up on exactly the .5 cases — rare, so it would slip past every
    /// manual trial and only the parity suite would catch it.</para>
    /// </summary>
    public static ushort Round(decimal v)
        => (ushort)Math.Clamp(
            Math.Round(v, MidpointRounding.AwayFromZero), 0, ushort.MaxValue);


    public static NutritionTargetsResponse BuildTargets(
        HealthProfiles h, Step1Result s)
        => new()
        {
            Bmi = h.Bmi ?? Math.Round(s.Bmi, 2,
                                      MidpointRounding.AwayFromZero),
            BmiCategory = s.BmiCategory,
            BmrKcal = Round(s.BmrKcal),
            TdeeKcal = Round(s.TdeeKcal),
            ActivityFactor = s.ActivityFactorValue,
            DailyCaloriesTarget = Round(s.DailyCaloriesTarget),
            GoalAdjustmentKcal = (int)Math.Round(
                s.GoalAdjustmentKcal, MidpointRounding.AwayFromZero),
            MacroTargets = new MacroTargetsDto
            {
                ProteinPct = s.ProteinPct,
                // One decimal place, like the sample JSON in §7.2.3. The
                // grams do not need to be more precise than that: the food
                // composition table only has one decimal either.
                ProteinG = Math.Round(s.ProteinG, 1,
                                      MidpointRounding.AwayFromZero),
                CarbsPct = s.CarbsPct,
                CarbsG = Math.Round(s.CarbsG, 1,
                                    MidpointRounding.AwayFromZero),
                FatPct = s.FatPct,
                FatG = Math.Round(s.FatG, 1, MidpointRounding.AwayFromZero),
            },
            MealDistribution = s.MealDistribution()
                .Select(m => new MealShareDto
                {
                    MealType = m.MealType,
                    Pct = m.Pct,
                    CaloriesKcal = (int)Math.Round(
                        m.Kcal, MidpointRounding.AwayFromZero),
                })
                .ToList(),
            Formula = new FormulaDto
            {
                Expression = s.FormulaExpression(
                    h.Gender, h.WeightKg, h.HeightCm),
            },
        };

    public static ProfileResponse Build(
        HealthProfiles h, List<UserConditionDto> conditions)
    {
        var today = Clock.Today;
        // The database's `bmi` is an already-rounded DECIMAL(5,2). Use it
        // when there is one, so the response matches exactly what an SQL
        // query returns; recompute only when the row has not been through the
        // database.
        var bmi = h.Bmi ?? NutritionTargets.Bmi(h.WeightKg, h.HeightCm);
        return new ProfileResponse
        {
            Gender = h.Gender,
            DateOfBirth = h.DateOfBirth,
            Age = NutritionTargets.Age(h.DateOfBirth, today),
            HeightCm = h.HeightCm,
            WeightKg = h.WeightKg,
            TargetWeightKg = h.TargetWeightKg,
            Bmi = bmi,
            BmiCategory = NutritionTargets.BmiCategory(bmi),
            ActivityLevel = h.ActivityLevel,
            Goal = h.Goal,
            Conditions = conditions,
            CreatedAt = h.CreatedAt,
            UpdatedAt = h.UpdatedAt,
        };
    }
}
