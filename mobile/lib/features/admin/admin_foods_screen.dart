// ONLINE ONLY: §7.11.1 and §7.11.2 — the shared catalogue, and the gaps in
// it.
//
// The filter this screen is really for is `hasMissingNutrition`: it lists
// exactly the dishes the F1 safety filter has to skip for want of a figure.
// A dish with no purine figure is not a dish that passes the gout
// threshold — it is a dish nobody can say anything about, and it stays that
// way until someone fills the number in here.

import 'package:flutter/material.dart';

import '../../core/widgets/dish_image.dart';

import '../../core/theme/app_colors.dart';
import '../../core/widgets/app_card.dart';
import '../../data/api/admin_api.dart';
import '../../data/api/food_api.dart';
import '../../data/api/failure.dart';
import '../../data/session.dart';
import 'admin_list_controls.dart';

/// The `food_nutrition` columns a form here can fill in, with the Vietnamese
/// label and the unit shown beside the field.
///
/// `key` is the name §7.11.2's `nutrition` object expects; `missing` is the
/// name §7.11.1 uses in `missingNutrients`, which is camelCase of the
/// column. They differ for energy — `calories` going in, `caloriesKcal`
/// coming back — and a single list keeps the two spellings beside each other
/// instead of in two places that can drift.
const _editable = <({String key, String missing, String label, String unit})>[
  (key: 'calories', missing: 'caloriesKcal', label: 'Năng lượng', unit: 'kcal'),
  (key: 'proteinG', missing: 'proteinG', label: 'Đạm', unit: 'g'),
  (key: 'carbsG', missing: 'carbsG', label: 'Bột đường', unit: 'g'),
  (key: 'fatG', missing: 'fatG', label: 'Béo', unit: 'g'),
  (key: 'fiberG', missing: 'fiberG', label: 'Chất xơ', unit: 'g'),
  (key: 'sugarG', missing: 'sugarG', label: 'Đường', unit: 'g'),
  (key: 'sodiumMg', missing: 'sodiumMg', label: 'Natri', unit: 'mg'),
  (key: 'purineMg', missing: 'purineMg', label: 'Purin', unit: 'mg'),
];

/// How many missing nutrients a row names before it only counts them.
const _shownGaps = 3;

/// Nutrients a dish can lack that the form has no field for.
const _otherNutrients = <String, String>{
  'cholesterolMg': 'cholesterol',
  'calciumMg': 'canxi',
  'ironMg': 'sắt',
  'zincMg': 'kẽm',
  'vitaminAMcg': 'vitamin A',
  'vitaminCMg': 'vitamin C',
};

const _roleLabels = <String, String>{
  'main': 'Món chính',
  'side_protein': 'Món mặn',
  'side_veg': 'Món rau',
  'soup': 'Món canh',
  'snack': 'Món ăn nhẹ',
  'dessert': 'Tráng miệng',
  'drink': 'Đồ uống',
};

class AdminFoodsView extends StatefulWidget {
  const AdminFoodsView({super.key});

  @override
  State<AdminFoodsView> createState() => _AdminFoodsViewState();
}

class _AdminFoodsViewState extends State<AdminFoodsView> {
  /// Opens on the dishes with a gap, because that is the list someone came
  /// here to work through. Everything else is one tap away.
  bool _onlyMissing = true;

  final _search = TextEditingController();
  String? _categoryId;
  bool? _isActive;
  List<FoodCategory> _categories = const [];

  /// Counts the requests, so a slow answer to an earlier filter cannot
  /// overwrite the answer to the one on screen.
  int _asked = 0;

