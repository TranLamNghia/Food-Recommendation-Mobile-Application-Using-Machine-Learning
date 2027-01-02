// ONLINE: §7.11, the administration group. There is no offline counterpart
// and there deliberately is none — these screens report what the SERVER
// holds, and a mock of them would report what this app made up.

import 'api_client.dart';
import 'failure.dart';
import '../models/food_brief.dart';
import 'food_api.dart';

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
      missingNutrition: {
        for (final MapEntry(:key, :value) in _counts(
          json['missingNutrition'],
        ).entries)
          _camel(key): value,
      },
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
/// Everything `PUT /admin/foods/{id}` needs in order to change ONE thing.
///
/// §7.11.2 is a **full replacement**, not a patch: its body is §7.5.3's,
/// every required field included, and the nutrition object replaces the
/// whole row. Three columns the schema declares `NOT NULL` become `0` when
/// they are left out, the rest become `NULL`, and `tagIds` replaces the tag
/// set wholesale -- so a body without it DELETES every tag the dish has,
/// allergen tags among them.
///
/// `GET /admin/foods` cannot supply any of that: its elements are §7.5.1's
/// list shape, which carries only energy and serving size. So the form reads
/// the dish from §7.5.2 first, fills every field with what is there, and
/// sends the lot back with the one correction folded in. Anything less and
/// a dish loses its figures, its description or -- worst -- the allergen
/// tag that was keeping it away from somebody.
class AdminFoodDetail {
  const AdminFoodDetail({
    required this.id,
    required this.name,
    required this.description,
    required this.categoryId,
    required this.dishRole,
    required this.spiceLevel,
    required this.imageUrl,
    required this.servingSizeG,
    required this.nutrition,
    required this.tagIds,
  });

  factory AdminFoodDetail.fromJson(Map<String, dynamic> json) {
    final nutrition = json['nutrition'] as Map<String, dynamic>? ?? const {};
    final category = json['category'] as Map<String, dynamic>? ?? const {};

    // Keyed by the name the REQUEST uses, so the form can hand the map
    // straight back. Energy is the one that differs: `caloriesKcal` comes
    // back, `calories` goes in.
    double? num_(String key) => (nutrition[key] as num?)?.toDouble();
    final figures = <String, double?>{
      'calories': num_('caloriesKcal'),
      'proteinG': num_('proteinG'),
      'carbsG': num_('carbsG'),
      'fatG': num_('fatG'),
      'fiberG': num_('fiberG'),
      'sugarG': num_('sugarG'),
      'sodiumMg': num_('sodiumMg'),
      'purineMg': num_('purineMg'),
    };

    return AdminFoodDetail(
      id: json['id'] as String? ?? '',
      name: json['name'] as String? ?? '',
      description: json['description'] as String?,
      categoryId: category['id'] as String? ?? '',
      dishRole: json['dishRole'] as String? ?? '',
      spiceLevel: (json['spiceLevel'] as num?)?.toInt() ?? 0,
      imageUrl: json['imageUrl'] as String?,
      servingSizeG: (nutrition['servingSizeG'] as num?)?.toInt(),
      nutrition: figures,
      tagIds: [
        for (final tag in (json['tags'] as List? ?? const []))
          if ((tag as Map<String, dynamic>)['id'] case final num id)
            id.toInt(),
      ],
    );
  }

  final String id;
  final String name;
  final String? description;
  final String categoryId;
  final String dishRole;
  final int spiceLevel;

  /// The dish's photo. `null` for most of the catalogue — 771 dishes and
  /// almost none carries one yet.
  final String? imageUrl;

  final int? servingSizeG;

  /// Keyed as the request expects; a `null` value means the column is
  /// genuinely empty, which is the thing the form exists to fix.
  final Map<String, double?> nutrition;

  /// Sent back unchanged. Dropping one is how an allergen tag disappears.
  final List<int> tagIds;
}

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
        _camel(n.toString()),
    ],
  );

  final FoodBrief brief;
  final bool isActive;

  /// The `food_nutrition` columns that are `NULL`. These are the dishes the
  /// F1 filter has to skip for want of a figure.
  final List<String> missingNutrients;
}

/// The server names a gap by its COLUMN, `sugar_g`; everything else in the
/// API, and every screen here, says `sugarG`.
String _camel(String column) => column.replaceAllMapped(
  RegExp('_([a-z])'),
  (m) => m[1]!.toUpperCase(),
);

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
/// A background job §7.11.10 or §7.11.11 just started.
///
/// Both endpoints answer `202` and return: the work is queued on the ML
/// service, not done. **There is no endpoint to ask how it is getting on**
/// — the only honest thing the screen can show is that it was accepted,
/// and what it was given.
class MlJob {
  const MlJob({
    required this.jobId,
    required this.status,
    required this.startedAt,
    this.datasetVersion,
  });

  factory MlJob.fromJson(Map<String, dynamic> json) => MlJob(
    jobId: json['jobId'] as String? ?? '',
    status: json['status'] as String? ?? '',
    startedAt: json['startedAt'] as String? ?? '',
    datasetVersion: json['datasetVersion'] as String?,
  );

  final String jobId;
  final String status;
  final String startedAt;

