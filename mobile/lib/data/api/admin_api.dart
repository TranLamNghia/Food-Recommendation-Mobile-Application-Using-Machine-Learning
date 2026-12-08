// ONLINE: §7.11, the administration group. There is no offline counterpart
// and there deliberately is none — these screens report what the SERVER
// holds, and a mock of them would report what this app made up.

import 'api_client.dart';
import 'failure.dart';
import '../models/food_brief.dart';

/// One account, as §7.11.3 lists it.
///
/// No body measurements, no conditions, no diary. The account screen needs
/// to know who is active, not who weighs what — see §7.11.3's note.
class AdminUser {
  const AdminUser({
    required this.id,
    required this.email,
    required this.displayName,
    required this.role,
    required this.isActive,
    required this.createdAt,
    this.onboardingCompletedAt,
    this.stage,
    this.nSignals,
  });

  factory AdminUser.fromJson(Map<String, dynamic> json) => AdminUser(
    id: json['id'] as String,
    email: json['email'] as String? ?? '',
    displayName: json['displayName'] as String? ?? '',
    role: json['role'] as String? ?? 'user',
    isActive: json['isActive'] as bool? ?? true,
    createdAt: DateTime.parse(json['createdAt'] as String),
    onboardingCompletedAt: switch (json['onboardingCompletedAt']) {
      final String s => DateTime.tryParse(s),
      _ => null,
    },
    // `null`, not `'cold'`: no profile row at all is a different state from
    // a profile that has seen no signal, and §7.11.3 keeps them apart.
    stage: json['stage'] as String?,
    nSignals: (json['nSignals'] as num?)?.toInt(),
  );

  final String id;
  final String email;
  final String displayName;

  /// `user` or `admin`.
  final String role;

  final bool isActive;
  final DateTime createdAt;
  final DateTime? onboardingCompletedAt;

  /// `null` when the account has no `user_preference_profiles` row yet.
  final String? stage;
  final int? nSignals;

  bool get isAdmin => role == 'admin';
  bool get hasFinishedOnboarding => onboardingCompletedAt != null;
}

/// A page of anything §7.11 paginates, per §2.6.
class AdminPage<T> {
  const AdminPage({
    required this.items,
    required this.page,
    required this.pageSize,
    required this.totalItems,
    required this.totalPages,
  });

  final List<T> items;
  final int page;
  final int pageSize;
  final int totalItems;
  final int totalPages;

  bool get hasMore => page < totalPages;
}

/// §7.11.5's figures — all counts, no names.
class AdminUserStats {
  const AdminUserStats({
    required this.totalUsers,
    required this.byStage,
    required this.noProfile,
    required this.onboardingCompletionPct,
    required this.signalsByWeek,
    required this.bySignalSource,
    required this.topConditions,
    required this.empty,
  });

  factory AdminUserStats.fromJson(Map<String, dynamic> json) => AdminUserStats(
    totalUsers: (json['totalUsers'] as num?)?.toInt() ?? 0,
    byStage: _counts(json['byStage']),
    noProfile: (json['noProfile'] as num?)?.toInt() ?? 0,
    onboardingCompletionPct:
        (json['onboardingCompletionPct'] as num?)?.toDouble() ?? 0,
    signalsByWeek: [
      for (final w in (json['signalsByWeek'] as List? ?? const []))
        (
          week: (w as Map)['week'] as String? ?? '',
          count: ((w)['count'] as num?)?.toInt() ?? 0,
        ),
    ],
    bySignalSource: _counts(json['bySignalSource']),
    topConditions: [
      for (final c in (json['topConditions'] as List? ?? const []))
        (
          name: (c as Map)['conditionName'] as String? ?? '',
          users: ((c)['users'] as num?)?.toInt() ?? 0,
        ),
    ],
    empty: json['empty'] as bool? ?? false,
  );

  final int totalUsers;

  /// `cold` · `content` · `hybrid` · `ml`.
  final Map<String, int> byStage;

  /// Accounts with no profile row at all — kept apart from `cold`.
  final int noProfile;

  final double onboardingCompletionPct;
  final List<({String week, int count})> signalsByWeek;

  /// Keyed by the seven values of `ml_training_samples.source`.
  final Map<String, int> bySignalSource;

  final List<({String name, int users})> topConditions;

  /// No user in the chosen range: the counts are all 0 and a screen should
  /// say so rather than draw a chart from no data points.
  final bool empty;
}

