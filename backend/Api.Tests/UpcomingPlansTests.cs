using Api.Abstractions;
using Api.Entities;
using Api.Planning;
using Api.Profile;
using Api.Progress;
using Api.Time;
using static Api.Tests.AssistantTests;

namespace Api.Tests;

/// <summary>
/// A changed profile drops the plans built from the old one — and only
/// those.
/// </summary>
public class UpcomingPlansTests
{
    private const string Uid = "u1";

    private sealed class World
    {
        public readonly List<DateOnly> DiscardedFrom = [];
        public readonly List<MealPlans> Removed = [];
        public readonly List<UserConditionDto> Declared = [];
        public readonly HealthProfiles Profile = new()
        {
            Id = "h1", UserId = Uid, Gender = "male",
            DateOfBirth = new DateOnly(2001, 3, 9), HeightCm = 170,
            WeightKg = 64, ActivityLevel = "moderate", Goal = "maintain",
            TargetProteinPct = 15, TargetCarbsPct = 60, TargetFatPct = 25,
        };

        public IMealPlanRepository Plans => Stub.Of<IMealPlanRepository>(
            (m, a) =>
            {
                switch (m)
                {
                    case nameof(IMealPlanRepository.NotStartedFromAsync):
                        DiscardedFrom.Add((DateOnly)a[1]!);
                        return Task.FromResult(
                            new List<MealPlans> { new() { Id = "p1" } });
                    case nameof(IMealPlanRepository.Remove):
                        Removed.Add((MealPlans)a[0]!);
                        return null;
                    default: throw new NotSupportedException(m);
                }
            });

        public IProfileRepository Profiles => Stub.Of<IProfileRepository>(
            (m, a) => m switch
            {
                nameof(IProfileRepository.FindAsync)
                    => Task.FromResult<HealthProfiles?>(Profile),
                nameof(IProfileRepository.ReadConditionsAsync)
                    => Task.FromResult(Declared.ToList()),
                nameof(IProfileRepository.ExistingConditionIdsAsync)
                    => Task.FromResult(
                        ((IReadOnlyCollection<uint>)a[0]!).ToList()),
                nameof(IProfileRepository.DeleteDeclaredConditionsAsync)
                    => Task.CompletedTask,
                nameof(IProfileRepository.AddCondition) => null,
                _ => throw new NotSupportedException(m),
            });

        public static IWeightLogRepository Logs
            => Stub.Of<IWeightLogRepository>((m, _) => m switch
            {
                nameof(IWeightLogRepository.FindAsync)
                    => Task.FromResult<BodyLogs?>(null),
                nameof(IWeightLogRepository.HasWeighingAfterAsync)
                    => Task.FromResult(false),
                _ => null,
            });

        public static IUnitOfWork Uow => Stub.Of<IUnitOfWork>((m, _) => m switch
        {
            nameof(IUnitOfWork.SaveChangesAsync) => Task.FromResult(1),
            nameof(IUnitOfWork.ReloadAsync) => Task.CompletedTask,
            nameof(IUnitOfWork.BeginTransactionAsync)
                => Task.FromResult(Stub.Of<IUnitOfWorkTransaction>(
                    (t, _) => t == nameof(IAsyncDisposable.DisposeAsync)
                        ? ValueTask.CompletedTask : Task.CompletedTask)),
            _ => null,
        });

        public Task SaveProfile(decimal weight)
            => new UpsertProfile(Profiles, Logs, Plans, Uow).HandleAsync(
                Uid,
                new UpsertProfileRequest
                {
                    Gender = "male", DateOfBirth = new DateOnly(2001, 3, 9),
                    HeightCm = 170, WeightKg = weight,
                    ActivityLevel = "moderate", Goal = "maintain",
                },
                default);

        public Task Declare(params uint[] ids)
            => new ReplaceMyConditions(Profiles, Plans, Uow).HandleAsync(
                Uid,
                new UpsertConditionsRequest
                {
                    Conditions = ids.Select(i => new ConditionInput
                    {
                        ConditionId = i, Severity = "severe",
                    }).ToList(),
                },
                default);
    }

    [Fact]
    public async Task A_new_target_drops_the_days_from_today()
    {
        var w = new World();
        await w.SaveProfile(64);
        w.DiscardedFrom.Clear();
        w.Removed.Clear();

        await w.SaveProfile(90);

        Assert.Equal([Clock.Today], w.DiscardedFrom);
        Assert.Single(w.Removed);
    }

    [Fact]
    public async Task Saving_the_same_answers_keeps_the_week()
    {
        var w = new World();
        await w.SaveProfile(64);
        w.DiscardedFrom.Clear();

        await w.SaveProfile(64);

        Assert.Empty(w.DiscardedFrom);
    }

    [Fact]
    public async Task A_new_allergy_drops_the_days_from_today()
    {
        var w = new World();
        await w.Declare(6);
        Assert.Equal([Clock.Today], w.DiscardedFrom);
    }

    [Fact]
    public async Task Declaring_the_same_allergy_again_keeps_the_week()
    {
        var w = new World();
        w.Declared.Add(new UserConditionDto
        {
            ConditionId = 6, Severity = "severe",
        });
        await w.Declare(6);
        Assert.Empty(w.DiscardedFrom);
    }

    [Fact]
    public async Task A_weighing_leaves_today_alone()
    {
        var w = new World();
        await new LogWeight(w.Profiles, World.Logs, w.Plans, World.Uow)
            .HandleAsync(Uid, new BodyLogRequest { WeightKg = 70 }, default);
        Assert.Equal([Clock.Today.AddDays(1)], w.DiscardedFrom);
    }
}