  AdminPage<AdminFood>? _page;
  ApiFailure? _error;
  bool _loading = true;
  bool _started = false;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (_started) return;
    _started = true;
    _load();
    _loadCategories();
  }

  @override
  void dispose() {
    _search.dispose();
    super.dispose();
  }

  Future<void> _load({int page = 1}) async {
    final api = SessionScope.of(context).admin;
    if (api == null) return;
    final asked = ++_asked;
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      final q = _search.text.trim();
      final result = await api.foods(
        query: q.isEmpty ? null : q,
        categoryId: _categoryId,
        isActive: _isActive,
        hasMissingNutrition: _onlyMissing ? true : null,
        page: page,
        pageSize: adminPageSize,
      );
      if (!mounted || asked != _asked) return;
      if (result.items.isEmpty && result.totalPages > 0) {
        // The last dish of the last page was just filled in or switched
        // off, so that page is gone.
        return await _load(page: result.totalPages);
      }
      setState(() {
        _page = result;
        _loading = false;
      });
    } on ApiFailure catch (failure) {
      if (!mounted || asked != _asked) return;
      setState(() {
        _error = failure;
        _loading = false;
      });
    }
  }

  /// Quiet on failure: without the names there is simply no group filter.
  Future<void> _loadCategories() async {
    try {
      final rows = await SessionScope.of(context).admin?.categories();
      if (mounted && rows != null) setState(() => _categories = rows);
    } on ApiFailure {
      return;
    }
  }

  @override
  Widget build(BuildContext context) {
    final page = _page;
    return Padding(
      padding: const EdgeInsets.fromLTRB(28, 0, 28, 24),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Wrap(
            spacing: 12,
            runSpacing: 10,
            crossAxisAlignment: WrapCrossAlignment.center,
            children: [
              AdminSearchBox(
                controller: _search,
                hint: 'Tìm theo tên món',
                onSearch: _load,
              ),
              AdminFilter<String>(
                value: _categoryId,
                allLabel: 'Mọi nhóm món',
                options: {for (final c in _categories) c.id: c.name},
                onChanged: (v) {
                  _categoryId = v;
                  _load();
                },
              ),
              AdminFilter<bool>(
                value: _isActive,
                allLabel: 'Mọi trạng thái',
                options: const {true: 'Đang bật', false: 'Đã tắt'},
                onChanged: (v) {
                  _isActive = v;
                  _load();
                },
              ),
              SegmentedButton<bool>(
                segments: const [
                  ButtonSegment(value: true, label: Text('Thiếu số liệu')),
                  ButtonSegment(value: false, label: Text('Tất cả')),
                ],
                selected: {_onlyMissing},
                onSelectionChanged: (s) {
                  setState(() => _onlyMissing = s.first);
                  _load();
                },
              ),
            ],
          ),
          const SizedBox(height: 12),
          Row(
            children: [
              Expanded(
                child: page == null || _loading
                    ? const SizedBox.shrink()
                    : Text(
                    // Said carefully, because "bị bỏ qua" read as though
                    // THIS LIST were being filtered by somebody's health
                    // profile. It is not: §7.11.1 applies no F1 filter at
                    // all, and the skipping happens later, when a plan is
                    // built. The sentence now names where it happens, and
                    // points at the way to the whole catalogue.
                    _filtered
                        ? '${page.totalItems} món khớp bộ lọc.'
                        : _onlyMissing
                        ? '${page.totalItems} món trong danh mục thiếu số '
                              'liệu. Bước dựng thực đơn phải bỏ qua chúng — '
                              'bấm "Tất cả" để xem toàn danh mục.'
                        : '${page.totalItems} món — toàn bộ danh mục chung, '
                              'không lọc theo hồ sơ của ai.',
                    style: const TextStyle(
                      fontSize: 13.5,
                      color: AppColors.textSecondary,
                    ),
                  ),
                ),
              const SizedBox(width: 12),
              // §7.11.9. There is deliberately no "delete" beside it:
              // seven tables point at `foods` with ON DELETE CASCADE, so
              // removing a dish would erase it from the eating history of
              // everyone who ever ate it. Retiring one is the switch
              // inside the edit form, which leaves every past plan and
              // diary line as it was.
              FilledButton.icon(
                // `minimumSize` is overridden because the app's theme sets
                // `Size.fromHeight(60)` on every FilledButton — and
                // `fromHeight` leaves the WIDTH infinite, which is right
                // for a phone's full-width primary button and impossible
                // inside a Row: the button asks for infinite width and
                // layout fails outright rather than overflowing.
                style: FilledButton.styleFrom(
                  minimumSize: const Size(0, 44),
                  padding: const EdgeInsets.symmetric(horizontal: 18),
                ),
                onPressed: () async {
                  final added = await _CreateFoodSheet.open(context);
                  if (added == true) _load();
                },
                icon: const Icon(Icons.add_rounded, size: 18),
                label: const Text('Thêm món'),
              ),
            ],
          ),
          const SizedBox(height: 16),
          Expanded(
            child: switch ((_loading, _error, page)) {
              (true, _, _) => const Center(child: CircularProgressIndicator()),
              (_, final ApiFailure f, _) => _Failed(failure: f, onRetry: _load),
              (_, _, final AdminPage<AdminFood> p) when p.items.isEmpty =>
                const _Empty(),
              (_, _, final AdminPage<AdminFood> p) => _FoodTable(
                foods: p.items,
                onEdited: () => _load(page: p.page),
              ),
              _ => const SizedBox.shrink(),
            },
          ),
          if (page != null && page.items.isNotEmpty && !_loading)
            AdminPager(page: page, onGo: (n) => _load(page: n)),
        ],
      ),
    );
  }

  bool get _filtered =>
      _search.text.trim().isNotEmpty ||
      _categoryId != null ||
      _isActive != null;
}

/// The catalogue as a table.
///
/// The column that earns the width is the last one: **what is missing**.
/// Reading it down the page is how someone sees that purine is absent from
/// hundreds of dishes while sodium is absent from a handful — a fact that a
/// list of cards buries one dish at a time.
class _FoodTable extends StatelessWidget {
  const _FoodTable({required this.foods, required this.onEdited});

  final List<AdminFood> foods;
  final VoidCallback onEdited;