/// §7.11.6's figures about the catalogue.
class AdminFoodStats {
  const AdminFoodStats({
    required this.totalFoods,
    required this.activeFoods,
    required this.byCategory,
    required this.byDishRole,
    required this.missingNutrition,
    required this.spiceNonZero,
    required this.popularityUsable,
    required this.popularityNonZero,
    this.popularityNote,
  });

  factory AdminFoodStats.fromJson(Map<String, dynamic> json) {
    int cover(String key, String field) =>
        ((json[key] as Map<String, dynamic>?)?[field] as num?)?.toInt() ?? 0;
    return AdminFoodStats(
      totalFoods: (json['totalFoods'] as num?)?.toInt() ?? 0,
      activeFoods: (json['activeFoods'] as num?)?.toInt() ?? 0,
      byCategory: [
        for (final c in (json['byCategory'] as List? ?? const []))
          (
            name: (c as Map)['categoryName'] as String? ?? '',
            count: ((c)['count'] as num?)?.toInt() ?? 0,
          ),
      ],
      byDishRole: _counts(json['byDishRole']),
      missingNutrition: _counts(json['missingNutrition']),
      spiceNonZero: cover('spiceCoverage', 'nonZero'),
      popularityUsable: json['popularityUsable'] as bool? ?? false,
      popularityNonZero: cover('popularityCoverage', 'nonZero'),
      popularityNote: json['popularityNote'] as String?,
    );
  }

  final int totalFoods;
  final int activeFoods;
  final List<({String name, int count})> byCategory;
  final Map<String, int> byDishRole;

  /// Per nutrient, how many dishes have no figure for it. A gap here is a
  /// threshold that cannot be checked, not one that is satisfied.
  final Map<String, int> missingNutrition;

  final int spiceNonZero;

  /// **A conclusion, not an empty cell.** False means
  /// `foods.popularity_score` has not been computed from real signals, so
  /// every ranking built on it reflects only how ties were broken.
  final bool popularityUsable;

  final int popularityNonZero;
  final String? popularityNote;
}

/// One medical rule, as §7.11.7 lists it.
class AdminRule {
  const AdminRule({
    required this.id,
    required this.ruleType,
    required this.scope,
    required this.isHard,
    required this.severityMin,
    required this.evidenceLevel,
    this.tagId,
    this.tagName,
    this.nutrient,
    this.comparator,
    this.threshold,
    this.penalty,
    this.note,
  });

  factory AdminRule.fromJson(Map<String, dynamic> json) => AdminRule(
    id: json['id'] as String,
    ruleType: json['ruleType'] as String? ?? '',
    scope: json['scope'] as String? ?? 'per_serving',
    isHard: json['isHard'] as bool? ?? true,
    severityMin: json['severityMin'] as String? ?? 'mild',
    evidenceLevel: json['evidenceLevel'] as String? ?? 'derived',
    tagId: (json['tagId'] as num?)?.toInt(),
    tagName: json['tagName'] as String?,
    nutrient: json['nutrient'] as String?,
    comparator: json['comparator'] as String?,
    threshold: (json['threshold'] as num?)?.toDouble(),
    penalty: (json['penalty'] as num?)?.toDouble(),
    note: json['note'] as String?,
  );

  final String id;

  /// `exclude_tag` · `require_tag` · `nutrient_limit`.
  final String ruleType;

  final String scope;

  /// A hard rule removes the dish; a soft one only penalises it.
  final bool isHard;

  final String severityMin;

  /// `definitional` · `published` · `derived` · `unsupported`. Only a
  /// `published` rule can cite a source in the report.
  final String evidenceLevel;

  final int? tagId;
  final String? tagName;
  final String? nutrient;
  final String? comparator;
  final double? threshold;
  final double? penalty;
  final String? note;

  bool get isTagRule =>
      ruleType == 'exclude_tag' || ruleType == 'require_tag';
}

/// One condition with its rules — §7.11.7.
class AdminCondition {
  const AdminCondition({
    required this.id,
    required this.code,
    required this.nameVi,
    required this.conditionType,
    required this.affectedUsers,
    required this.rules,
    this.description,
  });

  factory AdminCondition.fromJson(Map<String, dynamic> json) =>
      AdminCondition(
        id: (json['id'] as num).toInt(),
        code: json['code'] as String? ?? '',
        nameVi: json['nameVi'] as String? ?? '',
        conditionType: json['conditionType'] as String? ?? '',
        affectedUsers: (json['affectedUsers'] as num?)?.toInt() ?? 0,
        description: json['description'] as String?,
        rules: [
          for (final r in (json['rules'] as List? ?? const []))
            AdminRule.fromJson(r as Map<String, dynamic>),
        ],
      );

