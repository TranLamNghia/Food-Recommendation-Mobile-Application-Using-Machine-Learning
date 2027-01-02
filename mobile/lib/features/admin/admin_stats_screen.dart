// ONLINE ONLY: §7.11.5 and §7.11.6 — what the system holds, as figures.
//
// This screen exists to be looked at by someone deciding whether the data
// is good enough to draw a conclusion from. So it reports the gaps as
// loudly as the totals: a nutrient missing from 611 of 771 dishes is a
// threshold that CANNOT BE CHECKED, and a screen that showed only "771
// dishes" would be hiding exactly the thing worth knowing.

import 'package:flutter/material.dart';

import '../../core/theme/app_colors.dart';
import '../../core/widgets/app_card.dart';
import '../../data/api/admin_api.dart';
import '../../data/api/failure.dart';
import '../../data/session.dart';

/// Vietnamese for the `ml_training_samples.source` ENUM — §7.11.5's keys.
///
/// Keyed on the seven values the column really holds. An earlier version of
/// the specification wrote `rating` and `onboarding_swipe`, neither of which
/// is in the ENUM, so a screen reading those showed every cell as 0 with no
/// error anywhere.
const _sourceLabels = <String, String>{
  'feedback': 'Chấm sao',
  'diary': 'Ghi nhật ký',
  'swipe': 'Vuốt thẻ',
  'plan_kept': 'Giữ trong thực đơn',
  'plan_replaced': 'Đổi đi',
  'plan_skipped': 'Bỏ qua',
  'random_neg': 'Mẫu âm sinh ra',
};

/// Vietnamese for `foods.dish_role`.
const _roleLabels = <String, String>{
  'main': 'Món chính',
  'side_protein': 'Món mặn',
  'side_veg': 'Món rau',
  'soup': 'Món canh',
  'snack': 'Món ăn nhẹ',
  'dessert': 'Tráng miệng',
  'drink': 'Đồ uống',
};

/// Vietnamese for the four stages of §4.5.
const _stageLabels = <String, String>{
  'cold': 'Giai đoạn 0 — quy tắc',
  'content': 'Giai đoạn 1 — nội dung',
  'hybrid': 'Chuyển tiếp',
  'ml': 'Giai đoạn 2 — mô hình',
};

/// Vietnamese for the `food_nutrition` columns §7.11.6 counts gaps in.
const _nutrientLabels = <String, String>{
  'purineMg': 'Purin',
  'fiberG': 'Chất xơ',
  'sugarG': 'Đường',
  'sodiumMg': 'Natri',
  'proteinG': 'Đạm',
  'carbsG': 'Bột đường',
  'fatG': 'Béo',
  'caloriesKcal': 'Năng lượng',
  'cholesterolMg': 'Cholesterol',
  'calciumMg': 'Canxi',
  'ironMg': 'Sắt',
  'zincMg': 'Kẽm',
  'vitaminAMcg': 'Vitamin A',
  'vitaminCMg': 'Vitamin C',
};

/// The window the signals card counts over.
enum _Window {
  week('7 ngày qua', 7),
  month('30 ngày qua', 30),
  quarter('90 ngày qua', 90),
  all('Từ trước tới nay', null),
  custom('Chọn ngày…', null);

  const _Window(this.label, this.days);

  final String label;
  final int? days;
}

String _date(DateTime d) => '${d.day}/${d.month}/${d.year}';

String _label(Map<String, String> from, String key) => from[key] ?? key;

/// The figures view, for the console's content area — see `admin_shell`.
///
/// No `Scaffold` and no `AppBar` of its own: the shell owns the frame, the
/// rail and the title, and a view that brought its own would nest one
/// scaffold inside another.
class AdminStatsView extends StatefulWidget {
  const AdminStatsView({super.key});

  @override
  State<AdminStatsView> createState() => _AdminStatsViewState();
}

class _AdminStatsViewState extends State<AdminStatsView> {
  AdminUserStats? _users;
  AdminFoodStats? _foods;

  /// Accounts whose email ends this way were loaded by
  /// `tools/data/import_simulation.py`, never registered by anybody. The suffix
  /// is the marker because it is the one the importer already writes --
  /// `.invalid` is reserved by RFC 2606 precisely so that it can never be
  /// a real address.
  static const _simulatedEmailSuffix = '@local.invalid';
  int? _simulatedUsers;
  AdminUserStats? _signals;

  _Window _window = _Window.month;
  DateTimeRange? _custom;
  int _asked = 0;

