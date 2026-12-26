import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:nutrition_app/data/api/profile_api.dart';
import 'package:nutrition_app/data/models/health_profile.dart';
import 'package:nutrition_app/data/session.dart';
import 'package:nutrition_app/features/onboarding/steps/conditions_step.dart';

/// Declaring a condition applies every rule written for it.
///
/// The screen used to ask "nhẹ · vừa · nặng" under each disease, and the
/// answer fed `condition_rules.severity_min`. Measured against the live
/// catalogue, that question was wrong in both directions at once:
///
///  * For eleven of the thirteen conditions it changed **nothing** — every
///    allergy, intolerance and diet rule applies from `mild` upwards, so
///    all three answers produced the same dishes. A question whose answer
///    changes nothing teaches people that the answers do not matter.
///  * Where it did change something it changed it the wrong way. Gout's
///    `exclude_tag` rule starts at `moderate`, so a user who picked "nhẹ"
///    kept all 771 dishes instead of 580 — a safety filter switched off by
///    someone grading their own illness, which is not theirs to grade.
///
/// So the control is gone and every declaration travels as `severe`. These
/// checks pin that, because the failure mode if it comes back is silent:
/// nothing throws, no test about dishes goes red, the plan simply stops
/// excluding food it should exclude.
void main() {
  /// A frame tall enough that the whole list builds without scrolling, so
  /// `find` reaches the last disease as well as the first.
  Future<void> pumpStep(WidgetTester tester, HealthProfile profile) async {
    tester.view
      ..physicalSize = const Size(1200, 3200)
      ..devicePixelRatio = 1.0;
    addTearDown(tester.view.reset);

    await tester.pumpWidget(MaterialApp(
      home: SessionScope(
        session: AppSession(),
        child: ConditionsStep(
          profile: profile,
          progress: 0.9,
          onBack: null,
          onNext: () {},
          onChanged: () {},
          kind: ConditionKind.disease,
        ),
      ),
    ));
    // The live-count card debounces for 350 ms before it asks; let that
    // timer fire and settle, or the binding reports it still pending when
    // the tree is torn down.
    await tester.pump(const Duration(milliseconds: 400));
    await tester.pumpAndSettle();
  }

  testWidgets('the diseases screen offers no severity control', (tester) async {
    await pumpStep(tester, HealthProfile());

    expect(find.text('Bạn có bệnh lý nào không?'), findsOneWidget);
    expect(find.text('Gút'), findsOneWidget, reason: 'the list still renders');

    for (final label in const ['Mức độ', 'Nhẹ', 'Vừa', 'Nặng']) {
      expect(find.text(label), findsNothing, reason: '"$label" is back');
    }
    expect(find.byType(ChoiceChip), findsNothing);
  });

  testWidgets('picking a disease stores no severity for it', (tester) async {
    final profile = HealthProfile();
    await pumpStep(tester, profile);

    await tester.tap(find.text('Gút'));
    await tester.pump(const Duration(milliseconds: 400));
    await tester.pumpAndSettle();

    expect(profile.conditions, contains('gout'));
    expect(
      profile.severities,
      isEmpty,
      reason: 'nothing writes to the map any more',
    );
  });

  test('an unanswered severity is the strictest one, not the mildest', () {
    // Both halves of the pipe, because they are declared separately and a
    // mismatch would send one value and count with another.
    expect(HealthProfile.defaultSeverity, 'severe');
    expect(DeclaredCondition.defaultSeverity, 'severe');

    expect(HealthProfile().severityOf('gout'), 'severe');
    expect(
      const DeclaredCondition(
        conditionId: 5,
        nameVi: 'Gút',
        conditionType: 'disease',
      ).toJson()['severity'],
      'severe',
    );
  });
}