  final int id;
  final String code;
  final String nameVi;
  final String conditionType;

  /// How many accounts have declared it, so "too strict" can be read as
  /// "too strict for this many people".
  final int affectedUsers;

  final String? description;
  final List<AdminRule> rules;
}

/// What §7.11.8 measured before it saved.
class RuleImpact {
  const RuleImpact({
    required this.foodsRemaining,
    required this.foodsRemainingTotal,
    required this.emptyRequiredRoles,
    required this.affectedUsers,
    required this.plansToRegenerate,
  });

  factory RuleImpact.fromJson(Map<String, dynamic> json) => RuleImpact(
    foodsRemaining: _counts(json['foodsRemaining']),
    foodsRemainingTotal:
        (json['foodsRemainingTotal'] as num?)?.toInt() ?? 0,
    emptyRequiredRoles: [
      for (final r in (json['emptyRequiredRoles'] as List? ?? const []))
        r.toString(),
    ],
    affectedUsers: (json['affectedUsers'] as num?)?.toInt() ?? 0,
    plansToRegenerate: (json['plansToRegenerate'] as num?)?.toInt() ?? 0,
  );

  /// Per `dish_role`, which is the figure that binds: 300 dishes left with
  /// none of them `main` assembles nothing.
  final Map<String, int> foodsRemaining;

  final int foodsRemainingTotal;

  /// Non-empty is why §7.11.8 answers `422` instead of saving.
  final List<String> emptyRequiredRoles;

  final int affectedUsers;

  /// Future plans held by users with the condition. Nothing is rebuilt
  /// automatically — the figure is there so a person can decide.
  final int plansToRegenerate;
}

/// One catalogue dish as §7.11.1 lists it, with what it is missing.
class AdminFood {
  const AdminFood({
    required this.brief,
    required this.isActive,
    required this.missingNutrients,
  });

  factory AdminFood.fromJson(Map<String, dynamic> json) => AdminFood(
    brief: FoodBrief.fromJson(json),
    isActive: json['isActive'] as bool? ?? true,
    missingNutrients: [
      for (final n in (json['missingNutrients'] as List? ?? const []))
        n.toString(),
    ],
  );

  final FoodBrief brief;
  final bool isActive;

  /// The `food_nutrition` columns that are `NULL`. These are the dishes the
  /// F1 filter has to skip for want of a figure.
  final List<String> missingNutrients;
}

Map<String, int> _counts(Object? raw) => switch (raw) {
  final Map<String, dynamic> m => {
    for (final e in m.entries) e.key: (e.value as num?)?.toInt() ?? 0,
  },
  _ => const {},
};

/// §7.11 — the four administration screens.
///
/// Every call here answers `403 ADMIN_REQUIRED` for an account without the
/// role, which is the check that matters: the token's own claim decides, not
/// anything this app believes about itself.
class AdminApi {
  const AdminApi(this._client);

  final ApiClient _client;

  /// §7.11.3 — accounts.
  Future<AdminPage<AdminUser>> users({
    String? role,
    bool? isActive,
    String? stage,
    String? query,
    int page = 1,
    int pageSize = 20,
  }) async {
    final json = await _client.get(
      '/admin/users',
      query: {
        'role': ?role,
        'isActive': ?isActive?.toString(),
        'stage': ?stage,
        'q': ?query,
        'page': '$page',
        'pageSize': '$pageSize',
      },
    );
    return parsed(() => _page(json, AdminUser.fromJson));
  }

  /// §7.11.4 — lock or unlock one account.
  ///
  /// [reason] is required when locking: it goes to the log, there being no
  /// column for it. Answers `409 SELF_LOCK_FORBIDDEN` for an administrator
  /// locking the account they are signed in with.
  Future<({AdminUser user, int sessionsRevoked})> setActive(
    String id, {
    required bool isActive,
    String? reason,
  }) async {
    final json = await _client.patch(
      '/admin/users/$id',
      body: {'isActive': isActive, 'reason': ?reason},
    );
    return parsed(
      () => (
        user: AdminUser.fromJson(json['user'] as Map<String, dynamic>),
        sessionsRevoked: (json['sessionsRevoked'] as num?)?.toInt() ?? 0,
      ),
    );
  }

  /// §7.11.5 — the cohort's figures, anonymous throughout.
  Future<AdminUserStats> userStats({DateTime? from, DateTime? to}) async {
    final json = await _client.get(
      '/admin/stats/users',
      query: {'from': ?_day(from), 'to': ?_day(to)},
    );
    return parsed(() => AdminUserStats.fromJson(json));
  }