  ({DateTime? from, DateTime? to}) get _range {
    final now = DateTime.now();
    return switch (_window) {
      _Window.custom => (from: _custom?.start, to: _custom?.end),
      _Window(days: final int days) => (
        from: now.subtract(Duration(days: days - 1)),
        to: now,
      ),
      _ => (from: null, to: null),
    };
  }

  Future<void> _pick(_Window window) async {
    final previous = (_window, _custom);
    if (window == _Window.custom) {
      final now = DateTime.now();
      final picked = await showDateRangePicker(
        context: context,
        initialEntryMode: DatePickerEntryMode.input,
        firstDate: DateTime(2026),
        lastDate: now,
        initialDateRange: _custom,
        helpText: 'Khoảng ngày',
        // Flutter's own Vietnamese hint says mm/dd while it reads dd/mm.
        fieldStartHintText: 'dd/mm/yyyy',
        fieldEndHintText: 'dd/mm/yyyy',
        cancelText: 'Hủy',
        confirmText: 'Xem',
        saveText: 'Xem',
        fieldStartLabelText: 'Từ ngày',
        fieldEndLabelText: 'Đến ngày',
        errorFormatText: 'Ngày không đúng định dạng',
        errorInvalidText: 'Ngày ngoài khoảng cho phép',
        errorInvalidRangeText: 'Ngày bắt đầu phải trước ngày kết thúc',
      );
      if (picked == null || !mounted) return;
      _custom = picked;
    }
    final api = SessionScope.of(context).admin;
    if (api == null) return;
    final messenger = ScaffoldMessenger.of(context);
    setState(() => _window = window);
    final asked = ++_asked;
    try {
      final range = _range;
      final signals = await api.userStats(from: range.from, to: range.to);
      if (mounted && asked == _asked) setState(() => _signals = signals);
    } on ApiFailure catch (failure) {
      if (!mounted || asked != _asked) return;
      // Back to the window the figures on screen are really about.
      setState(() {
        _window = previous.$1;
        _custom = previous.$2;
      });
      messenger.showSnackBar(SnackBar(content: Text(failure.message)));
    }
  }

  ApiFailure? _error;
  bool _loading = true;
  bool _started = false;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (_started) return;
    _started = true;
    _load();
  }

  Future<void> _load() async {
    final api = SessionScope.of(context).admin;
    if (api == null) return;
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      // TWO CALLS, and the difference between them is the point.
      //
      // The population card counts every account there has ever been, so it
      // can be compared against the simulated count below — which §7.11.3's
      // `q` filter answers for all time and cannot answer for a window.
      // Asking the population with a date range and the provenance without
      // one subtracts an all-time 50 from a thirty-day 5 and reports −45
      // people, which is what this used to do.
      //
      // The signals card is the one that wants a window, and the reader
      // picks it. It opens on thirty days: long enough for the weekly
      // counts to have more than one bar, short enough to still describe
      // the system as it is.
      final range = _range;
      final users = await api.userStats();
      final signals = await api.userStats(from: range.from, to: range.to);
      final foods = await api.foodStats();

      // How many of those accounts are simulated. §7.11.5 reports a total
      // and nothing about provenance, so the count comes from §7.11.3's
      // own `q` filter instead -- one extra request, no change to the
      // server, no departure from the specification.
      //
      // The reason it is asked at all: fifty of these accounts are not
      // people. Their bodies come from `ObesityDataSet`, a published
      // dataset three quarters of which is SMOTE-interpolated, and their
      // tastes from `tools/data/gen_taste_vectors.py`. That is a documented
      // method -- `ML_PIPELINE.md` §11.4, "dùng khi chưa có dữ liệu người
      // thật" -- and documented methods survive being looked at. What
      // does not survive is a screen reporting "51 người dùng" to someone
      // who then asks who they are.
      final simulated = await api.users(
        query: _simulatedEmailSuffix,
        pageSize: 1,
      );
      if (mounted) {
        setState(() {
          _simulatedUsers = simulated.totalItems;
          _users = users;
          _signals = signals;
          _foods = foods;
        });
      }
    } on ApiFailure catch (failure) {
      if (mounted) setState(() => _error = failure);
    } finally {
      if (mounted) setState(() => _loading = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return switch ((_loading, _error, _users, _foods)) {
      (true, _, _, _) => const Center(child: CircularProgressIndicator()),
      (_, final ApiFailure f, _, _) => _Failed(failure: f, onRetry: _load),
      (_, _, final AdminUserStats u, final AdminFoodStats f) => _Body(
        users: u,
        signals: _signals ?? u,
        foods: f,
        simulated: _simulatedUsers,
        window: _window,
        custom: _custom,
        onWindow: _pick,
        onRefresh: _load,
      ),
      _ => const SizedBox.shrink(),
    };
  }
}