  @override
  Widget build(BuildContext context) {
    return SingleChildScrollView(
      child: Container(
        decoration: BoxDecoration(
          color: AppColors.surface,
          borderRadius: BorderRadius.circular(16),
          border: Border.all(color: AppColors.border),
        ),
        clipBehavior: Clip.antiAlias,
        child: SingleChildScrollView(
          scrollDirection: Axis.horizontal,
          child: DataTable(
            headingTextStyle: const TextStyle(
              fontSize: 12.5,
              color: AppColors.textSecondary,
              fontVariations: [FontVariation('wght', 700)],
            ),
            dataTextStyle: const TextStyle(
              fontSize: 13.5,
              color: AppColors.textPrimary,
            ),
            columnSpacing: 28,
            columns: const [
              DataColumn(label: Text('ẢNH')),
              DataColumn(label: Text('MÓN')),
              DataColumn(label: Text('VAI TRÒ')),
              DataColumn(label: Text('NHÓM')),
              DataColumn(label: Text('NĂNG LƯỢNG'), numeric: true),
              DataColumn(label: Text('TRẠNG THÁI')),
              DataColumn(label: Text('THIẾU')),
              DataColumn(label: Text('')),
            ],
            rows: [
              for (final food in foods)
                DataRow(
                  cells: [
                    // A 36 px thumbnail, so 771 generated pictures can be
                    // skimmed for the wrong ones without opening each dish.
                    DataCell(
                      ClipRRect(
                        borderRadius: BorderRadius.circular(6),
                        child: SizedBox(
                          width: 36,
                          height: 36,
                          child: DishImage(food: food.brief, iconSize: 18),
                        ),
                      ),
                    ),
                    DataCell(Text(food.brief.name)),
                    DataCell(
                      Text(
                        _roleLabels[food.brief.dishRole] ?? food.brief.dishRole,
                      ),
                    ),
                    DataCell(Text(food.brief.category)),
                    DataCell(
                      Text(
                        food.brief.kcal <= 0
                            ? '—'
                            : food.brief.kcal.toStringAsFixed(0),
                      ),
                    ),
                    DataCell(
                      food.isActive
                          ? const Text('Đang bật')
                          : const _Chip(text: 'Đã tắt', muted: true),
                    ),
                    DataCell(
                      food.missingNutrients.isEmpty
                          ? const Text('—')
                          // A `Row`: a `Wrap` in a table cell breaks to a
                          // second line, which the row height then clips.
                          : Row(
                              mainAxisSize: MainAxisSize.min,
                              spacing: 6,
                              children: [
                                for (final key in food.missingNutrients.take(
                                  _shownGaps,
                                ))
                                  _Chip(text: _labelFor(key)),
                                // The widest cell sets the column, so one
                                // dish with ten gaps would push "Sửa" off
                                // the screen on every row.
                                if (food.missingNutrients.length > _shownGaps)
                                  Tooltip(
                                    message: food.missingNutrients
                                        .skip(_shownGaps)
                                        .map(_labelFor)
                                        .join(', '),
                                    child: _Chip(
                                      text:
                                          '+${food.missingNutrients.length - _shownGaps}',
                                    ),
                                  ),
                              ],
                            ),
                    ),
                    DataCell(
                      TextButton(
                        onPressed: () async {
                          final changed = await _EditFoodSheet.open(
                            context,
                            food,
                          );
                          if (changed == true) onEdited();
                        },
                        child: const Text('Sửa'),
                      ),
                    ),
                  ],
                ),
            ],
          ),
        ),
      ),
    );
  }

  static String _labelFor(String missingKey) {
    for (final f in _editable) {
      if (f.missing == missingKey) return f.label.toLowerCase();
    }
    return _otherNutrients[missingKey] ?? missingKey;
  }
}

/// The edit form — §7.11.2.
class _EditFoodSheet extends StatefulWidget {
  const _EditFoodSheet({required this.food});

  final AdminFood food;

  /// A dialog, not a sheet dragged up from the bottom edge.
  ///
  /// A bottom sheet is a thumb's gesture — it belongs on a phone. On a
  /// wide window it also hides its own save button below the fold, which
  /// is how this was found: the form opened and the button was not even
  /// built, let alone reachable.
  static Future<bool?> open(BuildContext context, AdminFood food) =>
      showDialog<bool>(
        context: context,
        builder: (_) => Dialog(
          backgroundColor: AppColors.background,
          insetPadding: const EdgeInsets.symmetric(
            horizontal: 24,
            vertical: 32,
          ),
          child: ConstrainedBox(
            constraints: const BoxConstraints(maxWidth: 560),
            child: _EditFoodSheet(food: food),
          ),
        ),
      );

  @override
  State<_EditFoodSheet> createState() => _EditFoodSheetState();
}

