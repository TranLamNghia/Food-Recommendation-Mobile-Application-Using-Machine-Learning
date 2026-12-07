import 'dart:math' as math;

import 'package:flutter/material.dart';

import '../../core/format.dart';
import '../../core/theme/app_colors.dart';
import '../../data/api/failure.dart';
import '../../data/models/health_profile.dart';
import '../../data/models/progress.dart';
import '../../data/session.dart';

part 'progress_cards.dart';

/// Health progress, and how well the system has come to understand the
/// user.
///
/// This screen answers two different questions. The first belongs to the
/// user: *where does my body stand*. The second belongs to the system: *how
/// much has the model learned about me*. The second is rarely displayed in
/// nutrition apps, but here it is the core of the thing — it shows the user
/// where the data they contribute is going.
class ProgressScreen extends StatefulWidget {
  const ProgressScreen({super.key});

  @override
  State<ProgressScreen> createState() => _ProgressScreenState();
}

class _ProgressScreenState extends State<ProgressScreen> {
  int _days = 7;
  ProgressReport? _report;
  String? _failure;
  bool _started = false;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (!_started) {
      _started = true;
      _load();
    }
  }

  // ONLINE: §7.9.1, read on open, on a period change, after a weighing and
  // on a pull. Not on every session notification: those fire on each tap in
  // the diary, and the figures here are a summary, not a live counter.
  Future<void> _load() async {
    final session = SessionScope.of(context);
    setState(() => _failure = null);
    try {
      final report = await session.progress(days: _days);
      if (mounted) setState(() => _report = report);
    } on ApiFailure catch (failure) {
      if (mounted) setState(() => _failure = failure.message);
    }
  }

  Future<void> _logWeight() async {
    final messenger = ScaffoldMessenger.of(context);
    final current = await showModalBottomSheet<bool>(
      context: context,
      isScrollControlled: true,
      backgroundColor: AppColors.surface,
      builder: (_) =>
          _WeighInSheet(initial: SessionScope.of(context).profile.weightKg),
    );
    if (current == null || !mounted) return;
    messenger.showSnackBar(
      SnackBar(
        content: Text(
          current
              ? 'Đã ghi. Hạn mức từ ngày mai tính theo cân nặng mới.'
              : 'Đã ghi bù vào đường xu hướng.',
        ),
        duration: const Duration(seconds: 3),
      ),
    );
    await _load();
  }

  @override
  Widget build(BuildContext context) {
    final session = SessionScope.of(context);
    final profile = session.profile;

    return Scaffold(
      backgroundColor: AppColors.background,
      body: SafeArea(
        bottom: false,
        child: RefreshIndicator(
          onRefresh: _load,
          child: ListView(
            padding: const EdgeInsets.fromLTRB(20, 16, 20, 28),
            children: [
              Text(
                'Tiến trình',
                style: Theme.of(context).textTheme.headlineMedium,
              ),
              const SizedBox(height: 18),
              _BodyCard(profile: profile),
              const SizedBox(height: 14),
              _WeightCard(
                profile: profile,
                trend: _report?.weightTrend,
                onLog: _logWeight,
              ),
              const SizedBox(height: 14),
              _EnergyCard(
                report: _report,
                days: _days,
                failure: _failure,
                onRetry: _load,
                onDays: (days) {
                  setState(() {
                    _days = days;
                    _report = null;
                  });
                  _load();
                },
              ),
              const SizedBox(height: 14),
              _LearningCard(
                session: session,
                report: _report,
                days: _days,
              ),
              const SizedBox(height: 14),
              _TasteCard(session: session),
            ],
          ),
        ),
      ),
    );
  }
}

/// The body figures: BMI with its classification by the Asian
/// thresholds.
class _BodyCard extends StatelessWidget {
  const _BodyCard({required this.profile});

  final HealthProfile profile;