class _Body extends StatelessWidget {
  const _Body({
    required this.users,
    required this.signals,
    required this.foods,
    required this.simulated,
    required this.window,
    required this.custom,
    required this.onWindow,
    required this.onRefresh,
  });

  final AdminUserStats users;

  /// The same shape as [users], counted over [window].
  final AdminUserStats signals;

  final AdminFoodStats foods;
  final int? simulated;
  final _Window window;
  final DateTimeRange? custom;
  final ValueChanged<_Window> onWindow;
  final VoidCallback onRefresh;

  @override
  Widget build(BuildContext context) {
    // Two columns where there is room, one where there is not. The four
    // cards are independent of each other, so they reflow without losing
    // any meaning — which is the whole reason a console is worth a wide
    // window in the first place.
    final twoUp = MediaQuery.of(context).size.width >= 820;
    final cards = <Widget>[
      _UsersCard(stats: users, simulated: simulated),
      _SignalsCard(
        stats: signals,
        window: window,
        custom: custom,
        onWindow: onWindow,
      ),
      _CatalogueCard(stats: foods),
      _GapsCard(stats: foods),
    ];

    return ListView(
      padding: const EdgeInsets.fromLTRB(28, 0, 28, 32),
      children: [
        Align(
          alignment: Alignment.centerRight,
          child: TextButton.icon(
            onPressed: onRefresh,
            icon: const Icon(Icons.refresh_rounded, size: 18),
            label: const Text('Đo lại'),
          ),
        ),
        const SizedBox(height: 8),
        if (!twoUp)
          for (final card in cards) ...[card, const SizedBox(height: 14)]
        else
          Row(
            crossAxisAlignment: CrossAxisAlignment.start,
            children: [
              Expanded(
                child: Column(
                  children: [cards[0], const SizedBox(height: 14), cards[2]],
                ),
              ),
              const SizedBox(width: 14),
              Expanded(
                child: Column(
                  children: [cards[1], const SizedBox(height: 14), cards[3]],
                ),
              ),
            ],
          ),
      ],
    );
  }
}

class _UsersCard extends StatelessWidget {
  const _UsersCard({required this.stats, required this.simulated});

  final AdminUserStats stats;

  /// How many of [stats] are simulated, or `null` if it could not be
  /// counted. Never silently treated as zero: "we did not ask" and
  /// "we asked and the answer was none" are different claims, and only
  /// one of them is safe to put on a screen.
  final int? simulated;

  @override
  Widget build(BuildContext context) {
    // `noProfile` is NOT folded into `cold`. An account that has given no
    // signal is at stage 0; an account with no profile row has not been
    // measured at all, and the two want different answers.
    final total = stats.totalUsers;
    return AppCard(
      title: 'Người dùng',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          _Big(value: '$total', label: 'tài khoản'),
          const SizedBox(height: 4),
          // Said here, on the same card as the total, because this is the
          // number somebody will quote. A total that does not say what it
          // is made of invites the question it cannot answer.
          if (simulated case final int count when count > 0) ...[
            const SizedBox(height: 10),
            _Provenance(real: total - count, simulated: count),
            const SizedBox(height: 10),
          ],
          _Line(
            label: 'Đã hoàn tất khảo sát',
            value: '${stats.onboardingCompletionPct.toStringAsFixed(1)} %',
          ),
          const Divider(height: 22),
          for (final stage in const ['cold', 'content', 'hybrid', 'ml'])
            _Bar(
              label: _label(_stageLabels, stage),
              count: stats.byStage[stage] ?? 0,
              total: total,
            ),
          if (stats.noProfile > 0)
            _Bar(
              label: 'Chưa có hồ sơ sở thích',
              count: stats.noProfile,
              total: total,
              muted: true,
            ),
          if (stats.topConditions.isNotEmpty) ...[
            const Divider(height: 22),
            const _Caption('Bệnh lý được khai nhiều nhất'),
            const SizedBox(height: 8),
            for (final c in stats.topConditions.take(5))
              _Line(label: c.name, value: '${c.users} người'),
          ],
        ],
      ),
    );
  }
}