class _EditFoodSheetState extends State<_EditFoodSheet>
    with _ReadsTags<_EditFoodSheet>, _ReadsCategories<_EditFoodSheet> {
  final _fields = <String, TextEditingController>{};
  late bool _isActive = widget.food.isActive;
  bool _saving = false;
  String? _message;
  bool _stale = false;

  /// The dish as the server holds it, read once when the form opens.
  ///
  /// Everything the save sends comes from here. The list element this form
  /// was opened from carries only energy and serving size -- §7.5.1's
  /// shape -- and §7.11.2 replaces the whole dish, so saving from the list
  /// element alone would write `0` over the macros and delete every tag.
  AdminFoodDetail? _detail;

  /// The tags to send back. Starts as the dish's own, and keeps ids the
  /// tag list does not know rather than dropping them.
  final _tagIds = <int>{};
  ApiFailure? _loadError;
  final _imageUrl = TextEditingController();
  final _name = TextEditingController();
  final _serving = TextEditingController();
  String _categoryId = '';
  String _dishRole = '';
  int _spice = 0;

  // The group the dish already has is still sent, so the rest of the form
  // can be saved; the list just stays closed.
  @override
  void onCategoriesFailed(ApiFailure failure) =>
      setState(() => _message = failure.message);

  @override
  void initState() {
    super.initState();
    for (final f in _editable) {
      _fields[f.key] = TextEditingController();
    }
  }

  bool _loadStarted = false;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    // Not `initState`: reading the session is an inherited-widget lookup,
    // and Flutter forbids one before `initState` has returned. Guarded,
    // because this runs again whenever an ancestor changes.
    if (_loadStarted) return;
    _loadStarted = true;
    _load();
    _loadTags();
    _loadCategories();
  }

  Future<void> _load() async {
    final api = SessionScope.of(context).admin;
    if (api == null) return;
    setState(() => _loadError = null);
    try {
      final detail = await api.foodDetail(widget.food.brief.id);
      if (!mounted) return;
      setState(() {
        _detail = detail;
        // Fill every field, not only the empty ones: an administrator
        // correcting purine needs to SEE that protein is 6.4, both to know
        // the dish is otherwise complete and because that figure is about
        // to be sent back.
        for (final f in _editable) {
          final value = detail.nutrition[f.key];
          _fields[f.key]!.text = value == null ? '' : _trim(value);
        }
        _imageUrl.text = detail.imageUrl ?? '';
        _name.text = detail.name;
        _serving.text = '${detail.servingSizeG ?? 100}';
        _categoryId = detail.categoryId;
        _dishRole = detail.dishRole;
        _spice = detail.spiceLevel;
        _tagIds
          ..clear()
          ..addAll(detail.tagIds);
      });
    } on ApiFailure catch (failure) {
      if (mounted) setState(() => _loadError = failure);
    }
  }

  /// `6.4` not `6.400000000000001`, and `220` not `220.0`.
  static String _trim(double v) =>
      v == v.roundToDouble() ? v.toStringAsFixed(0) : v.toString();

  @override
  void dispose() {
    _imageUrl.dispose();
    _name.dispose();
    _serving.dispose();
    for (final c in _fields.values) {
      c.dispose();
    }
    super.dispose();
  }

  Future<void> _save() async {
    final api = SessionScope.of(context).admin;
    final detail = _detail;
    if (api == null || detail == null) return;

    final name = _name.text.trim();
    final serving = int.tryParse(_serving.text.trim());
    if (_DishBasics.check(name, serving) case final String problem) {
      setState(() => _message = problem);
      return;
    }

    // Read-modify-write, and it has to be: §7.11.2 REPLACES the dish.
    // Start from what the server holds, lay the typed figures over it, and
    // send the result whole. An empty field keeps the stored figure: a
    // measurement is not erased by clearing a box, and a column that was
    // empty stays `null` rather than becoming 0.
    final nutrition = Map<String, double?>.of(detail.nutrition);
    for (final f in _editable) {
      final raw = _fields[f.key]!.text.trim().replaceAll(',', '.');
      if (raw.isEmpty) continue;
      final value = double.tryParse(raw);
      if (value == null) {
        setState(() => _message = '${f.label}: không phải một con số.');
        return;
      }
      nutrition[f.key] = value;
    }

    // Energy is `NOT NULL` and the one figure the endpoint refuses to do
    // without. Saying so here beats a 400 that names `nutrition.Calories`.
    if (nutrition['calories'] == null) {
      setState(() => _message = 'Năng lượng không được để trống.');
      return;
    }

    setState(() {
      _saving = true;
      _message = null;
    });
    try {
      final result = await api.updateFood(
        detail.id,
        name: name,
        categoryId: _categoryId,
        dishRole: _dishRole,
        servingSizeG: serving!,
        spiceLevel: _spice,
        description: detail.description,
        isActive: _isActive,
        // Blank clears the photo. §7.11.2 replaces the dish, so there is
        // no way to say "leave it as it was" — which is also the only way
        // to take a wrong photo off.
        imageUrl: _imageUrl.text.trim().isEmpty ? null : _imageUrl.text.trim(),
        nutrition: nutrition,
        // The whole set, ticked or not touched. Omitting them would clear
        // the dish's tags, allergen ones included.
        tagIds: _tagIds.toList(),
      );
      if (!mounted) return;
      setState(() => _stale = result.featureVectorStale);
      if (!result.featureVectorStale) {
        Navigator.of(context).pop(true);
      }
    } on ApiFailure catch (failure) {
      if (mounted) setState(() => _message = _saveError(failure));
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final missing = widget.food.missingNutrients.toSet();

    // Nothing is editable until the dish has been read. Showing the fields
    // first would invite someone to type into a form that is about to be
    // overwritten by the load -- and to save a body built from nothing.
    if (_loadError case final ApiFailure failure) {
      return Padding(
        padding: const EdgeInsets.all(28),
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            Text(
              'Không đọc được món này',
              style: const TextStyle(
                fontSize: 17,
                color: AppColors.textPrimary,
                fontVariations: [FontVariation('wght', 700)],
              ),
            ),
            const SizedBox(height: 8),
            Text(
              failure.message,
              textAlign: TextAlign.center,
              style: const TextStyle(
                fontSize: 13.5,
                height: 1.45,
                color: AppColors.textSecondary,
              ),
            ),
            const SizedBox(height: 8),
            const Text(
              'Sửa được thì phải đọc được trước: bản ghi này thay toàn bộ '
              'món, nên gửi đi mà thiếu số liệu cũ là xóa mất chúng.',
              textAlign: TextAlign.center,
              style: TextStyle(
                fontSize: 12.5,
                height: 1.45,
                color: AppColors.textTertiary,
              ),
            ),
            const SizedBox(height: 18),
            OutlinedButton(onPressed: _load, child: const Text('Thử lại')),
          ],
        ),
      );
    }
    if (_detail == null) {
      return const Padding(
        padding: EdgeInsets.all(44),
        child: Center(child: CircularProgressIndicator()),
      );
    }

    return Padding(
      padding: EdgeInsets.only(
        bottom: MediaQuery.of(context).viewInsets.bottom,
      ),
      // The fields scroll; the footer does not. A save button that has to
      // be scrolled to is a save button somebody will not find — and in a
      // form whose whole purpose is to fill in missing figures, the thing
      // that commits them should never leave the screen.
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Flexible(
            child: ListView(
              shrinkWrap: true,
              padding: const EdgeInsets.fromLTRB(20, 20, 20, 8),
              children: [
                Text(
                  widget.food.brief.name,
                  style: const TextStyle(
                    fontSize: 19,
                    color: AppColors.textPrimary,
                    fontVariations: [FontVariation('wght', 800)],
                  ),
                ),
                const SizedBox(height: 16),
                _DishBasics(
                  name: _name,
                  serving: _serving,
                  categories: _categories,
                  categoryId: _categoryId,
                  dishRole: _dishRole,
                  spice: _spice,
                  onCategory: (v) => setState(() => _categoryId = v),
                  onRole: (v) => setState(() => _dishRole = v),
                  onSpice: (v) => setState(() => _spice = v),
                ),
                const SizedBox(height: 12),
                TextField(
                  controller: _imageUrl,
                  decoration: const InputDecoration(
                    labelText: 'Địa chỉ ảnh',
                    hintText: 'https://res.cloudinary.com/…',
                    helperText:
                        'Để trống là món không có ảnh. Phải là '
                        'https — bản phát hành của app chặn http.',
                    helperMaxLines: 2,
                    border: OutlineInputBorder(),
                    isDense: true,
                  ),
                ),
                const SizedBox(height: 16),
                if (_stale) ...[
                  const _Notice(
                    title: 'Vector đặc trưng của món đã cũ',
                    body:
                        'Bảy trong hai mươi chiều lấy thẳng từ các cột vừa '
                        'sửa, nên vector đang lưu không còn mô tả món này nữa. '
                        'Phải dựng lại trước lần sinh thực đơn kế tiếp — bỏ qua '
                        'thì mô hình chấm điểm món bằng những con số nó không '
                        'còn mang, và không có lỗi nào được báo.',
                  ),
                  const SizedBox(height: 16),
                ],
                if (_message != null) ...[
                  _Notice(title: 'Chưa lưu được', body: _message!),
                  const SizedBox(height: 16),
                ],
                AppCard(
                  title: 'Số liệu dinh dưỡng, cho một suất',
                  child: Column(
                    children: [
                      for (final f in _editable)
                        Padding(
                          padding: const EdgeInsets.symmetric(vertical: 6),
                          child: TextField(
                            controller: _fields[f.key],
                            keyboardType: const TextInputType.numberWithOptions(
                              decimal: true,
                            ),
                            decoration: InputDecoration(
                              labelText: f.label,
                              suffixText: f.unit,
                              // The gap is named in the field itself, so the
                              // one that needs filling in is obvious without
                              // reading the chips above.
                              helperText: missing.contains(f.missing)
                                  ? 'Đang trống — bộ lọc an toàn bỏ qua món này'
                                  : 'Để trống thì giữ nguyên giá trị cũ',
                              helperMaxLines: 2,
                              border: const OutlineInputBorder(),
                            ),
                          ),
                        ),
                    ],
                  ),
                ),
                const SizedBox(height: 14),
                _TagPicker(
                  tags: _tags,
                  error: _tagsError,
                  onRetry: _loadTags,
                  selected: _tagIds,
                  onChanged: () => setState(() {}),
                ),
                const SizedBox(height: 14),
                AppCard(
                  // A `Row` and a bare `Switch`, not a `SwitchListTile`:
                  // `ListTile` paints its background and ink on the nearest
                  // `Material`, and `AppCard` is a `Container` with a colour of
                  // its own, so the tile's ripple would be painted underneath
                  // it and never seen. Flutter asserts on exactly this.
                  child: Row(
                    children: [
                      const Expanded(
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            Text(
                              'Đang bật trong danh mục',
                              style: TextStyle(
                                fontSize: 15,
                                color: AppColors.textPrimary,
                                fontVariations: [FontVariation('wght', 600)],
                              ),
                            ),
                            SizedBox(height: 4),
                            Text(
                              'Tắt thì món không được gợi ý nữa, nhưng những '
                              'thực đơn và nhật ký đã có vẫn giữ nguyên.',
                              style: TextStyle(
                                fontSize: 12.5,
                                height: 1.4,
                                color: AppColors.textSecondary,
                              ),
                            ),
                          ],
                        ),
                      ),
                      const SizedBox(width: 12),
                      Switch(
                        value: _isActive,
                        onChanged: (v) => setState(() => _isActive = v),
                      ),
                    ],
                  ),
                ),
              ],
            ),
          ),
          Container(
            width: double.infinity,
            padding: const EdgeInsets.fromLTRB(20, 14, 20, 20),
            decoration: const BoxDecoration(
              border: Border(top: BorderSide(color: AppColors.border)),
            ),
            child: Column(
              children: [
                SizedBox(
                  width: double.infinity,
                  child: FilledButton(
                    onPressed: _saving ? null : _save,
                    child: Text(_saving ? 'Đang lưu…' : 'Lưu'),
                  ),
                ),
                if (_stale) ...[
                  const SizedBox(height: 8),
                  TextButton(
                    onPressed: () => Navigator.of(context).pop(true),
                    child: const Text('Đã hiểu, đóng'),
                  ),
                ],
              ],
            ),
          ),
        ],
      ),
    );
  }
}