  /// Classifies the BMI by the thresholds specific to Asian populations.
  ///
  /// Different from the general WHO thresholds (overweight from 25, obese
  /// from 30). Asian populations accumulate visceral fat and carry metabolic
  /// risk at a lower BMI, so the WHO Expert Consultation (2004) recommends
  /// lowering the thresholds to 23 and 25. Using the international ones would
  /// misclassify many already-overweight Vietnamese users as normal, and the
  /// system would then recommend towards the wrong goal.
  static ({String label, Color color}) _classify(double bmi) {
    if (bmi < 18.5) return (label: 'Thiếu cân', color: AppColors.unknown);
    if (bmi < 23) return (label: 'Bình thường', color: AppColors.like);
    if (bmi < 25) return (label: 'Thừa cân', color: AppColors.carb);
    return (label: 'Béo phì', color: AppColors.dislike);
  }

  @override
  Widget build(BuildContext context) {
    final bmi = profile.bmi;
    final bmr = profile.bmr;
    final tdee = profile.tdee;
    final target = profile.energyTarget;

    if (bmi == null || bmr == null || tdee == null || target == null) {
      return const _Card(
        title: 'Chỉ số thể trạng',
        child: Text(
          'Hồ sơ sức khỏe chưa đủ thông tin để tính chỉ số.',
          style: TextStyle(fontSize: 13.5, color: AppColors.textSecondary),
        ),
      );
    }

    final band = _classify(bmi);

    return _Card(
      title: 'Chỉ số thể trạng',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Row(
            crossAxisAlignment: CrossAxisAlignment.baseline,
            textBaseline: TextBaseline.alphabetic,
            children: [
              // Flexible, so a large system font scale on a narrow phone
              // shrinks the figure instead of pushing the chip off the card.
              Flexible(
                child: FittedBox(
                  fit: BoxFit.scaleDown,
                  child: Text(
                    formatNumber(bmi, 1),
                    style: const TextStyle(
                      fontSize: 36,
                      height: 1,
                      color: AppColors.textPrimary,
                      fontVariations: [FontVariation('wght', 700)],
                    ),
                  ),
                ),
              ),
              const SizedBox(width: 8),
              const Expanded(
                child: Text(
                  'BMI',
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                  style: TextStyle(
                    fontSize: 14,
                    color: AppColors.textSecondary,
                    fontVariations: [FontVariation('wght', 600)],
                  ),
                ),
              ),
              Container(
                padding: const EdgeInsets.symmetric(
                  horizontal: 12,
                  vertical: 7,
                ),
                decoration: BoxDecoration(
                  color: band.color.withValues(alpha: 0.12),
                  borderRadius: BorderRadius.circular(999),
                ),
                child: Text(
                  band.label,
                  style: TextStyle(
                    fontSize: 13,
                    color: band.color,
                    fontVariations: const [FontVariation('wght', 700)],
                  ),
                ),
              ),
            ],
          ),
          const SizedBox(height: 6),
          const Text(
            'Phân loại theo ngưỡng dành cho người châu Á (WHO, 2004).',
            style: TextStyle(fontSize: 12, color: AppColors.textTertiary),
          ),
          const Divider(height: 26),
          _Row(
            label: 'Chuyển hóa cơ bản (BMR)',
            value: '${formatNumber(bmr)} kcal',
          ),
          const SizedBox(height: 10),
          _Row(
            label: 'Tiêu hao cả ngày (TDEE)',
            value: '${formatNumber(tdee)} kcal',
          ),
          const SizedBox(height: 10),
          _Row(
            label: 'Hạn mức theo mục tiêu',
            value: '${formatNumber(target)} kcal',
            emphasize: true,
          ),
        ],
      ),
    );
  }
}

/// Data maturity — which stage the system is in.
class _LearningCard extends StatelessWidget {
  const _LearningCard({
    required this.session,
    required this.report,
    required this.days,
  });

  final AppSession session;

  /// §7.9.1's answer, for the adherence figure. The card used to compute
  /// its own from today's plan, which is a different number from the one
  /// the server reports under the same name.
  final ProgressReport? report;