class _SignalsCard extends StatelessWidget {
  const _SignalsCard({
    required this.stats,
    required this.window,
    required this.custom,
    required this.onWindow,
  });

  final AdminUserStats stats;
  final _Window window;
  final DateTimeRange? custom;
  final ValueChanged<_Window> onWindow;

  @override
  Widget build(BuildContext context) {
    final sources = stats.bySignalSource;
    final total = sources.values.fold(0, (a, b) => a + b);
    // The two that carry the heaviest label weights. If they are 0 the
    // training set has nothing from a meal anybody actually ate, which is
    // the single most important thing this screen can say.
    final strong = (sources['feedback'] ?? 0) + (sources['diary'] ?? 0);

    return AppCard(
      title: 'Tín hiệu huấn luyện',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Wrap(
            spacing: 8,
            runSpacing: 8,
            children: [
              for (final w in _Window.values)
                ChoiceChip(
                  label: Text(switch ((w, custom)) {
                    (_Window.custom, final DateTimeRange r)
                        when window == _Window.custom =>
                      '${_date(r.start)} – ${_date(r.end)}',
                    _ => w.label,
                  }),
                  selected: w == window,
                  onSelected: (_) => onWindow(w),
                ),
            ],
          ),
          const SizedBox(height: 12),
          _Big(value: '$total', label: 'tín hiệu, trên một tập dữ liệu'),
          const SizedBox(height: 4),
          _Line(
            label: 'Tài khoản tạo trong khoảng này',
            value: '${stats.totalUsers}',
          ),
          const SizedBox(height: 12),
          if (total == 0)
            const _Warning(
              'Không có tín hiệu nào trong khoảng thời gian này. Chọn khoảng '
              'dài hơn để xem các tín hiệu đã thu.',
            )
          else if (strong == 0)
            const _Warning(
              'Chưa có tín hiệu nào từ bữa ăn thật. Chấm sao mang trọng số '
              '1.0 và ghi nhật ký 0.9 — cao nhất trong tập huấn luyện — nên '
              'khi cả hai bằng 0 thì mô hình chỉ học từ lượt vuốt (0.7) và '
              'mẫu âm sinh ra.',
            ),
          const SizedBox(height: 4),
          for (final key in _sourceLabels.keys)
            _Bar(
              label: _label(_sourceLabels, key),
              count: sources[key] ?? 0,
              total: total,
              muted: key == 'random_neg',
            ),
          if (stats.signalsByWeek.isNotEmpty) ...[
            const Divider(height: 22),
            const _Caption('Theo tuần ISO'),
            const SizedBox(height: 8),
            // The newest twelve: the server lists them oldest first.
            for (final w in stats.signalsByWeek.reversed.take(12))
              _Line(label: w.week, value: '${w.count}'),
          ],
        ],
      ),
    );
  }
}

class _CatalogueCard extends StatelessWidget {
  const _CatalogueCard({required this.stats});

  final AdminFoodStats stats;

  @override
  Widget build(BuildContext context) {
    final roles = stats.byDishRole;
    final total = roles.values.fold(0, (a, b) => a + b);
    return AppCard(
      title: 'Danh mục món',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          _Big(value: '${stats.totalFoods}', label: 'món'),
          const SizedBox(height: 4),
          _Line(label: 'Đang bật', value: '${stats.activeFoods}'),
          const Divider(height: 22),
          const _Caption('Theo vai trò trong bữa'),
          const SizedBox(height: 8),
          for (final role in _roleLabels.keys)
            _Bar(
              label: _label(_roleLabels, role),
              count: roles[role] ?? 0,
              total: total,
            ),
          if (stats.byCategory.isNotEmpty) ...[
            const Divider(height: 22),
            const _Caption('Theo nhóm món'),
            const SizedBox(height: 8),
            for (final c in stats.byCategory)
              _Bar(
                label: c.name,
                count: c.count,
                total: stats.byCategory.fold(0, (a, b) => a + b.count),
              ),
          ],
        ],
      ),
    );
  }
}

/// The gaps — the half of §7.11.6 that decides what may be concluded.
class _GapsCard extends StatelessWidget {
  const _GapsCard({required this.stats});

  final AdminFoodStats stats;

