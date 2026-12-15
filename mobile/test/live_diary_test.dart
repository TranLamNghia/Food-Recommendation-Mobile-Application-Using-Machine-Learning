// LIVE: §7.7 the food diary and §7.8 the ratings, against a real backend, a
// real ML service and a real MySQL. Nothing here runs by default.
//
//   python tools/run/run_ml_service.py --port 8077            # window 1
//   ML_SERVICE_URL=http://127.0.0.1:8077 \
//     python tools/run/run_backend.py --urls http://127.0.0.1:5105   # window 2
//   cd mobile && API_BASE_URL=http://127.0.0.1:5105/api/v1 \
//     flutter test test/live_diary_test.dart
//
// Without `API_BASE_URL` every test is skipped. See `live_plan_test.dart`
// for why these live beside the widget tests rather than in
// `tool/smoke_api.dart`, and for the account this leaves behind.
//
// ## What is worth checking here and nowhere else
//
// The diary is the only place a user's own figures are written, and three of
// its rules exist to keep the report's numbers honest rather than to serve a
// screen:
//
// - **one line per `(day, meal, dish)`.** §7.7.5's compliance query joins on
//   exactly those four columns, so a second line counts one meal twice in
//   every figure the report quotes. Eating two bowls is a portion, not two
//   lines.
// - **a rating locks the line it rests on.** A rating is the heaviest label
//   in the training set (1.0) because the person ate the dish first; if the
//   line could then be edited or taken away, the evidence for that weight
//   would be gone while the weight stayed.
// - **deleting a line that came from the plan puts the serving back.** The
//   server decides that from the plan, not from a flag the client sends —
//   two clients could disagree about it otherwise.
//
// None of the three can be checked against a mock: they are all statements
// about rows in a database.

import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:nutrition_app/data/api/api_client.dart';
import 'package:nutrition_app/data/api/auth_api.dart';
import 'package:nutrition_app/data/api/diary_api.dart';
import 'package:nutrition_app/data/api/failure.dart';
import 'package:nutrition_app/data/api/feedback_api.dart';
import 'package:nutrition_app/data/api/food_api.dart';
import 'package:nutrition_app/data/api/meal_plan_api.dart';
import 'package:nutrition_app/data/api/profile_api.dart';
import 'package:nutrition_app/data/api/survey_api.dart';
import 'package:nutrition_app/data/models/health_profile.dart';
import 'package:nutrition_app/data/models/meal_plan.dart';

final String? _base = Platform.environment['API_BASE_URL'];