/// What a dish is, apart from its figures: name, group, role, serving size
/// and heat. The same fields whether the dish is new or being corrected.
class _DishBasics extends StatelessWidget {
  const _DishBasics({
    required this.name,
    required this.serving,
    required this.categories,
    required this.categoryId,
    required this.dishRole,
    required this.spice,
    required this.onCategory,
    required this.onRole,
    required this.onSpice,
  });

  final TextEditingController name;
  final TextEditingController serving;

  /// `null` while they are being read.
  final List<FoodCategory>? categories;
  final String? categoryId;
  final String dishRole;
  final int spice;
  final ValueChanged<String> onCategory;
  final ValueChanged<String> onRole;
  final ValueChanged<int> onSpice;

  /// The first problem with the typed fields, or `null`.
  static String? check(String name, int? serving) {
    if (name.length < 2) return 'Tên món cần ít nhất 2 ký tự.';
    if (serving == null || serving < 1 || serving > 5000) {
      return 'Khối lượng một suất từ 1 đến 5000 g.';
    }
    return null;
  }

  @override
  Widget build(BuildContext context) {
    final categories = this.categories;
    return Column(
      children: [
        TextField(
          controller: name,
          decoration: const InputDecoration(
            labelText: 'Tên món',
            border: OutlineInputBorder(),
          ),
        ),
        const SizedBox(height: 12),
        if (categories == null)
          const Padding(
            padding: EdgeInsets.symmetric(vertical: 14),
            child: LinearProgressIndicator(),
          )
        else
          DropdownButtonFormField<String>(
            // A value missing from the list would trip an assertion.
            initialValue: categories.any((c) => c.id == categoryId)
                ? categoryId
                : null,
            decoration: const InputDecoration(
              labelText: 'Nhóm món',
              border: OutlineInputBorder(),
            ),
            items: [
              for (final c in categories)
                DropdownMenuItem(value: c.id, child: Text(c.name)),
            ],
            onChanged: (v) {
              if (v != null) onCategory(v);
            },
          ),
        const SizedBox(height: 12),
        DropdownButtonFormField<String>(
          initialValue: _roleLabels.containsKey(dishRole) ? dishRole : null,
          decoration: const InputDecoration(
            labelText: 'Vai trò trong bữa',
            border: OutlineInputBorder(),
          ),
          items: [
            for (final entry in _roleLabels.entries)
              DropdownMenuItem(value: entry.key, child: Text(entry.value)),
          ],
          onChanged: (v) {
            if (v != null) onRole(v);
          },
        ),
        const SizedBox(height: 12),
        Row(
          children: [
            Expanded(
              child: TextField(
                controller: serving,
                keyboardType: TextInputType.number,
                decoration: const InputDecoration(
                  labelText: 'Khối lượng một suất',
                  suffixText: 'g',
                  border: OutlineInputBorder(),
                ),
              ),
            ),
            const SizedBox(width: 12),
            Expanded(
              child: DropdownButtonFormField<int>(
                initialValue: spice,
                decoration: const InputDecoration(
                  labelText: 'Mức cay',
                  border: OutlineInputBorder(),
                ),
                items: const [
                  DropdownMenuItem(value: 0, child: Text('0 — không')),
                  DropdownMenuItem(value: 1, child: Text('1 — nhẹ')),
                  DropdownMenuItem(value: 2, child: Text('2 — vừa')),
                  DropdownMenuItem(value: 3, child: Text('3 — rất cay')),
                ],
                onChanged: (v) => onSpice(v ?? 0),
              ),
            ),
          ],
        ),
      ],
    );
  }
}