  /// How many days the report covers, so the adherence line can say so
  /// instead of leaving the reader to assume it means today.
  final int days;

  @override
  Widget build(BuildContext context) {
    final alpha = session.mlBlendFactor;
    final signals = session.signalCount;

    // The stage the SERVER used, when there is a plan from it. `alpha` on
    // this side is an estimate from the signals this device knows about —
    // good enough for a progress bar, not good enough to name the stage.
    final stage = switch (session.todayPlan?.generationSource) {
      'rule_based' => 'Giai đoạn 0 — chấm điểm theo quy tắc dinh dưỡng',
      'content_based' => 'Giai đoạn 1 — chấm điểm theo độ tương đồng nội dung',
      'hybrid' => 'Đang chuyển tiếp giữa hai giai đoạn',
      'ml' => 'Giai đoạn 2 — mô hình học máy có giám sát',
      // No plan from the server yet: fall back to the local estimate, and
      // the line below says it is one.
      _ => switch (alpha) {
        0 => 'Giai đoạn 1 — chấm điểm theo độ tương đồng nội dung',
        1 => 'Giai đoạn 2 — mô hình học máy có giám sát',
        _ => 'Đang chuyển tiếp giữa hai giai đoạn',
      },
    };
    final stageFromServer = session.todayPlan?.generationSource != null;

    return _Card(
      title: 'Hệ thống đã hiểu bạn tới đâu',
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(
            stage,
            style: const TextStyle(
              fontSize: 14.5,
              height: 1.4,
              color: AppColors.textPrimary,
              fontVariations: [FontVariation('wght', 700)],
            ),
          ),
          const SizedBox(height: 14),
          ClipRRect(
            borderRadius: BorderRadius.circular(999),
            child: LinearProgressIndicator(
              value: alpha,
              minHeight: 7,
              backgroundColor: AppColors.surfaceMuted,
              valueColor: const AlwaysStoppedAnimation(AppColors.accentInk),
            ),
          ),
          const SizedBox(height: 10),
          Text(
            stageFromServer
                ? 'Hệ số trộn α ≈ ${alpha.toStringAsFixed(2)} (ước lượng trên '
                      'máy này) · đã thu $signals tín hiệu'
                : 'Hệ số trộn α ≈ ${alpha.toStringAsFixed(2)} · đã thu '
                      '$signals tín hiệu · giai đoạn ước lượng, chưa có thực '
                      'đơn nào từ máy chủ',
            style: const TextStyle(
              fontSize: 12.5,
              color: AppColors.textSecondary,
            ),
          ),
          const SizedBox(height: 14),
          const Text(
            'Điểm gợi ý hiện là kết hợp có trọng số giữa mô hình học máy và '
            'độ tương đồng với hồ sơ sở thích. Càng nhiều tín hiệu, phần học '
            'máy càng chiếm ưu thế — chuyển dần chứ không nhảy đột ngột, để '
            'thực đơn không thay đổi bất thường.',
            style: TextStyle(
              fontSize: 13,
              height: 1.5,
              color: AppColors.textSecondary,
            ),
          ),
          const Divider(height: 26),
          // §7.9.1's `avgCompliancePct`, not a figure computed here: the
          // same number under the same name has to mean the same thing on
          // both sides. `—` while the report is still loading, rather than
          // a 0 % that reads as "ate nothing".
          _Row(
            label: 'Tuân thủ thực đơn · $days ngày',
            value: switch (report?.summary.avgCompliancePct) {
              final double pct => '${pct.round()}%',
              _ => '—',
            },
          ),
          const SizedBox(height: 10),
          _Row(
            label: 'Số món đã ghi nhật ký',
            value: '${session.activeDiary.length}',
          ),
          const SizedBox(height: 10),
          _Row(
            label: 'Số món đã chấm điểm',
            value:
                '${session.activeDiary.where((e) => e.rating != null).length}',
          ),
        ],
      ),
    );
  }
}

