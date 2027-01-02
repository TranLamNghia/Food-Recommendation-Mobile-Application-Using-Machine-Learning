import 'dart:math' as math;

/// Gender — the `gender` enum of API specification §5.1.
///
/// Note on language: the `label` of every enum in this file is text shown on
/// screen, so it stays in Vietnamese; `code` is the value sent to the server
/// and matched against the database ENUM, so it stays as it is too.
enum Gender {
  male('male', 'Nam'),
  female('female', 'Nữ');

  const Gender(this.code, this.label);
  final String code;
  final String label;
}

/// The activity levels and their TDEE multipliers.
///
/// The factors come from `SYSTEM_ARCHITECTURE.md` §3.1.
enum ActivityLevel {
  sedentary('sedentary', 'Ít vận động', 'Ngồi nhiều, hầu như không tập', 1.200),
  light('light', 'Vận động nhẹ', 'Tập 1–3 buổi mỗi tuần', 1.375),
  moderate('moderate', 'Vận động vừa', 'Tập 3–5 buổi mỗi tuần', 1.550),
  active('active', 'Vận động nhiều', 'Tập 6–7 buổi mỗi tuần', 1.725),
  veryActive(
    'very_active',
    'Vận động rất nhiều',
    'Lao động nặng hoặc tập hai buổi mỗi ngày',
    1.900,
  );

  const ActivityLevel(this.code, this.label, this.hint, this.factor);
  final String code;
  final String label;
  final String hint;
  final double factor;
}

/// The health goal — it decides how the energy target is adjusted.
enum HealthGoal {
  loseWeight('lose_weight', 'Giảm cân', 'Ăn ít hơn mức tiêu hao'),
  maintain('maintain', 'Giữ cân', 'Cân bằng năng lượng vào và ra'),
  gainWeight('gain_weight', 'Tăng cân', 'Ăn nhiều hơn mức tiêu hao'),
  healthyEating(
    'healthy_eating',
    'Ăn uống lành mạnh',
    'Không đặt nặng cân nặng',
  );

  const HealthGoal(this.code, this.label, this.hint);
  final String code;
  final String label;
  final String hint;

  /// Only these two goals need a target weight to be asked for.
  bool get needsTargetWeight =>
      this == HealthGoal.loseWeight || this == HealthGoal.gainWeight;
}

/// The health profile the user fills in during the onboarding flow.
///
/// Every field is nullable because the profile is filled in step by step. By
/// the end of the flow, all the required fields have a value.
class HealthProfile {
  Gender? gender;
  DateTime? birthday;
  double? heightCm;
  double? weightKg;
  double? targetWeightKg;
  HealthGoal? goal;
  ActivityLevel? activity;

  /// The selected condition codes, matched against `conditions.code`.
  final Set<String> conditions = {};

  /// The allergy codes and the mandatory diets.
  final Set<String> allergies = {};

  /// The marker for "none of the above".
  ///
  /// It is not a row in `conditions` and must never be sent to the server.
  /// It lives here rather than in the screen that draws the option, because
  /// the layer that sends the declarations is the one that has to strip it.
  static const String noneCode = '__none__';

  /// How bad each declared condition is, keyed by code:
  /// `mild` - `moderate` - `severe`.
  ///
  /// **Nothing writes to this map any more.** The onboarding flow stopped
  /// asking, so every declaration goes out at [defaultSeverity]. The map
  /// stays because the API still carries the field and an administrator can
  /// still raise a rule's `severity_min`; if the question ever comes back,
  /// this is where its answers go.
  final Map<String, String> severities = {};

  /// Every declaration is treated as the most severe.
  ///
  /// The question used to be asked and it was the wrong question. Only two
  /// of the twenty rows in `condition_rules` sit above `mild` - gout stops
  /// allowing high-purine dishes from `moderate`, and hypertension tightens
  /// its per-serving sodium limit at `severe` - so for eleven of the
  /// thirteen conditions the answer changed nothing at all. Where it did
  /// change something, answering "nhẹ" quietly switched a safety rule off:
  /// a user with gout who picked it kept all 771 dishes instead of 580.
  ///
  /// Asking a person to grade their own illness, to decide whether a filter
  /// protects them, is asking the wrong party. So the app no longer asks,
  /// and declaring a condition now means its rules all apply.
  static const String defaultSeverity = 'severe';

  /// Takes every answer of [other], so an edit can be undone.
  ///
  /// The steps write to the profile as the user taps, which means backing
  /// out of one — or a save the server refuses — has to put the old answers
  /// back rather than leave the screen showing something nobody stored.
  void copyAnswersFrom(HealthProfile other) {
    gender = other.gender;
    birthday = other.birthday;
    heightCm = other.heightCm;
    weightKg = other.weightKg;
    targetWeightKg = other.targetWeightKg;
    goal = other.goal;
    activity = other.activity;
    conditions
      ..clear()
      ..addAll(other.conditions);
    allergies
      ..clear()
      ..addAll(other.allergies);
    severities
      ..clear()
      ..addAll(other.severities);
  }

  String severityOf(String code) => severities[code] ?? defaultSeverity;