/// `uq_food_name` covers other SHARED dishes only — somebody's private dish
/// of the same name is not the problem, and "đã tồn tại" alone would send
/// the reader looking in the wrong place.
String _saveError(ApiFailure failure) =>
    failure.code == 'FOOD_ALREADY_EXISTS'
    ? 'Danh mục chung đã có món tên này. Món riêng của người dùng trùng tên '
          'thì không sao — chỉ món chung mới đụng.'
    : failure.message;

/// Reads the dish groups for a form, once, as the form opens.
mixin _ReadsCategories<T extends StatefulWidget> on State<T> {
  List<FoodCategory>? _categories;

  Future<void> _loadCategories() async {
    final api = SessionScope.of(context).admin;
    if (api == null) return;
    try {
      final rows = await api.categories();
      if (mounted) setState(() => _categories = rows);
    } on ApiFailure catch (failure) {
      if (mounted) onCategoriesFailed(failure);
    }
  }

  void onCategoriesFailed(ApiFailure failure);
}

/// Reads the tag list for a form, once, as the form opens.
///
/// In the form and not in [_TagPicker]: the picker sits in a lazy list, so
/// it does not exist until somebody scrolls to it.
mixin _ReadsTags<T extends StatefulWidget> on State<T> {
  List<FoodTag>? _tags;
  ApiFailure? _tagsError;

  Future<void> _loadTags() async {
    final api = SessionScope.of(context).admin;
    if (api == null) return;
    setState(() => _tagsError = null);
    try {
      final rows = await api.tags();
      if (mounted) setState(() => _tags = rows);
    } on ApiFailure catch (failure) {
      if (mounted) setState(() => _tagsError = failure);
    }
  }
}

/// The tags of a dish, as chips grouped by kind.
///
/// Allergen tags come first because they are what the F1 filter removes
/// dishes by: one left off is a dish served to somebody allergic to it.
class _TagPicker extends StatelessWidget {
  const _TagPicker({
    required this.tags,
    required this.error,
    required this.onRetry,
    required this.selected,
    required this.onChanged,
  });

  /// `null` while they are being read.
  final List<FoodTag>? tags;
  final ApiFailure? error;
  final VoidCallback onRetry;

  /// Edited in place; [onChanged] tells the form to redraw.
  final Set<int> selected;
  final VoidCallback onChanged;

  static const _groups = <String, String>{
    'allergen': 'Dị nguyên',
    'diet': 'Chế độ ăn',
    'nutrition': 'Dinh dưỡng',
  };

  @override
  Widget build(BuildContext context) {
    final tags = this.tags;
    return AppCard(
      title: 'Nhãn của món',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          const Text(
            'Bộ lọc an toàn loại món theo nhãn. Nhãn dị nguyên phải khớp với '
            'nguyên liệu: thiếu một nhãn là món vẫn được gợi ý cho người dị '
            'ứng.',
            style: TextStyle(
              fontSize: 12.5,
              height: 1.45,
              color: AppColors.textSecondary,
            ),
          ),
          if (error case final ApiFailure failure) ...[
            const SizedBox(height: 8),
            Text(failure.message),
            TextButton(onPressed: onRetry, child: const Text('Đọc lại nhãn')),
          ] else if (tags == null)
            const Padding(
              padding: EdgeInsets.symmetric(vertical: 14),
              child: LinearProgressIndicator(),
            )
          else
            for (final group in _groups.entries) ...[
              const SizedBox(height: 12),
              Text(
                group.value,
                style: const TextStyle(
                  fontSize: 13,
                  color: AppColors.textPrimary,
                  fontVariations: [FontVariation('wght', 600)],
                ),
              ),
              const SizedBox(height: 6),
              // Its own Material: the card is a coloured Container, and the
              // chips' ink would be painted underneath it.
              Material(
                type: MaterialType.transparency,
                child: Wrap(
                  spacing: 8,
                  runSpacing: 8,
                  children: [
                    for (final t in tags)
                      if (t.tagType == group.key)
                        FilterChip(
                          label: Text(t.nameVi),
                          selected: selected.contains(t.id),
                          onSelected: (on) {
                            on
                                ? selected.add(t.id)
                                : selected.remove(t.id);
                            onChanged();
                          },
                        ),
                  ],
                ),
              ),
            ],
        ],
      ),
    );
  }
}

