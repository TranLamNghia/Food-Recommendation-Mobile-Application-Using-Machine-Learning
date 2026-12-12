import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:nutrition_app/core/widgets/dish_image.dart';
import 'package:nutrition_app/data/models/food_brief.dart';

/// The ladder [DishImage] walks: photo → bundled asset → role gradient.
///
/// These check which **provider** the widget reaches for, not what the
/// pixels end up looking like. A widget test has no network, so asserting
/// on a rendered photo would only ever be asserting on the error path.
void main() {
  FoodBrief dish({String? imageUrl, String? imageAsset}) => FoodBrief(
    id: 'f1',
    name: 'Phở bò',
    category: 'Món nước',
    dishRole: 'main',
    spiceLevel: 0,
    kcal: 420,
    servingSizeG: 400,
    imageUrl: imageUrl,
    imageAsset: imageAsset,
  );

  Future<void> pump(WidgetTester tester, FoodBrief food) =>
      tester.pumpWidget(MaterialApp(
        home: Scaffold(
          body: SizedBox(width: 100, height: 100, child: DishImage(food: food)),
        ),
      ));

  testWidgets('a dish with a photo loads it from the network', (tester) async {
    await pump(tester, dish(imageUrl: 'https://res.cloudinary.com/x/pho.png'));

    final image = tester.widget<Image>(find.byType(Image));
    final provider = image.image as NetworkImage;
    expect(provider.url, 'https://res.cloudinary.com/x/pho.png');
  });

  testWidgets('a photo wins over a bundled asset', (tester) async {
    await pump(tester, dish(
      imageUrl: 'https://res.cloudinary.com/x/pho.png',
      imageAsset: 'assets/images/placeholder.png',
    ));

    expect(tester.widget<Image>(find.byType(Image)).image, isA<NetworkImage>());
  });

  testWidgets('with no photo it falls back to the bundled asset',
      (tester) async {
    await pump(tester, dish(imageAsset: 'assets/images/placeholder.png'));

    final provider = tester.widget<Image>(find.byType(Image)).image;
    expect(provider, isA<AssetImage>());
    expect((provider as AssetImage).assetName, 'assets/images/placeholder.png');
  });

  /// The ordinary case for the whole catalogue before the images were
  /// generated, and still the case for any dish whose generation failed.
  testWidgets('with nothing at all it draws the role gradient and icon',
      (tester) async {
    await pump(tester, dish());

    expect(find.byType(Image), findsNothing);
    expect(find.byType(DecoratedBox), findsWidgets);
    // The icon comes from dish_role via DishLook, so the card still reads.
    expect(find.byType(Text), findsOneWidget);
  });

  /// An empty string is not a photo. The column is nullable, but an UPDATE
  /// that cleared it by writing '' rather than NULL would otherwise send
  /// Image.network at an empty URL and leave a broken box.
  testWidgets('an empty url counts as no photo', (tester) async {
    await pump(tester, dish(imageUrl: ''));

    expect(find.byType(Image), findsNothing);
  });

  testWidgets('the notice says the photo is generated and is not the source '
      'of the figures', (tester) async {
    await tester.pumpWidget(const MaterialApp(
      home: Scaffold(body: DishImageNotice()),
    ));

    final text = tester.widget<Text>(find.byType(Text)).data!;
    expect(text, contains('AI'));
    expect(text, contains('không phải ảnh món thật'));
    // The second half is the one that matters: somebody reading
    // ingredients off the picture would be reading fiction.
    expect(text, contains('không lấy từ ảnh'));
  });
}
