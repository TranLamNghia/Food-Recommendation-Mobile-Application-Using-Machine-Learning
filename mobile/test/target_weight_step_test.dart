import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:nutrition_app/data/models/health_profile.dart';
import 'package:nutrition_app/features/onboarding/steps/target_weight_step.dart';
import 'package:nutrition_app/features/onboarding/widgets/value_wheel.dart';

/// The target-weight wheel has to agree with the goal that was just chosen.
///
/// Found on a real phone: somebody at 70 kg chose **gain weight**, and the
/// wheel still offered 55. Two answers that contradict each other, saved
/// without a word, and then handed to step 1 as a +500 kcal surplus aimed
/// at a figure below where they started.
///
/// Nothing downstream catches it. The backend stores whatever target
/// arrives, and the energy maths works the same for a surplus toward a
/// lower number as for one toward a higher. The only place the
/// contradiction is visible is the screen where it is made.
void main() {
  HealthProfile profileAt(double kg, HealthGoal goal, {double? target}) =>
      HealthProfile()
        ..weightKg = kg
        ..goal = goal
        ..targetWeightKg = target;

  Future<ValueWheel> pumpWheel(
    WidgetTester tester,
    HealthProfile profile,
  ) async {
    await tester.pumpWidget(MaterialApp(
      home: TargetWeightStep(
        profile: profile,
        progress: 0.8,
        onBack: null,
        onNext: () {},
      ),
    ));
    return tester.widget<ValueWheel>(find.byType(ValueWheel));
  }

  testWidgets('gaining cannot aim below where the person already is',
      (tester) async {
    final wheel = await pumpWheel(
        tester, profileAt(70, HealthGoal.gainWeight));

    expect(wheel.min, 70);
    expect(wheel.max, 150);
  });

  testWidgets('losing cannot aim above where the person already is',
      (tester) async {
    final wheel = await pumpWheel(
        tester, profileAt(70, HealthGoal.loseWeight));

    expect(wheel.min, 30);
    expect(wheel.max, 70);
  });

  /// The default lands five kilograms toward the goal, which is only a
  /// starting position — but it must be a legal one.
  testWidgets('the wheel opens on a value it is allowed to show',
      (tester) async {
    for (final goal in [HealthGoal.gainWeight, HealthGoal.loseWeight]) {
      final wheel = await pumpWheel(tester, profileAt(70, goal));
      expect(wheel.value, greaterThanOrEqualTo(wheel.min));
      expect(wheel.value, lessThanOrEqualTo(wheel.max));
    }
  });

  /// Somebody who goes back and changes "lose" to "gain" is carrying a
  /// stored target that is now on the wrong side. Honouring it would
  /// reintroduce the exact contradiction, through the back door.
  testWidgets('a saved target from the opposite goal is pulled back in range',
      (tester) async {
    final wheel = await pumpWheel(
      tester,
      profileAt(70, HealthGoal.gainWeight, target: 55),
    );

    expect(wheel.value, greaterThanOrEqualTo(70),
        reason: 'a target of 55 kg does not belong to a plan to gain weight');
  });

  /// Near the ends of the scale the two bounds must not cross or meet.
  testWidgets('the extremes still leave a wheel that can be turned',
      (tester) async {
    final heavy = await pumpWheel(
        tester, profileAt(150, HealthGoal.gainWeight));
    expect(heavy.min, lessThan(heavy.max));

    final light = await pumpWheel(
        tester, profileAt(30, HealthGoal.loseWeight));
    expect(light.min, lessThan(light.max));
  });
}
