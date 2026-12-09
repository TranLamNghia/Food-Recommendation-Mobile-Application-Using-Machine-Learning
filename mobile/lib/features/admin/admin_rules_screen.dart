// ONLINE ONLY: §7.11.7 and §7.11.8 — the medical rule table, and editing
// one rule.
//
// **This is the most dangerous screen in the application.** Every other
// administration write affects one record. A rule here decides what the F1
// safety filter does for everybody who declared the condition, and it does
// so without any immediate symptom: a threshold set too strictly saves
// without complaint and surfaces as `NO_FEASIBLE_PLAN` the next morning,
// once per affected user, with nothing linking the two events.
//
// So §7.11.8 tries the rule against the real filter BEFORE storing it, and
// this screen shows what the trial found: how many dishes survive, broken
// down by the role each meal needs. A total of 300 with none of them `main`
// assembles nothing, and the total alone hides that completely.

import 'package:flutter/material.dart';

import '../../core/theme/app_colors.dart';
import '../../core/widgets/app_card.dart';
import '../../data/api/admin_api.dart';
import '../../data/api/failure.dart';
import '../../data/session.dart';

const _roleLabels = <String, String>{
  'main': 'Món chính',
  'side_protein': 'Món mặn',
  'side_veg': 'Món rau',
  'soup': 'Món canh',
  'snack': 'Món ăn nhẹ',
  'dessert': 'Tráng miệng',
  'drink': 'Đồ uống',
};

const _nutrientLabels = <String, String>{
  'sodium_mg': 'Natri (mg)',
  'sugar_g': 'Đường (g)',
  'purine_mg': 'Purin (mg)',
  'fiber_g': 'Chất xơ (g)',
  'fat_g': 'Béo (g)',
  'protein_g': 'Đạm (g)',
  'carbs_g': 'Bột đường (g)',
  'calories_kcal': 'Năng lượng (kcal)',
};

/// The four levels of `condition_rules.evidence_level`, in the words the
/// report uses. Only a `published` rule may cite a source.
const _evidenceLabels = <String, String>{
  'definitional': 'Theo định nghĩa',
  'published': 'Có nguồn công bố',
  'derived': 'Suy ra',
  'unsupported': 'Chưa có căn cứ',
};

String _scopeLabel(String scope) => switch (scope) {
  'per_serving' => 'mỗi suất',
  'per_meal' => 'mỗi bữa',
  'per_day' => 'cả ngày',
  _ => scope,
};

class AdminRulesView extends StatefulWidget {
  const AdminRulesView({super.key});

  @override
  State<AdminRulesView> createState() => _AdminRulesViewState();
}

class _AdminRulesViewState extends State<AdminRulesView> {
  List<AdminCondition>? _conditions;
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
      final rows = await api.conditions();
      if (mounted) setState(() => _conditions = rows);
    } on ApiFailure catch (failure) {
      if (mounted) setState(() => _error = failure);
    } finally {
      if (mounted) setState(() => _loading = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return switch ((_loading, _error, _conditions)) {
      (true, _, _) => const Center(child: CircularProgressIndicator()),
      (_, final ApiFailure f, _) => _Failed(failure: f, onRetry: _load),
      (_, _, final List<AdminCondition> rows) => _Grid(
        conditions: rows,
        onEdited: _load,
      ),
      _ => const SizedBox.shrink(),
    };
  }
}

/// Conditions two to a row where there is room.
///
/// Thirteen conditions in one column is a lot of scrolling for a table
/// somebody is comparing against itself — "which of these is strict?" is
/// the question being asked, and it needs more than one card in view.
class _Grid extends StatelessWidget {
  const _Grid({required this.conditions, required this.onEdited});

  final List<AdminCondition> conditions;
  final VoidCallback onEdited;