  @override
  Widget build(BuildContext context) {
    final missing =
        stats.missingNutrition.entries.where((e) => e.value > 0).toList()
          ..sort((a, b) => b.value.compareTo(a.value));

    return AppCard(
      title: 'Chỗ trống trong dữ liệu',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          if (missing.isEmpty)
            const Text(
              'Mọi món đều có đủ số liệu dinh dưỡng.',
              style: TextStyle(fontSize: 14, color: AppColors.textSecondary),
            )
          else ...[
            const _Warning(
              'Món thiếu số liệu bị bộ lọc an toàn BỎ QUA, không phải coi '
              'là đạt. Một ngưỡng không kiểm được thì không kết luận được.',
            ),
            const SizedBox(height: 8),
            for (final e in missing)
              _Line(
                label: _label(_nutrientLabels, e.key),
                value: '${e.value} / ${stats.totalFoods} món thiếu',
              ),
          ],
          const Divider(height: 22),
          _Line(
            label: 'Mức cay khác 0',
            value: '${stats.spiceNonZero} / ${stats.totalFoods} món',
          ),
          _Line(
            label: 'Độ phổ biến khác 0',
            value: '${stats.popularityNonZero} / ${stats.totalFoods} món',
          ),
          if (!stats.popularityUsable) ...[
            const SizedBox(height: 10),
            _Warning(
              stats.popularityNote ??
                  'Độ phổ biến chưa tính từ tín hiệu thật, nên mọi bảng xếp '
                      'hạng dựa vào nó chỉ phản ánh cách phá hòa.',
            ),
          ],
        ],
      ),
    );
  }
}

// ── Small pieces ──────────────────────────────────────────────────────

/// Where the accounts came from, said on the card that counts them.
///
/// Fifty of them are not people. Their bodies are rows of
/// `ObesityDataSet` -- a published dataset, three quarters of it
/// SMOTE-interpolated -- and their tastes come from
/// `tools/data/gen_taste_vectors.py`. `ML_PIPELINE.md` §11.4 states the method
/// and the reason: there was no real-user data to train on yet.
///
/// That is a defensible method. What is not defensible is a screen
/// reporting a total that reads as fifty-one people. The difference
/// between the two is this widget — and it costs nothing, because the
/// method was always going to be in the report anyway. A reader who
/// learns it from the system trusts the system; one who learns it by
/// asking does not.
class _Provenance extends StatelessWidget {
  const _Provenance({required this.real, required this.simulated});

  final int real;
  final int simulated;

  @override
  Widget build(BuildContext context) => Container(
    width: double.infinity,
    padding: const EdgeInsets.fromLTRB(12, 10, 12, 12),
    decoration: BoxDecoration(
      color: AppColors.surfaceMuted,
      borderRadius: BorderRadius.circular(10),
    ),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Row(
          children: [
            Expanded(
              child: _Half(count: real, label: 'người thật', strong: true),
            ),
            Container(width: 1, height: 30, color: AppColors.border),
            Expanded(
              child: _Half(count: simulated, label: 'mô phỏng'),
            ),
          ],
        ),
        const SizedBox(height: 8),
        const Text(
          'Hồ sơ mô phỏng lấy từ ObesityDataSet, khẩu vị sinh bằng '
          'gen_taste_vectors.py — phương pháp ở ML_PIPELINE §11.4, dùng khi '
          'chưa có dữ liệu người thật. Mô hình đang học từ nhóm này.',
          style: TextStyle(
            fontSize: 11.5,
            height: 1.45,
            color: AppColors.textTertiary,
          ),
        ),
      ],
    ),
  );
}

class _Half extends StatelessWidget {
  const _Half({required this.count, required this.label, this.strong = false});

  final int count;
  final String label;
  final bool strong;

  @override
  Widget build(BuildContext context) => Column(
    crossAxisAlignment: CrossAxisAlignment.start,
    children: [
      Text(
        '$count',
        style: TextStyle(
          fontSize: 20,
          color: strong ? AppColors.textPrimary : AppColors.textSecondary,
          fontVariations: const [FontVariation('wght', 800)],
        ),
      ),
      Text(
        label,
        style: const TextStyle(fontSize: 12, color: AppColors.textTertiary),
      ),
    ],
  );
}

class _Big extends StatelessWidget {
  const _Big({required this.value, required this.label});

  final String value;
  final String label;

  @override
  Widget build(BuildContext context) => Row(
    crossAxisAlignment: CrossAxisAlignment.baseline,
    textBaseline: TextBaseline.alphabetic,
    children: [
      Text(
        value,
        style: const TextStyle(
          fontSize: 30,
          color: AppColors.textPrimary,
          fontVariations: [FontVariation('wght', 700)],
        ),
      ),
      const SizedBox(width: 8),
      Expanded(
        child: Text(
          label,
          style: const TextStyle(
            fontSize: 13.5,
            color: AppColors.textSecondary,
          ),
        ),
      ),
    ],
  );
}

