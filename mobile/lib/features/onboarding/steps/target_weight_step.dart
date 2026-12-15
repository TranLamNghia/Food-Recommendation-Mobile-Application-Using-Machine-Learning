import 'package:flutter/material.dart';

import '../../../data/models/health_profile.dart';
import '../widgets/onboarding_scaffold.dart';
import '../widgets/value_wheel.dart';

/// Step 6 — the target weight.
///
/// Shown only when the goal is to gain or lose weight. Someone who chose
/// "maintain" or "healthy eating" has no such figure, and asking anyway only
/// makes the flow longer.
class TargetWeightStep extends StatefulWidget {
  const TargetWeightStep({
    super.key,
    required this.profile,
    required this.progress,
    required this.onBack,
    required this.onNext,
  });

  final HealthProfile profile;
  final double progress;
  final VoidCallback? onBack;
  final VoidCallback onNext;

  @override
  State<TargetWeightStep> createState() => _TargetWeightStepState();
}

class _TargetWeightStepState extends State<TargetWeightStep> {
  /// The widest the wheel ever goes.
  static const double _floor = 30;
  static const double _ceiling = 150;

  late double _target;

  /// Today's weight, which one end of the wheel is pinned to.
  double get _current => widget.profile.weightKg ?? 58;

  bool get _losing => widget.profile.goal == HealthGoal.loseWeight;

  /// The lowest the wheel offers.
  ///
  /// Losing weight can go all the way down; gaining cannot start below
  /// where the person already is. Without this the wheel happily offered a
  /// "target" of 55 kg to somebody at 70 kg who had just said they wanted
  /// to gain — two answers that contradict each other, saved without a
  /// word, and then fed to step 1 as a +500 kcal surplus aimed at a figure
  /// below the starting point.
  double get _min => _losing ? _floor : _current.clamp(_floor, _ceiling - 1);

  /// The highest the wheel offers — the mirror of [_min].
  double get _max => _losing ? _current.clamp(_floor + 1, _ceiling) : _ceiling;

  @override
  void initState() {
    super.initState();
    // Five kilograms in the direction of the goal, kept inside the wheel.
    // A saved answer is honoured, but only if it still agrees with the
    // goal: somebody who went back and changed "lose" to "gain" has a
    // stored target that is now on the wrong side of today's weight.
    final suggested =
        widget.profile.targetWeightKg ??
        (_losing ? _current - 5 : _current + 5);
    _target = suggested.clamp(_min, _max).toDouble();
  }

  /// Re-clamp when the goal or today's weight changes underneath us.
  ///
  /// `initState` runs once. The onboarding flow keys each step by its own
  /// enum, so going back and forward builds a fresh State and this never
  /// fires there — but a widget that is only correct because of how its
  /// parent happens to host it is one refactor away from being wrong, and
  /// the wrong value here is a target that contradicts the goal.
  @override
  void didUpdateWidget(TargetWeightStep old) {
    super.didUpdateWidget(old);
    final clamped = _target.clamp(_min, _max).toDouble();
    if (clamped != _target) {
      setState(() => _target = clamped);
    }
  }

  @override
  Widget build(BuildContext context) {
    return OnboardingScaffold(
      progress: widget.progress,
      onBack: widget.onBack,
      title: 'Bạn muốn về mức bao nhiêu?',
      subtitle: _losing
          ? 'Cân nặng hiện tại ${_fmt(_current)} kg là mức cao nhất chọn được'
          : 'Cân nặng hiện tại ${_fmt(_current)} kg là mức thấp nhất chọn được',
      center: true,
      onAction: () {
        widget.profile.targetWeightKg = _target;
        widget.onNext();
      },
      child: ValueWheel(
        min: _min,
        max: _max,
        value: _target,
        unit: 'kg',
        step: 0.5,
        fractionDigits: 1,
        onChanged: (v) => setState(() => _target = v),
      ),
    );
  }

  /// `58` rather than `58.0`, and `57,5` with the comma Vietnamese uses.
  static String _fmt(double kg) => kg == kg.roundToDouble()
      ? kg.toStringAsFixed(0)
      : kg.toStringAsFixed(1).replaceAll('.', ',');
}
