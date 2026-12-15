// LIVE: the app's plan code against a real backend, a real ML service and a
// real MySQL. Nothing here runs by default.
//
//   python tools/run/run_ml_service.py --port 8077            # window 1
//   ML_SERVICE_URL=http://127.0.0.1:8077 \
//     python tools/run/run_backend.py --urls http://127.0.0.1:5105   # window 2
//   cd mobile && API_BASE_URL=http://127.0.0.1:5105/api/v1 \
//     flutter test test/live_plan_test.dart
//
// Without `API_BASE_URL` every test is skipped, so `flutter test` over the
// whole directory stays offline and stays fast.
//
// ## Why this is not in `tool/smoke_api.dart`
//
// That file drives the same API layer over a real socket, and it is the
// natural home for this — but it runs on **plain Dart**, and the plan code
// cannot: `data/api/meal_plan_api.dart` reaches `data/models/meal_plan.dart`
// -> `data/models/food.dart`, which imports `package:flutter/material.dart`
// for one field, `Food.gradient`, a `List<Color>`. One presentational field
// puts the whole plan parser outside the pure-Dart subgraph, so `dart run`
// cannot compile it. `flutter test` can, and its sockets are real — the
// mock `HttpOverrides` that `flutter_test` installs only affects
// `testWidgets`.
//
// (`core/dish_look.dart` already derives a gradient from `dish_role`, so
// `Food.gradient` is a duplicate of something computed elsewhere. Removing
// it would let this file move into `tool/smoke_api.dart` and leave one live
// suite instead of two. It touches every construction of `Food`, so it is
// recorded here rather than done on the way past.)
//
// ## What only a live run can tell us
//
// `session_online_test.dart` covers the same endpoints against a
// `MockClient` — but the JSON it serves is written in this repository, and
// JSON written here cannot disagree with a parser written here. What is
// checked below is the part that needs a database and a socket: column
// names, the date boundary at +07:00, the diary row a status change writes
// inside the same request, and the ±10 % band holding on a plan the ML
// service really built.
//
// It leaves ONE account behind per run, `live-*@example.test`, because no
// endpoint deletes an account — §7.1 has none, by the decision recorded in
// `DOC_DEVIATIONS.md` §8. Clear them with the Python smoke tool's helper.

import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:nutrition_app/data/api/api_client.dart';
import 'package:nutrition_app/data/api/auth_api.dart';
import 'package:nutrition_app/data/api/failure.dart';
import 'package:nutrition_app/data/api/meal_plan_api.dart';
import 'package:nutrition_app/data/api/profile_api.dart';
import 'package:nutrition_app/data/api/survey_api.dart';
import 'package:nutrition_app/data/models/health_profile.dart';
import 'package:nutrition_app/data/models/meal_plan.dart';
import 'package:nutrition_app/data/models/swipe_action.dart';
import 'package:nutrition_app/data/session.dart';

/// `127.0.0.1`, never `localhost`: on Windows the name resolves through a
/// path costing about 2 s per call against 0.14 s for the address.
final String? _base = Platform.environment['API_BASE_URL'];