void main() {
  if (_base == null || _base!.isEmpty) {
    test('live diary checks', () {}, skip: 'set API_BASE_URL to run these');
    return;
  }

  late ApiClient client;
  late DiaryApi diary;
  late FeedbackApi feedbacks;
  late FoodApi foods;
  late MealPlanApi plans;
  late DateTime today;

  /// A dish that is NOT in today's plan, for the §7.7.2 path — "I ate
  /// something the system did not propose".
  late String outsideDishId;

  setUpAll(() async {
    client = ApiClient(baseUrl: _base!);
    final auth = AuthApi(client);
    final profiles = ProfileApi(client);
    final surveys = SurveyApi(client);
    diary = DiaryApi(client);
    feedbacks = FeedbackApi(client);
    foods = FoodApi(client);
    plans = MealPlanApi(client);
    today = DateTime.now();

    final suffix = DateTime.now().microsecondsSinceEpoch.toRadixString(16);
    await auth.register(
      email: 'live-$suffix@example.test',
      password: 'MatKhau123',
      displayName: 'Kiem thu',
    );
    await profiles.save(
      HealthProfile()
        ..gender = Gender.female
        ..birthday = DateTime(2003, 5, 20)
        ..heightCm = 160
        ..weightKg = 55
        ..activity = ActivityLevel.light
        ..goal = HealthGoal.maintain,
    );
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

    final plan = await plans.generate(today);
    final onPlan = plan.allItems.map((i) => i.food.id).toSet();
    final catalogue = await foods.search(pageSize: 100);
    outsideDishId = catalogue.items
        .firstWhere((f) => !onPlan.contains(f.id))
        .id;
  });

  tearDownAll(() => client.close());

  /// Runs [body], once more if the first attempt failed at the transport.
  ///
  /// Not papering over a flake: the first request after a pause lands on a
  /// keep-alive socket that Kestrel has since closed, and `package:http`
  /// reports the reset rather than redialling. It is the same thing
  /// `smoke_backend.py` hits occasionally. A phone on a real network sees
  /// it far more often, which is why `ApiFailure.isRetryable` exists and
  /// why every screen offers a retry — this helper is the test doing what
  /// a screen does.
  ///
  /// Only for reads. A blind retry of a POST could write twice.
  Future<T> readTwiceIfDropped<T>(Future<T> Function() body) async {
    try {
      return await body();
    } on ApiFailure catch (failure) {
      if (!failure.isRetryable) rethrow;
      return await body();
    }
  }

  test('§7.7.1 — an empty range answers with no days, not with zeros',
      () async {
    // Only the days with something in them come back: ninety empty days
    // would be ninety objects saying nothing.
    final days = await readTwiceIfDropped(
      () => diary.range(
        from: today.subtract(const Duration(days: 30)),
        to: today.subtract(const Duration(days: 20)),
      ),
    );
    expect(days, isEmpty);
  });

  test('§7.7.2 — a dish eaten outside the plan is recorded', () async {
    final line = await diary.add(
      foodId: outsideDishId,
      ateOn: today,
      mealType: 'lunch',
    );

    expect(line.id, isNotEmpty);
    expect(line.food.id, outsideDishId);
    expect(line.mealType, 'lunch');
    // One standard serving when none was asked for, and the energy that
    // goes with it — computed server-side from `food_nutrition`, which this
    // side does not hold for a brief.
    expect(line.servingSizeG, greaterThan(0));
    expect(line.actualCaloriesKcal, greaterThan(0));
    // It came from nowhere near the plan, so taking it away must not try to
    // put a serving back.
    expect(line.fromMealPlan, isFalse);
    expect(line.hasFeedback, isFalse);
    expect(line.editable, isTrue);
  });

  test('§7.7.2 — the same (day, meal, dish) twice is refused', () async {
    // §7.7.5's compliance query joins on those four columns, so a second
    // line counts one meal twice in every figure the report quotes.
    await expectLater(
      diary.add(foodId: outsideDishId, ateOn: today, mealType: 'lunch'),
      throwsA(isA<ApiFailure>()
          .having((f) => f.status, 'status', 409)
          .having((f) => f.code, 'code', ApiFailure.validationFailed)),
    );

    // The same dish at a DIFFERENT meal is a different eating, and is fine.
    final dinner = await diary.add(
      foodId: outsideDishId,
      ateOn: today,
      mealType: 'dinner',
    );
    expect(dinner.mealType, 'dinner');
    await diary.remove(dinner.id);
  });

  test('§7.7.3 — only the meal and the portion can be corrected', () async {
    final days = await diary.range(from: today, to: today);
    final line = days.single.lines
        .firstWhere((l) => l.food.id == outsideDishId);

    // Half again as much, so the figure cannot coincide with the one it
    // started from whatever the standard serving happened to be.
    final bigger = (line.servingSizeG * 1.5).round();
    final moved = await diary.update(line.id, servingSizeG: bigger);
    expect(moved.servingSizeG, bigger);
    // The energy follows the portion: it is computed from the grams rather
    // than stored beside them.
    expect(
      moved.actualCaloriesKcal,
      greaterThan(line.actualCaloriesKcal),
      reason: '${line.servingSizeG} g at ${line.actualCaloriesKcal} kcal '
          'became $bigger g at ${moved.actualCaloriesKcal} kcal',
    );

    final toSnack = await diary.update(line.id, mealType: 'snack');
    expect(toSnack.mealType, 'snack');
    await diary.update(line.id, mealType: 'lunch');
  });

  test('§7.7.5 — the day against the limits that applied on that day',
      () async {
    final summary = await diary.summary(today);

    expect(summary.targets.caloriesKcal, greaterThan(0));
    expect(summary.consumed.caloriesKcal, greaterThan(0));
    // `remaining` is the server's subtraction, not one done here — the two
    // would drift the moment either side rounded differently.
    expect(
      summary.remaining.caloriesKcal,
      closeTo(
        summary.targets.caloriesKcal - summary.consumed.caloriesKcal,
        0.51,
      ),
    );
    expect(summary.byMeal, isNotEmpty);
    // Micronutrients come as rows with their own limits, and an unmeasured
    // one must arrive as unknown rather than as 0 — a 0 reads as "contains
    // none of it".
    expect(summary.micronutrients, isNotEmpty);

    // `null` and `[]` mean different things here, and only a live ML
    // service can tell them apart: `[]` is "this user has no condition
    // setting a per-day threshold", which is true of this account and which
    // a screen can honestly show nothing for. `null` is "the ML service
    // could not be asked", and showing nothing for THAT would tell a
    // hypertensive user there is nothing to watch.
    expect(
      summary.conditionLimits,
      isNotNull,
      reason: 'the ML service is up, so this cannot be unknown',
    );
    expect(summary.conditionLimits, isEmpty);

    // The plan existed today, so compliance is a figure and not null.
    expect(summary.planCompliance, isNotNull);
    expect(summary.planCompliance!.plannedDishes, greaterThan(0));
    expect(
      summary.planCompliance!.compliancePct,
      inInclusiveRange(0, 100),
    );
  });

  test('§7.8.1 — rating a dish nobody ate is refused', () async {
    // Both conditions are required: in a plan AND in the diary. A rating is
    // the heaviest label in the training set (1.0) because the person ate
    // the dish first — a rating of a dish nobody ate would be a swipe
    // wearing the weight of a meal.
    final plan = (await plans.forDate(today))!;
    final planned = plan.allItems.first.food.id;

    await expectLater(
      feedbacks.rate(foodId: planned, rating: 5),
      throwsA(isA<ApiFailure>()
          .having((f) => f.status, 'status', 409)
          .having((f) => f.code, 'code', 'FEEDBACK_NOT_ALLOWED')),
      reason: 'a dish on the plan but not in the diary was rated',
    );

    // And the other way round: the dish logged in §7.7.2 is in the diary,
    // but it was never on a plan.
    await expectLater(
      feedbacks.rate(foodId: outsideDishId, rating: 4),
      throwsA(isA<ApiFailure>()
          .having((f) => f.code, 'code', 'FEEDBACK_NOT_ALLOWED')),
      reason: 'a dish in the diary but never on a plan was rated',
    );
  });

  test('§7.8.1 — a dish that was planned and eaten can be rated', () async {
    final plan = (await plans.forDate(today))!;
    final serving = plan.slots
        .firstWhere((s) => s.type == MealType.breakfast)
        .items
        .firstWhere((i) => i.id != null);

    // `eaten` writes the diary line server-side, in the same request.
    final eaten = await plans.setStatus(serving.id!, 'eaten');
    expect(eaten.diaryEntryCreated, isTrue);

    final rated = await feedbacks.rate(
      foodId: serving.food.id,
      rating: 5,
      comment: 'Ngon',
    );
    expect(rated.rating, 5);
    expect(rated.foodId, serving.food.id);
    expect(rated.foodName, isNotEmpty);
    // `profileUpdated` false does NOT mean the rating was lost — it means
    // the ML service did not answer, and the next rebuild picks it up. The
    // row is stored either way, which is what is checked below.
    expect(rated.profileUpdated, isA<bool>());

    final mine = await feedbacks.mine();
    expect(mine.map((f) => f.id), contains(rated.id));

    // Rating again writes a NEW row rather than overwriting: taste changes,
    // and both answers are kept.
    final again = await feedbacks.rate(foodId: serving.food.id, rating: 3);
    expect(again.id, isNot(rated.id));
    final both = await feedbacks.mine();
    expect(
      both.where((f) => f.foodId == serving.food.id).length,
      2,
      reason: 'the second rating overwrote the first',
    );
  });

  test('§7.7.3 · §7.7.4 — a rating locks the line it rests on', () async {
    final days = await diary.range(from: today, to: today);
    final line = days.single.lines.firstWhere((l) => l.hasFeedback);

    // Sent so the app can hide the buttons rather than let the user press
    // them and be refused.
    expect(line.editable, isFalse);

    await expectLater(
      diary.update(line.id, servingSizeG: 400),
      throwsA(isA<ApiFailure>()
          .having((f) => f.status, 'status', 409)
          .having((f) => f.code, 'code', ApiFailure.validationFailed)),
      reason: 'a rated line could still be edited, which would move the '
          'rating onto a portion the user never rated',
    );
    await expectLater(
      diary.remove(line.id),
      throwsA(isA<ApiFailure>().having((f) => f.status, 'status', 409)),
      reason: 'a rated line could still be deleted, leaving a 1.0 label '
          'with no meal behind it',
    );
  });

  test('§7.7.4 — taking back a line from the plan puts the serving back',
      () async {
    final plan = (await plans.forDate(today))!;
    final serving = plan.slots
        .firstWhere((s) => s.type == MealType.dinner)
        .items
        .firstWhere((i) => i.id != null);

    final eaten = await plans.setStatus(serving.id!, 'eaten');
    expect(eaten.diaryEntryCreated, isTrue);

    final days = await diary.range(from: today, to: today);
    final line = days.single.lines
        .firstWhere((l) => l.id == eaten.diaryEntryId);
    // The app is told so it can WORD the confirmation, not so it can choose
    // the behaviour — the server reads the plan to decide that.
    expect(line.fromMealPlan, isTrue);

    await diary.remove(line.id);

    final after = (await plans.forDate(today))!;
    final back = after.allItems.firstWhere((i) => i.id == serving.id);
    expect(
      back.status,
      MealItemStatus.suggested,
      reason: 'the serving did not return to the plate, so a mis-tap on '
          '"đã ăn" cannot be taken back',
    );
    final remaining = await diary.range(from: today, to: today);
    expect(
      remaining.single.lines.map((l) => l.id),
      isNot(contains(line.id)),
    );
  });

  test('§7.7.2 — a dish that does not exist is 404', () async {
    await expectLater(
      diary.add(
        foodId: '00000000-0000-4000-8000-000000000000',
        ateOn: today,
        mealType: 'lunch',
      ),
      throwsA(isA<ApiFailure>()
          .having((f) => f.code, 'code', ApiFailure.notFound)),
    );
  });

  test('§7.8.1 — a rating outside 1..5 is refused', () async {
    for (final bad in [0, 6]) {
      await expectLater(
        feedbacks.rate(foodId: outsideDishId, rating: bad),
        throwsA(isA<ApiFailure>()
            .having((f) => f.code, 'code', ApiFailure.validationFailed)),
        reason: '$bad was accepted as a rating',
      );
    }
  });
}