  /// Only a dataset build returns this. Echoed by the server because the
  /// caller may have left the name to it — and it is exactly what the next
  /// train call has to be given.
  final String? datasetVersion;
}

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
    String? query,
    String? categoryId,
    bool? isActive,
    bool? hasMissingNutrition,
    String? dishRole,
    int page = 1,
    int pageSize = 20,
  }) async {
    final json = await _client.get(
      '/admin/foods',
      query: {
        'q': ?query,
        'categoryId': ?categoryId,
        'isActive': ?isActive?.toString(),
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
  /// §7.11.1 gives the list; this gives the one dish, in full.
  ///
  /// It calls §7.5.2 rather than an administration endpoint, because the
  /// group has none that returns a whole dish -- and §7.5.2 already carries
  /// every field §7.11.2 requires back, tags included. The one field it adds
  /// that does not belong to an administrator (`isSafeForUser`, measured
  /// against the CALLER's own profile) is simply not read here.
  Future<AdminFoodDetail> foodDetail(String id) async {
    final json = await _client.get('/foods/$id');
    return parsed(() => AdminFoodDetail.fromJson(json));
  }

  /// §7.3.3 — the food groups, for the "add a dish" form.
  ///
  /// A lookup endpoint rather than an administration one: the groups are
  /// the same list the app browses by, and a second copy under
  /// `/admin/` would be a second thing to keep in step.
  Future<List<FoodCategory>> categories() async {
    final rows = await _client.getList('/food-categories');
    return parsed(() => [
      for (final row in rows)
        FoodCategory.fromJson(row as Map<String, dynamic>),
    ]);
  }

  /// §7.3.2 — every tag. An administrator may set any of them, unlike a
  /// user on their own dish.
  Future<List<FoodTag>> tags() async {
    final rows = await _client.getList('/tags');
    return parsed(() => [
      for (final row in rows) FoodTag.fromJson(row as Map<String, dynamic>),
    ]);
  }

  /// §7.11.9 — add a dish to the SHARED catalogue.
  ///
  /// Not `POST /foods`, which writes a dish belonging to the caller and
  /// visible to nobody else. This one writes `owner_id = NULL`: a dish
  /// every plan for every user is built from.
  ///
  /// [nutrition] is keyed as the request expects. Energy is required; a
  /// key left out stays empty in the database rather than becoming 0,
  /// because a 0 typed for "I do not know" is believed by the safety
  /// filter.
  Future<AdminFood> createFood({
    required String name,
    required String categoryId,
    required String dishRole,
    required int servingSizeG,
    required Map<String, double?> nutrition,
    int spiceLevel = 0,
    String? description,
    String? imageUrl,
    List<int> tagIds = const [],
  }) async {
    final json = await _client.post(
      '/admin/foods',
      body: {
        'name': name,
        'categoryId': categoryId,
        'dishRole': dishRole,
        'servingSizeG': servingSizeG,
        'spiceLevel': spiceLevel,
        'description': ?description,
        'imageUrl': ?imageUrl,
        'tagIds': tagIds,
        'nutrition': nutrition,
      },
    );
    return parsed(() => AdminFood.fromJson(json));
  }

  /// §7.11.2 — replace one dish.
  ///
  /// Every argument is required, and that is the endpoint's shape, not a
  /// precaution: the body replaces the dish. Leaving `tagIds` out removes
  /// every tag; leaving a macro out writes `0` over whatever was there.
  /// Build the arguments from [foodDetail], never from a list element.
  Future<({AdminFood food, bool featureVectorStale})> updateFood(
    String id, {
    required String name,
    required String categoryId,
    required String dishRole,
    required int servingSizeG,
    required int spiceLevel,
    required bool isActive,
    required Map<String, double?> nutrition,
    required List<int> tagIds,
    String? description,
    String? imageUrl,
  }) async {
    final json = await _client.put(
      '/admin/foods/$id',
      body: {
        'name': name,
        'categoryId': categoryId,
        'dishRole': dishRole,
        'servingSizeG': servingSizeG,
        'spiceLevel': spiceLevel,
        'isActive': isActive,
        'description': ?description,
        // Sent even when null: §7.11.2 REPLACES the dish, so leaving the
        // key out is how a photo is removed, not how it is kept.
        'imageUrl': imageUrl,
        'tagIds': tagIds,
        // Null-valued keys are kept on purpose: a column the dish really
        // has no figure for must go back as `null`, not be dropped, or the
        // read-modify-write below stops being faithful.
        'nutrition': nutrition,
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

  /// §7.11.10 — rebuild `ml_training_samples` from every signal now stored.
  ///
  /// Every field is optional. Leaving [version] out is the documented way:
  /// the ML service names it for the minute, so each run gets a fresh
  /// version and nobody has to invent a name. At most 15 characters when
  /// given — the model name grown from it has to fit a column of 20.
  Future<MlJob> buildDataset({
    String? version,
    double? negativeRatio,
    String? negativePool,
    int? folds,
    int? seed,
  }) async {
    final json = await _client.post(
      '/admin/models/dataset',
      body: {
        'version': ?version,
        'negativeRatio': ?negativeRatio,
        'negativePool': ?negativePool,
        'folds': ?folds,
        'seed': ?seed,
      },
    );
    return parsed(() => MlJob.fromJson(json));
  }

  /// §7.11.11 — fit a model to a dataset version that already exists.
  ///
  /// [datasetVersion] is required and has no default, here as on the
  /// server: "the newest" would refit yesterday's rows whenever a build
  /// failed, and report success.
  Future<MlJob> trainModel({
    required String datasetVersion,
    String? algorithm,
    bool activate = false,
  }) async {
    final json = await _client.post(
      '/admin/models/train',
      body: {
        'datasetVersion': datasetVersion,
        'algorithm': ?algorithm,
        'activate': activate,
      },
    );
    return parsed(() => MlJob.fromJson(json));
  }

  /// `yyyy-MM-dd` in the local calendar — see `DiaryApi._day`.
  static String? _day(DateTime? date) => date == null
      ? null
      : '${date.year.toString().padLeft(4, '0')}-'
            '${date.month.toString().padLeft(2, '0')}-'
            '${date.day.toString().padLeft(2, '0')}';
}