  /// The date treated as "today" when computing the age. `null` means use
  /// [DateTime.now].
  ///
  /// The server computes the same thing in the **Asia/Ho_Chi_Minh** time zone
  /// (`backend/Api.Domain/Time/Clock.cs`), so for a user in Vietnam [DateTime.now]
  /// here gives the same day. For a user in another time zone the two can be
  /// a day apart, and the server's number is the correct one — it is what
  /// gets written into `health_profiles` and used to generate the meal plan.
  ///
  /// It exists so this can be checked at all. The age depends on the day the
  /// code runs, so a fixed set of cases with fixed dates of birth **cannot**
  /// check this implementation if it always reads the system clock:
  /// `test/step1_parity_test.dart` would have to skip every case whose age
  /// computed today differs from the age in the fixture — that is, skip
  /// nearly all of them, for nearly the whole year, while still reporting
  /// "All tests passed".
  ///
  /// That is exactly the kind of failure the parity suite exists to stop: a
  /// comparison that stops comparing without anyone noticing.
  DateTime? today;

  /// Whether every field step 1 needs has an answer.
  ///
  /// The six that feed the formula, which is the same set
  /// `PUT /profile` requires. Written against [energyTarget] rather than by
  /// listing the fields again, so the two can never disagree: if the targets
  /// can be computed, the profile is complete by definition.
  bool get isComplete => energyTarget != null;

  // OFFLINE: the age step 1 needs; online, §7.2.1 sends it.
  int? get age {
    final b = birthday;
    if (b == null) return null;
    final now = today ?? DateTime.now();
    var years = now.year - b.year;
    if (now.month < b.month || (now.month == b.month && now.day < b.day)) {
      years--;
    }
    return years;
  }

  // OFFLINE: online, §7.2.1 sends `bmi` and `bmiCategory`.
  /// The body mass index.
  double? get bmi {
    final h = heightCm;
    final w = weightKg;
    if (h == null || w == null || h <= 0) return null;
    final m = h / 100;
    return w / (m * m);
  }

  // OFFLINE: step 1's BMR, held in parity with ml/steps/daily_limits.py.
  /// The basal metabolic rate, by the Mifflin-St Jeor formula.
  double? get bmr {
    final h = heightCm;
    final w = weightKg;
    final a = age;
    final g = gender;
    if (h == null || w == null || a == null || g == null) return null;
    final base = 10 * w + 6.25 * h - 5 * a;
    return g == Gender.male ? base + 5 : base - 161;
  }

  // OFFLINE: step 1's TDEE; online, §7.2.3 sends `tdeeKcal`.
  /// The total daily energy expenditure.
  double? get tdee {
    final b = bmr;
    final act = activity;
    if (b == null || act == null) return null;
    return b * act.factor;
  }

  // OFFLINE: step 1's energy limit; online, §7.2.3 sends it.
  /// The energy target for the goal.
  ///
  /// Losing weight subtracts 500 kcal but **never goes below the BMR** — the
  /// safety constraint stated in `SYSTEM_ARCHITECTURE.md` §3.1.
  double? get energyTarget {
    final t = tdee;
    final b = bmr;
    final g = goal;
    if (t == null || b == null || g == null) return null;
    return switch (g) {
      HealthGoal.loseWeight => math.max(t - 500, b),
      HealthGoal.gainWeight => t + 500,
      HealthGoal.maintain || HealthGoal.healthyEating => t,
    };
  }

  /// The percentage of the energy taken by each of the three energy-bearing
  /// macronutrients.
  ///
  /// The default is 15 / 60 / 25 — exactly the `DEFAULT` of the three columns
  /// `health_profiles.target_protein_pct`, `target_carbs_pct` and
  /// `target_fat_pct`. All three sit inside the National Institute of
  /// Nutrition's recommended ranges (`SYSTEM_ARCHITECTURE.md` §3.1: protein
  /// 13–20, carbohydrate 55–65, fat 20–25) and add up to exactly 100.
  ///
  /// An earlier version hard-coded 17 / 60 / 23 — also valid, and with a
  /// better rationale even (those are the midpoints of the three ranges). But
  /// the three columns in the database are **per-user** data: the backend
  /// reads them out and returns them from
  /// `GET /profile/nutrition-targets`, so a different hard-coded triple here
  /// makes the app compute a different target from the one the server just
  /// sent — with nothing to report it. Editing a row in the database would
  /// also have no effect at all.
  ///
  /// These three fields can be overwritten once the profile has been synced
  /// from the server.
  int proteinPct = 15;
  int carbsPct = 60;
  int fatPct = 25;

  /// The three energy-bearing macronutrients split into grams.
  ///
  /// 4 kcal/g for protein and carbohydrate, 9 kcal/g for fat — the Atwater
  /// factors.
  // OFFLINE: online, §7.2.3's `macroTargets` is the answer.
  ({double protein, double carb, double fat})? get macroTarget {
    final e = energyTarget;
    if (e == null) return null;
    return (
      protein: e * proteinPct / 100 / 4,
      carb: e * carbsPct / 100 / 4,
      fat: e * fatPct / 100 / 9,
    );
  }

  /// The gap between the current weight and the target weight.
  double? get weightDelta {
    final w = weightKg;
    final t = targetWeightKg;
    if (w == null || t == null) return null;
    return t - w;
  }
}