  @override
  Widget build(BuildContext context) {
    final twoUp = MediaQuery.of(context).size.width >= 820;
    if (!twoUp) {
      return ListView.separated(
        padding: const EdgeInsets.fromLTRB(28, 0, 28, 28),
        itemCount: conditions.length,
        separatorBuilder: (_, _) => const SizedBox(height: 12),
        itemBuilder: (_, i) =>
            _ConditionCard(condition: conditions[i], onEdited: onEdited),
      );
    }

    final left = <Widget>[];
    final right = <Widget>[];
    for (var i = 0; i < conditions.length; i++) {
      final card = Padding(
        padding: const EdgeInsets.only(bottom: 12),
        child: _ConditionCard(condition: conditions[i], onEdited: onEdited),
      );
      (i.isEven ? left : right).add(card);
    }
    return ListView(
      padding: const EdgeInsets.fromLTRB(28, 0, 28, 28),
      children: [
        Row(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Expanded(child: Column(children: left)),
            const SizedBox(width: 12),
            Expanded(child: Column(children: right)),
          ],
        ),
      ],
    );
  }
}

class _ConditionCard extends StatelessWidget {
  const _ConditionCard({required this.condition, required this.onEdited});

  final AdminCondition condition;
  final VoidCallback onEdited;

  @override
  Widget build(BuildContext context) {
    return AppCard(
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            children: [
              Expanded(
                child: Text(
                  condition.nameVi,
                  style: const TextStyle(
                    fontSize: 16,
                    color: AppColors.textPrimary,
                    fontVariations: [FontVariation('wght', 700)],
                  ),
                ),
              ),
              Text(
                '${condition.affectedUsers} người khai',
                style: const TextStyle(
                  fontSize: 12.5,
                  color: AppColors.textSecondary,
                ),
              ),
            ],
          ),
          const SizedBox(height: 2),
          Text(
            condition.code,
            style: const TextStyle(fontSize: 12, color: AppColors.textTertiary),
          ),
          if (condition.rules.isEmpty) ...[
            const SizedBox(height: 10),
            const Text(
              'Chưa có quy tắc nào.',
              style: TextStyle(fontSize: 13, color: AppColors.textSecondary),
            ),
          ] else
            for (final rule in condition.rules) ...[
              const Divider(height: 20),
              _RuleRow(rule: rule, condition: condition, onEdited: onEdited),
            ],
        ],
      ),
    );
  }
}

class _RuleRow extends StatelessWidget {
  const _RuleRow({
    required this.rule,
    required this.condition,
    required this.onEdited,
  });

  final AdminRule rule;
  final AdminCondition condition;
  final VoidCallback onEdited;

  @override
  Widget build(BuildContext context) {
    return InkWell(
      // Only a nutrient limit is editable here. A tag rule is a statement
      // of what the condition MEANS — "no seafood for a seafood allergy" —
      // and `chk_rule_evidence` ties it to `definitional`; there is no
      // threshold on it to move.
      onTap: rule.isTagRule
          ? null
          : () async {
              final changed = await _EditRuleSheet.open(
                context,
                condition: condition,
                rule: rule,
              );
              if (changed == true) onEdited();
            },
      child: Padding(
        padding: const EdgeInsets.symmetric(vertical: 4),
        child: Row(
          children: [
            Expanded(
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    _describe(rule),
                    style: const TextStyle(
                      fontSize: 14,
                      color: AppColors.textPrimary,
                    ),
                  ),
                  const SizedBox(height: 3),
                  Text(
                    '${rule.isHard ? "Loại hẳn món" : "Chỉ trừ điểm"} · '
                    'từ mức ${rule.severityMin} · '
                    '${_evidenceLabels[rule.evidenceLevel] ?? rule.evidenceLevel}',
                    style: const TextStyle(
                      fontSize: 12,
                      color: AppColors.textTertiary,
                    ),
                  ),
                ],
              ),
            ),
            if (!rule.isTagRule)
              const Icon(
                Icons.chevron_right_rounded,
                size: 20,
                color: AppColors.textTertiary,
              ),
          ],
        ),
      ),
    );
  }

  static String _describe(AdminRule rule) {
    if (rule.isTagRule) {
      final verb = rule.ruleType == 'exclude_tag' ? 'Loại' : 'Bắt buộc';
      return '$verb nhãn "${rule.tagName ?? rule.tagId}"';
    }
    final nutrient = _nutrientLabels[rule.nutrient] ?? rule.nutrient ?? 'chất';
    final cmp = rule.comparator == 'gte' ? '≥' : '≤';
    final value = rule.threshold?.toStringAsFixed(0) ?? '—';
    return '$nutrient $cmp $value, ${_scopeLabel(rule.scope)}';
  }
}