/// The features the user leans towards, read straight from the
/// preference vector.
class _TasteCard extends StatelessWidget {
  const _TasteCard({required this.session});

  final AppSession session;

  @override
  Widget build(BuildContext context) {
    final traits = session.preference.topTraits(limit: 6);

    return _Card(
      title: 'Gu ăn của bạn',
      child: traits.isEmpty
          ? const Text(
              'Chưa đủ dữ liệu để dựng hồ sơ sở thích.',
              style: TextStyle(fontSize: 13.5, color: AppColors.textSecondary),
            )
          : Column(
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                const Text(
                  'Đọc trực tiếp từ vector trọng số — đây là phần giải thích '
                  'được của mô hình, không phải phỏng đoán.',
                  style: TextStyle(
                    fontSize: 13,
                    height: 1.5,
                    color: AppColors.textSecondary,
                  ),
                ),
                const SizedBox(height: 14),
                for (final t in traits) ...[
                  _TraitBar(
                    label: t.label,
                    weight: t.weight,
                    max: traits.first.weight,
                  ),
                  const SizedBox(height: 10),
                ],
              ],
            ),
    );
  }
}

class _TraitBar extends StatelessWidget {
  const _TraitBar({
    required this.label,
    required this.weight,
    required this.max,
  });

  final String label;
  final double weight;
  final double max;

  @override
  Widget build(BuildContext context) {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Row(
          children: [
            Expanded(
              child: Text(
                label,
                maxLines: 1,
                overflow: TextOverflow.ellipsis,
                style: const TextStyle(
                  fontSize: 13,
                  color: AppColors.textPrimary,
                  fontVariations: [FontVariation('wght', 600)],
                ),
              ),
            ),
            Text(
              weight.toStringAsFixed(2),
              style: const TextStyle(
                fontSize: 12,
                color: AppColors.textTertiary,
                fontVariations: [FontVariation('wght', 600)],
              ),
            ),
          ],
        ),
        const SizedBox(height: 5),
        ClipRRect(
          borderRadius: BorderRadius.circular(999),
          child: LinearProgressIndicator(
            value: max <= 0 ? 0 : (weight / max).clamp(0.0, 1.0),
            minHeight: 5,
            backgroundColor: AppColors.surfaceMuted,
            valueColor: const AlwaysStoppedAnimation(AppColors.accentInk),
          ),
        ),
      ],
    );
  }
}

class _Card extends StatelessWidget {
  const _Card({required this.title, required this.child});

  final String title;
  final Widget child;

  @override
  Widget build(BuildContext context) {
    return Container(
      width: double.infinity,
      padding: const EdgeInsets.fromLTRB(20, 18, 20, 20),
      decoration: BoxDecoration(
        color: AppColors.surface,
        borderRadius: BorderRadius.circular(24),
        border: Border.all(color: AppColors.border),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(
            title,
            style: const TextStyle(
              fontSize: 13.5,
              color: AppColors.textSecondary,
              fontVariations: [FontVariation('wght', 600)],
            ),
          ),
          const SizedBox(height: 12),
          child,
        ],
      ),
    );
  }
}

class _Row extends StatelessWidget {
  const _Row({
    required this.label,
    required this.value,
    this.emphasize = false,
  });

  final String label;
  final String value;
  final bool emphasize;

  @override
  Widget build(BuildContext context) {
    return Row(
      children: [
        Expanded(
          child: Text(
            label,
            style: const TextStyle(
              fontSize: 13.5,
              color: AppColors.textSecondary,
            ),
          ),
        ),
        Text(
          value,
          style: TextStyle(
            fontSize: emphasize ? 15.5 : 14,
            color: emphasize ? AppColors.primaryDark : AppColors.textPrimary,
            fontVariations: const [FontVariation('wght', 700)],
          ),
        ),
      ],
    );
  }
}