void main() {
  if (_base == null || _base!.isEmpty) {
    test('live plan checks', () {}, skip: 'set API_BASE_URL to run these');
    return;
  }

  late ApiClient client;
  late MealPlanApi plans;
  late DateTime today;
  late DailyPlan built;

  setUpAll(() async {
    client = ApiClient(baseUrl: _base!);
    final auth = AuthApi(client);
    final profiles = ProfileApi(client);
    final surveys = SurveyApi(client);
    plans = MealPlanApi(client);
    today = DateTime.now();

    final suffix =
        DateTime.now().microsecondsSinceEpoch.toRadixString(16);
    await auth.register(
      email: 'live-$suffix@example.test',
      password: 'MatKhau123',
      displayName: 'Kiem thu',
    );

    // A plan needs step 1 to have run, which needs these six answers.
    await profiles.save(
      HealthProfile()
        ..gender = Gender.male
        ..birthday = DateTime(2004, 11, 4)
        ..heightCm = 172
        ..weightKg = 68.5
        ..activity = ActivityLevel.moderate
        ..goal = HealthGoal.maintain,
    );

    // And onboarding has to be finished, or §7.6.2 answers
    // `422 ONBOARDING_REQUIRED` rather than a plan. 28 opinions and two
    // "chưa từng ăn", which clears `minRequired` of 20.
    final deck = await surveys.deck();
    await surveys.submit(
      sessionId: deck.sessionId,
      swipes: [
        for (var i = 0; i < deck.items.length; i++)
          (
            foodId: deck.items[i].id,
            action: i >= deck.items.length - 2
                ? 'unknown'
                : (i % 3 == 0 ? 'like' : (i % 3 == 1 ? 'neutral' : 'dislike')),
          ),
      ],
    );
  });

  tearDownAll(() => client.close());

  test('§7.6.1 — looking ahead must not commit a plan', () async {
    final ahead = await plans.forDate(
      today.add(const Duration(days: 1)),
      autoGenerate: false,
    );
    expect(ahead, isNull, reason: 'asking about tomorrow built a plan for it');
  });

  test('§7.6.2 — build today', () async {
    built = await plans.generate(today);

    expect(built.id, isNotNull);
    expect(built.id, isNotEmpty);
    // The LOCAL calendar. Converting to UTC moves the date for anyone east
    // of Greenwich, and Vietnam is +07:00, so a late-evening request would
    // ask for tomorrow.
    expect(
      (built.date.year, built.date.month, built.date.day),
      (today.year, today.month, today.day),
    );
    expect(built.slots, hasLength(4));
    expect(
      built.slots.every((s) => s.items.isNotEmpty),
      isTrue,
      reason: '${built.slots.map((s) => s.items.length).toList()}',
    );
    // §7.6.4 to §7.6.6 all act on a serving id.
    expect(built.allItems.every((i) => i.id?.isNotEmpty ?? false), isTrue);
    expect(built.targetKcal, greaterThan(0));

    // The ±10 % commitment, read off the object a screen draws.
    // `check_energy_cohort.py` measures it over 500 plans, but against the
    // ML service directly; this is the figure the app ends up holding.
    expect(
      built.withinTolerance,
      isTrue,
      reason: '${built.deviationPct.toStringAsFixed(2)} % off — '
          '${built.actualKcal} of ${built.targetKcal} kcal',
    );

    // The field the app had never read until 2026-12-07: the stage the
    // SERVER used. The progress screen names the stage from it, so a wrong
    // key here would fall back to the local estimate without a word.
    expect(
      built.generationSource,
      isIn(const ['rule_based', 'content_based', 'hybrid', 'ml']),
    );

    // `chk_expl_ratio` caps it at half the plate: past that it is no longer
    // a personalised recommendation.
    expect(built.explorationRatio, inInclusiveRange(0, 0.5));
    // The day's macros are the server's own — a server plan carries no
    // per-dish nutrition for this side to sum.
    expect(built.serverActuals, isNotNull);
  });

  test('§7.6.2 — the same day twice is refused', () async {
    // Compared as a literal: `ApiFailure` has no constant for this one,
    // because no screen branches on it. The app sends `regenerate: true`
    // when the user asks for a new day, so it never reaches this answer —
    // the server still has to give it.
    await expectLater(
      plans.generate(today),
      throwsA(isA<ApiFailure>()
          .having((f) => f.code, 'code', 'MEAL_PLAN_EXISTS')
          .having((f) => f.status, 'status', 409)),
    );
  });

  test('§7.6.1 — read it back, unchanged', () async {
    final read = await plans.forDate(today);
    expect(read?.id, built.id, reason: 'a second plan was built');
    expect(
      read!.allItems.map((i) => i.id).join(','),
      built.allItems.map((i) => i.id).join(','),
      reason: 'the servings or their order moved between two reads',
    );
  });

  test('§7.6.4 · §7.6.5 — swap one serving', () async {
    // From breakfast on purpose: lunch gets rebuilt further down, and a
    // serving that is both swapped and rebuilt proves less about either.
    final serving = built.slots
        .firstWhere((s) => s.type == MealType.breakfast)
        .items
        .firstWhere((i) => i.id != null);

    final swaps = await plans.alternatives(serving.id!);
    expect(swaps, isNotEmpty);
    expect(
      swaps.every((a) => a.food.id != serving.food.id),
      isTrue,
      reason: 'the dish already on the plate was offered as a swap',
    );
    expect(swaps.every((a) => a.calorieDeltaKcal.isFinite), isTrue);
    expect(
      swaps.every((a) => a.predictedScore >= 0 && a.predictedScore <= 1),
      isTrue,
      reason: '${swaps.map((a) => a.predictedScore).take(3).toList()}',
    );
    // The energy delta is measured at this weight, so it has to come with
    // it.
    expect(swaps.every((a) => a.servingSizeG > 0), isTrue);

    // One that the server predicts keeps the day inside the band. Taking
    // `swaps.first` blindly would be taking the best-scoring dish whatever
    // it costs — a real option for a user, and the wrong one to build the
    // rest of this file on.
    final chosen = swaps.firstWhere(
      (a) => a.keepsWithinTolerance,
      orElse: () => throw StateError(
        'no alternative keeps the day in band: '
        '${swaps.map((a) => a.calorieDeltaKcal).toList()}',
      ),
    );
    final after = await plans.replace(serving.id!, chosen.food.id);

    // The whole day, because the swap moved its totals and its verdict.
    expect(after.slots, hasLength(4));
    expect(
      after.allItems.any((i) => i.food.id == chosen.food.id),
      isTrue,
      reason: '${chosen.food.name} is not on the plate',
    );
    // §7.6.5 keeps the old serving as a row — it is the `plan_replaced`
    // training signal — and `_slotFromJson` drops it, because counting both
    // dishes put the day one serving over its target.
    expect(
      after.allItems.any((i) => i.food.id == serving.food.id),
      isFalse,
      reason: '${serving.food.name} is still on the plate, so its energy is '
          'being counted alongside the dish that replaced it',
    );
    expect(
      after.allItems.any((i) => i.status == MealItemStatus.replaced),
      isFalse,
      reason: 'a `replaced` row reached the day the screen draws',
    );
    // The server said this swap keeps the band. The app computes the verdict
    // itself from the servings, so the two have to agree — that is the whole
    // point of checking a prediction against the result it predicted.
    expect(
      after.withinTolerance,
      isTrue,
      reason: 'the server offered this swap as keepsWithinTolerance, and the '
          'day came to ${after.deviationPct.toStringAsFixed(2)} %',
    );
  });

  test('§7.6.6 — eaten writes the diary line in the same request', () async {
    final day = (await plans.forDate(today))!;
    final serving = day.slots
        .firstWhere((s) => s.type == MealType.breakfast)
        .items
        .firstWhere((i) => i.id != null);

    final eaten = await plans.setStatus(serving.id!, 'eaten');
    expect(eaten.status, 'eaten');
    // Two calls would leave a window where the plan says eaten and the
    // diary does not, and every compliance figure reads both.
    expect(eaten.diaryEntryCreated, isTrue);
    // A UUID, not the integer §7.6.6's own example shows: the column is
    // `CHAR(36)` like every other id in this schema.
    expect(eaten.diaryEntryId, hasLength(36));

    final twice = await plans.setStatus(serving.id!, 'eaten');
    expect(
      twice.diaryEntryCreated,
      isFalse,
      reason: 'a repeat wrote a second line, counting one meal twice in '
          'every compliance figure',
    );
  });

  test('§7.6.6 — a client cannot relabel its own training data', () async {
    final day = (await plans.forDate(today))!;
    final serving = day.allItems.firstWhere((i) => i.id != null);

    // `suggested` and `replaced` are statements about what the SYSTEM did,
    // and §4.6 reads them as label weights. A client able to send
    // `replaced` could teach the model a rejection that never happened.
    for (final forbidden in ['replaced', 'suggested']) {
      await expectLater(
        plans.setStatus(serving.id!, forbidden),
        throwsA(isA<ApiFailure>()
            .having((f) => f.code, 'code', ApiFailure.validationFailed)),
        reason: '`$forbidden` was accepted',
      );
    }
  });

  test('§7.6.6 — skipped is accepted and writes nothing', () async {
    final day = (await plans.forDate(today))!;
    final serving = day.slots
        .firstWhere((s) => s.type == MealType.dinner)
        .items
        .first;

    final skipped = await plans.setStatus(serving.id!, 'skipped');
    expect(skipped.status, 'skipped');
    expect(skipped.diaryEntryCreated, isFalse);
  });

  test('one meal is rebuilt and the other three are kept', () async {
    final before = (await plans.forDate(today))!;
    final lunchBefore = before.slots
        .firstWhere((s) => s.type == MealType.lunch)
        .items
        .map((i) => i.food.id)
        .toList();
    final breakfastBefore = before.slots
        .firstWhere((s) => s.type == MealType.breakfast)
        .items
        .map((i) => i.id)
        .toList();

    final rebuilt = await plans.regenerateMeal(before.id!, 'lunch');

    expect(rebuilt.slots, hasLength(4));
    // The same row: `uq_user_date` allows one plan per day, which is what
    // keeps the day the unit `calorie_deviation_pct` is measured on.
    expect(rebuilt.id, before.id);
    expect(
      rebuilt.slots
          .firstWhere((s) => s.type == MealType.lunch)
          .items
          .map((i) => i.food.id)
          .toList(),
      isNot(lunchBefore),
      reason: 'lunch came back with the same dishes',
    );
    expect(
      rebuilt.slots
          .firstWhere((s) => s.type == MealType.breakfast)
          .items
          .map((i) => i.id)
          .toList(),
      breakfastBefore,
      reason: 'rebuilding lunch moved the breakfast already marked eaten',
    );
    expect(
      rebuilt.withinTolerance,
      isTrue,
      reason: '${rebuilt.deviationPct.toStringAsFixed(2)} % after the rebuild',
    );
  });

  test('a meal name the plan has no slot for is refused', () async {
    final day = (await plans.forDate(today))!;
    await expectLater(
      plans.regenerateMeal(day.id!, 'brunch'),
      throwsA(isA<ApiFailure>()
          .having((f) => f.code, 'code', ApiFailure.validationFailed)),
    );
  });

  test('a serving id that is not there is 404', () async {
    await expectLater(
      plans.alternatives('00000000-0000-4000-8000-000000000000'),
      throwsA(isA<ApiFailure>()
          .having((f) => f.code, 'code', ApiFailure.notFound)),
    );
  });

  /// The week is one decision, not seven.
  ///
  /// `AppSession.loadPlan` fetches the day it is asked for, so the plan
  /// screen used to commit one plan per tap on the week strip — a real row
  /// in `meal_plans` each time, a second apart, for days the user was only
  /// looking at. `loadWeek` builds the seven together instead.
  ///
  /// Driven through `AppSession` rather than `MealPlanApi`, because the
  /// thing under test is the session's caching and ordering, not the
  /// endpoint — which the tests above already cover.
  test('loadWeek builds seven days in one pass, today first', () async {
    final own = ApiClient(baseUrl: _base!);
    addTearDown(own.close);
    final session = AppSession(api: own);
    final suffix = DateTime.now().microsecondsSinceEpoch.toRadixString(16);
    final email = 'live-$suffix@example.test';

    await session.register(
      email: email,
      password: 'MatKhau123',
      displayName: 'Kiem thu tuan',
    );
    session.profile
      ..gender = Gender.male
      ..birthday = DateTime(2001, 3, 9)
      ..heightCm = 170
      ..weightKg = 64
      ..activity = ActivityLevel.moderate
      ..goal = HealthGoal.maintain;
    await session.saveProfile();

    final deck = await session.loadSurveyDeck();
    await session.completeSurvey([
      for (var i = 0; i < deck.length; i++)
        (
          food: deck[i],
          action: i % 3 == 0 ? SwipeAction.like : SwipeAction.neutral,
        ),
    ]);

    final today = DateTime.now();
    await session.loadWeek();

    for (var i = 0; i < 7; i++) {
      final day = today.add(Duration(days: i));
      expect(
        session.planOn(day),
        isNotNull,
        reason: 'day $i of the week was not built',
      );
    }
    // Today is the day the screen draws, so it has to be in the cache
    // before the six behind it — the point of fetching it first.
    expect(session.todayPlan, isNotNull);
    // Every day lands inside the band, not only the one on screen.
    for (var i = 0; i < 7; i++) {
      final plan = session.planOn(today.add(Duration(days: i)))!;
      expect(
        plan.withinTolerance,
        isTrue,
        reason: 'day $i came to ${plan.deviationPct.toStringAsFixed(2)} %',
      );
    }

    // A second pass asks for nothing: every day is already cached, and the
    // guard stops a re-entrant call from doubling the requests.
    await session.loadWeek();
    expect(session.planOn(today.add(const Duration(days: 6))), isNotNull);
  });
}