/// §7.11.8 — move one threshold, and see what it costs first.
class _EditRuleSheet extends StatefulWidget {
  const _EditRuleSheet({required this.condition, required this.rule});

  final AdminCondition condition;
  final AdminRule rule;

  static Future<bool?> open(
    BuildContext context, {
    required AdminCondition condition,
    required AdminRule rule,
  }) => showDialog<bool>(
    context: context,
    builder: (_) => Dialog(
      backgroundColor: AppColors.background,
      insetPadding: const EdgeInsets.symmetric(horizontal: 24, vertical: 32),
      child: ConstrainedBox(
        constraints: const BoxConstraints(maxWidth: 560),
        child: _EditRuleSheet(condition: condition, rule: rule),
      ),
    ),
  );

  @override
  State<_EditRuleSheet> createState() => _EditRuleSheetState();
}

class _EditRuleSheetState extends State<_EditRuleSheet> {
  late final _threshold = TextEditingController(
    text: widget.rule.threshold?.toStringAsFixed(0) ?? '',
  );
  bool _saving = false;
  String? _refusal;
  RuleImpact? _impact;
  bool _saved = false;

  @override
  void dispose() {
    _threshold.dispose();
    super.dispose();
  }

  Future<void> _save() async {
    final api = SessionScope.of(context).admin;
    if (api == null) return;
    final value = double.tryParse(_threshold.text.trim().replaceAll(',', '.'));
    if (value == null) {
      setState(() => _refusal = 'Ngưỡng phải là một con số.');
      return;
    }

    setState(() {
      _saving = true;
      _refusal = null;
      _impact = null;
      _saved = false;
    });
    try {
      final rule = widget.rule;
      final result = await api.saveRule(rule.id, {
        'conditionId': widget.condition.id,
        'ruleType': rule.ruleType,
        'nutrient': rule.nutrient,
        'comparator': rule.comparator,
        'threshold': value,
        'scope': rule.scope,
        'severityMin': rule.severityMin,
        'isHard': rule.isHard,
        'penalty': rule.penalty,
        'evidenceLevel': rule.evidenceLevel,
        'note': rule.note,
      });
      if (mounted) {
        setState(() {
          _impact = result.impact;
          _saved = true;
        });
      }
    } on ApiFailure catch (failure) {
      if (mounted) {
        setState(() {
          // `422 RULE_TOO_RESTRICTIVE` is the answer this endpoint exists
          // to give, and it is NOT a malfunction: the rule was measured,
          // found to empty a required dish role, and not saved. Saying so
          // in the server's own words is better than any paraphrase.
          _refusal = failure.message;
        });
      }
    } finally {
      if (mounted) setState(() => _saving = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final rule = widget.rule;
    return Padding(
      padding: EdgeInsets.only(
        bottom: MediaQuery.of(context).viewInsets.bottom,
      ),
      // Same shape as the catalogue form: the fields scroll, the button
      // that commits them does not.
      child: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          Flexible(
            child: ListView(
              shrinkWrap: true,
              padding: const EdgeInsets.fromLTRB(20, 20, 20, 8),
              children: [
                Text(
                  widget.condition.nameVi,
                  style: const TextStyle(
                    fontSize: 19,
                    color: AppColors.textPrimary,
                    fontVariations: [FontVariation('wght', 800)],
                  ),
                ),
                const SizedBox(height: 4),
                Text(
                  '${_nutrientLabels[rule.nutrient] ?? rule.nutrient} · '
                  '${rule.comparator == "gte" ? "tối thiểu" : "tối đa"} · '
                  '${_scopeLabel(rule.scope)}',
                  style: const TextStyle(
                    fontSize: 13.5,
                    color: AppColors.textSecondary,
                  ),
                ),
                const SizedBox(height: 18),
                const _Notice(
                  body:
                      'Quy tắc được thử trên toàn bộ danh mục TRƯỚC khi lưu. '
                      'Một ngưỡng quá chặt không gây lỗi lúc lưu — nó gây lỗi '
                      '"không dựng nổi thực đơn" cho từng người mắc bệnh đó, '
                      'vào sáng hôm sau, và lúc ấy không ai nối được hai sự '
                      'việc với nhau.',
                ),
                const SizedBox(height: 18),
                TextField(
                  controller: _threshold,
                  keyboardType: const TextInputType.numberWithOptions(
                    decimal: true,
                  ),
                  decoration: const InputDecoration(
                    labelText: 'Ngưỡng',
                    border: OutlineInputBorder(),
                  ),
                ),
                const SizedBox(height: 16),
                if (_refusal != null) ...[
                  _Notice(title: 'Chưa lưu', body: _refusal!, alert: true),
                  const SizedBox(height: 16),
                ],
                if (_impact != null)
                  _ImpactCard(impact: _impact!, saved: _saved),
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
                    child: Text(_saving ? 'Đang thử…' : 'Thử rồi lưu'),
                  ),
                ),
                if (_saved) ...[
                  const SizedBox(height: 8),
                  TextButton(
                    onPressed: () => Navigator.of(context).pop(true),
                    child: const Text('Xong'),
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

/// What the trial found — the figures §7.11.8 sends back with the save.
class _ImpactCard extends StatelessWidget {
  const _ImpactCard({required this.impact, required this.saved});

  final RuleImpact impact;
  final bool saved;

  @override
  Widget build(BuildContext context) {
    final roles = impact.foodsRemaining.entries.toList()
      ..sort((a, b) => a.value.compareTo(b.value));
    return AppCard(
      title: saved ? 'Đã lưu — kết quả phép thử' : 'Kết quả phép thử',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(
            '${impact.foodsRemainingTotal} món còn lại trong danh mục',
            style: const TextStyle(
              fontSize: 15,
              color: AppColors.textPrimary,
              fontVariations: [FontVariation('wght', 700)],
            ),
          ),
          const SizedBox(height: 10),
          // Per role, smallest first: the binding figure is the role that
          // ran out, not the total.
          for (final e in roles)
            Padding(
              padding: const EdgeInsets.symmetric(vertical: 3),
              child: Row(
                children: [
                  Expanded(
                    child: Text(
                      _roleLabels[e.key] ?? e.key,
                      style: TextStyle(
                        fontSize: 13.5,
                        color: e.value == 0
                            ? AppColors.dislike
                            : AppColors.textSecondary,
                      ),
                    ),
                  ),
                  Text(
                    '${e.value}',
                    style: TextStyle(
                      fontSize: 13.5,
                      color: e.value == 0
                          ? AppColors.dislike
                          : AppColors.textPrimary,
                      fontVariations: const [FontVariation('wght', 600)],
                    ),
                  ),
                ],
              ),
            ),
          const Divider(height: 20),
          Text(
            '${impact.affectedUsers} người đã khai bệnh lý này. '
            '${impact.plansToRegenerate} thực đơn từ hôm nay trở đi đang giữ '
            'một món mà quy tắc mới cấm.',
            style: const TextStyle(
              fontSize: 13,
              height: 1.45,
              color: AppColors.textSecondary,
            ),
          ),
          if (impact.plansToRegenerate > 0) ...[
            const SizedBox(height: 6),
            const Text(
              'Không thực đơn nào được dựng lại tự động — con số ở đây để '
              'một người quyết định.',
              style: TextStyle(
                fontSize: 12.5,
                height: 1.45,
                color: AppColors.textTertiary,
              ),
            ),
          ],
        ],
      ),
    );
  }
}

class _Notice extends StatelessWidget {
  const _Notice({required this.body, this.title, this.alert = false});

  final String body;
  final String? title;
  final bool alert;

  @override
  Widget build(BuildContext context) => Container(
    width: double.infinity,
    padding: const EdgeInsets.all(14),
    decoration: BoxDecoration(
      color: alert
          ? AppColors.dislike.withValues(alpha: 0.08)
          : AppColors.surfaceMuted,
      borderRadius: BorderRadius.circular(14),
    ),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        if (title != null) ...[
          Text(
            title!,
            style: TextStyle(
              fontSize: 14,
              color: alert ? AppColors.dislike : AppColors.textPrimary,
              fontVariations: const [FontVariation('wght', 700)],
            ),
          ),
          const SizedBox(height: 6),
        ],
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