// ── Small pieces ──────────────────────────────────────────────────────

class _Chip extends StatelessWidget {
  const _Chip({required this.text, this.muted = false});

  final String text;
  final bool muted;

  @override
  Widget build(BuildContext context) => Container(
    padding: const EdgeInsets.symmetric(horizontal: 10, vertical: 5),
    decoration: BoxDecoration(
      color: AppColors.surfaceMuted,
      borderRadius: BorderRadius.circular(999),
    ),
    child: Text(
      text,
      style: TextStyle(
        fontSize: 12,
        color: muted ? AppColors.textTertiary : AppColors.textSecondary,
        fontVariations: const [FontVariation('wght', 600)],
      ),
    ),
  );
}

class _Notice extends StatelessWidget {
  const _Notice({required this.title, required this.body});

  final String title;
  final String body;

  @override
  Widget build(BuildContext context) => Container(
    width: double.infinity,
    padding: const EdgeInsets.all(14),
    decoration: BoxDecoration(
      color: AppColors.surfaceMuted,
      borderRadius: BorderRadius.circular(14),
    ),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(
          title,
          style: const TextStyle(
            fontSize: 14,
            color: AppColors.textPrimary,
            fontVariations: [FontVariation('wght', 700)],
          ),
        ),
        const SizedBox(height: 6),
        Text(
          body,
          style: const TextStyle(
            fontSize: 13,
            height: 1.45,
            color: AppColors.textSecondary,
          ),
        ),
      ],
    ),
  );
}

class _Empty extends StatelessWidget {
  const _Empty();

  @override
  Widget build(BuildContext context) => const Center(
    child: Padding(
      padding: EdgeInsets.all(32),
      child: Text(
        'Không món nào trong danh sách này.',
        textAlign: TextAlign.center,
        style: TextStyle(fontSize: 14.5, color: AppColors.textSecondary),
      ),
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

/// §7.11.9 — adding a dish to the shared catalogue.
///
/// Reuses `_editable` for the nutrition fields rather than listing them
/// again: the edit form and this one have to agree about which columns
/// exist and what they are called, and two lists would not.
///
/// What it does NOT offer is a delete. That is in the specification's own
/// words rather than an omission — `foods` is pointed at by seven tables
/// with `ON DELETE CASCADE`, so removing a dish erases it from the eating
/// history of everyone who ever ate it. The switch inside the edit form
/// retires a dish instead, and says so.
class _CreateFoodSheet extends StatefulWidget {
  const _CreateFoodSheet._();

  static Future<bool?> open(BuildContext context) => showDialog<bool>(
    context: context,
    builder: (_) => Dialog(
      backgroundColor: AppColors.background,
      insetPadding: const EdgeInsets.symmetric(horizontal: 24, vertical: 32),
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 560),
        child: _CreateFoodSheet._(),
      ),
    ),
  );

  @override
  State<_CreateFoodSheet> createState() => _CreateFoodSheetState();
}

class _CreateFoodSheetState extends State<_CreateFoodSheet>
    with _ReadsTags<_CreateFoodSheet>, _ReadsCategories<_CreateFoodSheet> {
  final _name = TextEditingController();
  final _description = TextEditingController();
  final _imageUrl = TextEditingController();
  final _serving = TextEditingController(text: '100');
  final _fields = <String, TextEditingController>{};

  String? _categoryId;
  String _dishRole = 'main';
  int _spice = 0;
  final _tagIds = <int>{};
  bool _saving = false;
  String? _message;

  bool _started = false;

  @override
  void initState() {
    super.initState();
    for (final f in _editable) {
      _fields[f.key] = TextEditingController();
    }
  }

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (_started) return;
    _started = true;
    _loadCategories();
    _loadTags();
  }

  @override
  void onCategoriesFailed(ApiFailure failure) =>
      setState(() => _message = failure.message);

  @override
  void dispose() {
    _name.dispose();
    _description.dispose();
    _imageUrl.dispose();
    _serving.dispose();
    for (final c in _fields.values) {
      c.dispose();
    }
    super.dispose();
  }