  /// §7.11.6 — the catalogue's figures.
  Future<AdminFoodStats> foodStats() async {
    final json = await _client.get('/admin/stats/foods');
    return parsed(() => AdminFoodStats.fromJson(json));
  }

  /// §7.11.1 — catalogue dishes, with the gaps that make F1 skip them.
  Future<AdminPage<AdminFood>> foods({
    bool? hasMissingNutrition,
    String? dishRole,
    int page = 1,
    int pageSize = 20,
  }) async {
    final json = await _client.get(
      '/admin/foods',
      query: {
        'hasMissingNutrition': ?hasMissingNutrition?.toString(),
        'dishRole': ?dishRole,
        'page': '$page',
        'pageSize': '$pageSize',
      },
    );
    return parsed(() => _page(json, AdminFood.fromJson));
  }

  /// §7.11.2 — edit one catalogue dish.
  ///
  /// Only the fields given are sent, so a form can save the one figure it
  /// was opened to fill in without having to repeat the rest.
  ///
  /// **`featureVectorStale` in the answer is the part that matters.**
  /// Seven of the twenty dimensions of a dish's feature vector come
  /// straight off these columns, and the category decides the one-hot
  /// block, so editing any of them leaves the stored vector describing a
  /// dish that no longer exists. Nothing breaks and nothing is logged —
  /// the model simply scores the dish by numbers it no longer has.
  ///
  /// Refuses a dish owned by a user (`403`): an administrator edits the
  /// shared catalogue, not somebody's private data.
  Future<({AdminFood food, bool featureVectorStale})> updateFood(
    String id, {
    String? name,
    String? categoryId,
    String? dishRole,
    int? servingSizeG,
    int? spiceLevel,
    bool? isActive,
    Map<String, double?>? nutrition,
  }) async {
    final json = await _client.put(
      '/admin/foods/$id',
      body: {
        'name': ?name,
        'categoryId': ?categoryId,
        'dishRole': ?dishRole,
        'servingSizeG': ?servingSizeG,
        'spiceLevel': ?spiceLevel,
        'isActive': ?isActive,
        'nutrition': ?nutrition,
      },
    );
    return parsed(
      () => (
        food: AdminFood.fromJson(json['food'] as Map<String, dynamic>),
        featureVectorStale: json['featureVectorStale'] as bool? ?? false,
      ),
    );
  }

  /// §7.11.7 — every condition with its rules.
  Future<List<AdminCondition>> conditions() async {
    final rows = await _client.getList('/admin/conditions');
    return parsed(() => [
      for (final c in rows)
        AdminCondition.fromJson(c as Map<String, dynamic>),
    ]);
  }

  /// §7.11.8 — save one rule, but only if the catalogue survives it.
  ///
  /// The server tries the rule against the real F1 filter before storing
  /// anything, and answers `422 RULE_TOO_RESTRICTIVE` when it would leave a
  /// required dish role empty. A `503 ML_UNAVAILABLE` means the trial could
  /// not be run — and then nothing is saved, which is the point.
  Future<({AdminRule rule, RuleImpact impact})> saveRule(
    String id,
    Map<String, Object?> body,
  ) async {
    final json = await _client.put('/admin/condition-rules/$id', body: body);
    return parsed(
      () => (
        rule: AdminRule.fromJson(json['rule'] as Map<String, dynamic>),
        impact: RuleImpact.fromJson(json['impact'] as Map<String, dynamic>),
      ),
    );
  }

  static AdminPage<T> _page<T>(
    Map<String, dynamic> json,
    T Function(Map<String, dynamic>) item,
  ) => AdminPage<T>(
    items: [
      for (final row in (json['items'] as List? ?? const []))
        item(row as Map<String, dynamic>),
    ],
    page: (json['page'] as num?)?.toInt() ?? 1,
    pageSize: (json['pageSize'] as num?)?.toInt() ?? 0,
    totalItems: (json['totalItems'] as num?)?.toInt() ?? 0,
    totalPages: (json['totalPages'] as num?)?.toInt() ?? 0,
  );

  /// `yyyy-MM-dd` in the local calendar — see `DiaryApi._day`.
  static String? _day(DateTime? date) => date == null
      ? null
      : '${date.year.toString().padLeft(4, '0')}-'
            '${date.month.toString().padLeft(2, '0')}-'
            '${date.day.toString().padLeft(2, '0')}';
}