class _Line extends StatelessWidget {
  const _Line({required this.label, required this.value});

  final String label;
  final String value;

  @override
  Widget build(BuildContext context) => Padding(
    padding: const EdgeInsets.symmetric(vertical: 5),
    child: Row(
      children: [
        Expanded(
          child: Text(
            label,
            maxLines: 1,
            overflow: TextOverflow.ellipsis,
            style: const TextStyle(
              fontSize: 14,
              color: AppColors.textSecondary,
            ),
          ),
        ),
        const SizedBox(width: 12),
        Text(
          value,
          style: const TextStyle(
            fontSize: 14,
            color: AppColors.textPrimary,
            fontVariations: [FontVariation('wght', 600)],
          ),
        ),
      ],
    ),
  );
}

/// A labelled count with a proportion bar.
///
/// The count is written out beside it rather than left to the bar: a bar
/// alone cannot be read off, and these are figures someone will quote.
class _Bar extends StatelessWidget {
  const _Bar({
    required this.label,
    required this.count,
    required this.total,
    this.muted = false,
  });

  final String label;
  final int count;
  final int total;
  final bool muted;

  @override
  Widget build(BuildContext context) {
    final share = total <= 0 ? 0.0 : count / total;
    return Padding(
      padding: const EdgeInsets.symmetric(vertical: 6),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Expanded(
                child: Text(
                  label,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: TextStyle(
                    fontSize: 13.5,
                    color: muted
                        ? AppColors.textSecondary
                        : AppColors.textPrimary,
                  ),
                ),
              ),
              const SizedBox(width: 10),
              Text(
                '$count',
                style: const TextStyle(
                  fontSize: 13.5,
                  color: AppColors.textPrimary,
                  fontVariations: [FontVariation('wght', 600)],
                ),
              ),
            ],
          ),
          const SizedBox(height: 5),
          ClipRRect(
            borderRadius: BorderRadius.circular(999),
            child: LinearProgressIndicator(
              value: share.clamp(0.0, 1.0),
              minHeight: 5,
              backgroundColor: AppColors.surfaceMuted,
              valueColor: AlwaysStoppedAnimation(
                muted ? AppColors.border : AppColors.accentInk,
              ),
            ),
          ),
        ],
      ),
    );
  }
}

class _Caption extends StatelessWidget {
  const _Caption(this.text);

  final String text;

  @override
  Widget build(BuildContext context) => Text(
    text,
    style: const TextStyle(
      fontSize: 12.5,
      color: AppColors.textSecondary,
      fontVariations: [FontVariation('wght', 600)],
    ),
  );
}

/// A sentence that changes what the figures above it mean.
class _Warning extends StatelessWidget {
  const _Warning(this.text);

  final String text;

  @override
  Widget build(BuildContext context) => Container(
    width: double.infinity,
    padding: const EdgeInsets.all(12),
    decoration: BoxDecoration(
      color: AppColors.surfaceMuted,
      borderRadius: BorderRadius.circular(12),
    ),
    child: Row(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        const Icon(
          Icons.info_outline_rounded,
          size: 18,
          color: AppColors.textSecondary,
        ),
        const SizedBox(width: 10),
        Expanded(
          child: Text(
            text,
            style: const TextStyle(
              fontSize: 13,
              height: 1.45,
              color: AppColors.textSecondary,
            ),
          ),
        ),
      ],
    ),
  );
}

class _Failed extends StatelessWidget {
  const _Failed({required this.failure, required this.onRetry});

  final ApiFailure failure;
  final VoidCallback onRetry;

  @override
  Widget build(BuildContext context) => Center(
    child: Padding(
      padding: const EdgeInsets.all(32),
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          const Icon(
            Icons.error_outline_rounded,
            size: 42,
            color: AppColors.textSecondary,
          ),
          const SizedBox(height: 14),
          Text(
            failure.message,
            textAlign: TextAlign.center,
            style: const TextStyle(
              fontSize: 14.5,
              height: 1.5,
              color: AppColors.textSecondary,
            ),
          ),
          if (failure.isRetryable) ...[
            const SizedBox(height: 18),
            FilledButton(onPressed: onRetry, child: const Text('Thử lại')),
          ],
        ],
      ),
    ),
  );
}