  Future<void> _save() async {
    final api = SessionScope.of(context).admin;
    if (api == null) return;

    final name = _name.text.trim();
    final serving = int.tryParse(_serving.text.trim());
    final problem =
        _DishBasics.check(name, serving) ??
        (_categoryId == null ? 'Chưa chọn nhóm món.' : null);
    if (problem != null) {
      setState(() => _message = problem);
      return;
    }

    // A field left blank is sent as `null`, never as 0: a 0 typed for
    // "I do not know" is believed by the safety filter, and a dish with
    // purine 0 sails past the gout threshold that should have held it.
    final nutrition = <String, double?>{};
    for (final f in _editable) {
      final raw = _fields[f.key]!.text.trim().replaceAll(',', '.');
      if (raw.isEmpty) {
        nutrition[f.key] = null;
        continue;
      }
      final value = double.tryParse(raw);
      if (value == null) {
        setState(() => _message = '${f.label}: không phải một con số.');
        return;
      }
      nutrition[f.key] = value;
    }
    if (nutrition['calories'] == null) {
      setState(() => _message = 'Năng lượng không được để trống.');
      return;
    }

    if (_tags == null) {
      // Saving now would publish a dish no allergy filter can see.
      setState(
        () => _message =
            'Chưa đọc được danh sách nhãn, nên chưa thêm món được: món '
            'thiếu nhãn dị nguyên sẽ lọt qua bộ lọc dị ứng.',
      );
      return;
    }

    setState(() {
      _saving = true;
      _message = null;
    });
    try {
      await api.createFood(
        name: name,
        categoryId: _categoryId!,
        dishRole: _dishRole,
        servingSizeG: serving!,
        spiceLevel: _spice,
        description: _description.text.trim().isEmpty
            ? null
            : _description.text.trim(),
        imageUrl: _imageUrl.text.trim().isEmpty ? null : _imageUrl.text.trim(),
        nutrition: nutrition,
        tagIds: _tagIds.toList(),
      );
      if (mounted) Navigator.of(context).pop(true);
    } on ApiFailure catch (failure) {
      if (mounted) {
        setState(() => _message = _saveError(failure));
      }
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final categories = _categories;
    return Column(
      mainAxisSize: MainAxisSize.min,
      children: [
        Flexible(
          child: ListView(
            shrinkWrap: true,
            padding: const EdgeInsets.fromLTRB(20, 20, 20, 8),
            children: [
              const Text(
                'Thêm món vào danh mục chung',
                style: TextStyle(
                  fontSize: 19,
                  color: AppColors.textPrimary,
                  fontVariations: [FontVariation('wght', 800)],
                ),
              ),
              const SizedBox(height: 4),
              const Text(
                'Món này vào danh mục mọi người dùng chung, không phải món '
                'riêng của ai. Nó sẽ được chấm điểm và đưa vào thực đơn của '
                'bất kỳ ai hợp.',
                style: TextStyle(
                  fontSize: 12.5,
                  height: 1.45,
                  color: AppColors.textTertiary,
                ),
              ),
              const SizedBox(height: 18),
              _DishBasics(
                name: _name,
                serving: _serving,
                categories: categories,
                categoryId: _categoryId,
                dishRole: _dishRole,
                spice: _spice,
                onCategory: (v) => setState(() => _categoryId = v),
                onRole: (v) => setState(() => _dishRole = v),
                onSpice: (v) => setState(() => _spice = v),
              ),
              const SizedBox(height: 12),
              TextField(
                controller: _description,
                maxLines: 2,
                decoration: const InputDecoration(
                  labelText: 'Công thức (không bắt buộc)',
                  hintText: 'Công thức: gạo tẻ 80g + thịt nạc 50g',
                  border: OutlineInputBorder(),
                ),
              ),
              const SizedBox(height: 12),
              TextField(
                controller: _imageUrl,
                decoration: const InputDecoration(
                  labelText: 'Địa chỉ ảnh (không bắt buộc)',
                  hintText: 'https://res.cloudinary.com/…',
                  helperText:
                      'Phải là https — bản phát hành của app chặn '
                      'http, ảnh sẽ không hiện trên điện thoại',
                  helperMaxLines: 2,
                  border: OutlineInputBorder(),
                ),
              ),
              const SizedBox(height: 16),
              _TagPicker(
                tags: _tags,
                error: _tagsError,
                onRetry: _loadTags,
                selected: _tagIds,
                onChanged: () => setState(() {}),
              ),
              const Divider(height: 28),
              const Text(
                'Số liệu dinh dưỡng một suất',
                style: TextStyle(
                  fontSize: 13.5,
                  color: AppColors.textPrimary,
                  fontVariations: [FontVariation('wght', 700)],
                ),
              ),
              const SizedBox(height: 4),
              const Text(
                'Chỉ năng lượng là bắt buộc. Ô để trống nghĩa là CHƯA BIẾT, '
                'và bộ lọc an toàn sẽ bỏ qua món này ở những quy tắc cần số '
                'đó — đừng điền 0 cho đủ.',
                style: TextStyle(
                  fontSize: 12,
                  height: 1.45,
                  color: AppColors.textTertiary,
                ),
              ),
              const SizedBox(height: 12),
              for (final f in _editable) ...[
                TextField(
                  controller: _fields[f.key],
                  keyboardType: const TextInputType.numberWithOptions(
                    decimal: true,
                  ),
                  decoration: InputDecoration(
                    labelText: f.label,
                    suffixText: f.unit,
                    border: const OutlineInputBorder(),
                    isDense: true,
                  ),
                ),
                const SizedBox(height: 10),
              ],
              if (_message case final String text) ...[
                const SizedBox(height: 12),
                Text(
                  text,
                  style: const TextStyle(
                    fontSize: 13,
                    height: 1.45,
                    color: AppColors.dislike,
                  ),
                ),
              ],
            ],
          ),
        ),
        Container(
          width: double.infinity,
          padding: const EdgeInsets.fromLTRB(20, 14, 20, 20),
          decoration: const BoxDecoration(
            border: Border(top: BorderSide(color: AppColors.border)),
          ),
          child: Row(
            children: [
              TextButton(
                onPressed: _saving ? null : () => Navigator.of(context).pop(),
                child: const Text('Hủy'),
              ),
              const SizedBox(width: 8),
              Expanded(
                child: FilledButton(
                  onPressed: _saving ? null : _save,
                  child: Text(_saving ? 'Đang thêm…' : 'Thêm món'),
                ),
              ),
            ],
          ),
        ),
      ],
    );
  }
}
