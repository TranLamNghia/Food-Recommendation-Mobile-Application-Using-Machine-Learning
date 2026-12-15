import 'package:flutter/material.dart';

import '../../data/models/food_brief.dart';
import '../dish_look.dart';

/// The picture of a dish, with everything it falls back to.
///
/// ## Three layers, in this order
///
/// 1. `imageUrl` — an illustration on Cloudinary, generated for the dish by
///    `tools/ops/generate_food_images.py`.
/// 2. `imageAsset` — a file shipped inside the app, for the handful of
///    dishes the interface was designed against.
/// 3. The role gradient and its icon, from [DishLook]. Always available,
///    because it is computed from `dish_role` and needs no network at all.
///
/// The order matters for the obvious reason, and for a less obvious one: the
/// gradient is not a loading state. A dish whose photo is still arriving
/// shows its gradient, so a list never flashes empty boxes, and a phone with
/// no signal shows a catalogue that still reads.
///
/// ## These photos are illustrations
///
/// A dish photo here was drawn by a model from the dish's name and its
/// ingredient list. It is not a photograph of any real plate of food, and
/// **what is visible in it is not evidence of anything**: the nutrition
/// figures come from `food_nutrition`, a separate source, and the picture is
/// never consulted. Where a photo is shown large enough to be studied —
/// the dish detail screen — say so on the screen. See [DishImageNotice].
class DishImage extends StatelessWidget {
  const DishImage({
    super.key,
    required this.food,
    this.fit = BoxFit.cover,
    this.iconSize = 76,
  });

  final FoodBrief food;
  final BoxFit fit;

  /// How large the fallback icon is drawn. A thumbnail in a list wants a
  /// much smaller one than a full-width card.
  final double iconSize;

  @override
  Widget build(BuildContext context) {
    final url = food.imageUrl;
    if (url != null && url.isNotEmpty) {
      return Image.network(
        url,
        fit: fit,
        // While it loads, and if it fails, the dish still looks like
        // itself rather than like a broken box. `loadingBuilder` fires on
        // every frame of the download, so this must stay cheap.
        loadingBuilder: (context, child, progress) =>
            progress == null ? child : _Fallback(food: food, iconSize: iconSize),
        errorBuilder: (context, error, stack) =>
            _Fallback(food: food, iconSize: iconSize),
      );
    }

    final asset = food.imageAsset;
    if (asset != null && asset.isNotEmpty) {
      return Image.asset(
        asset,
        fit: fit,
        errorBuilder: (context, error, stack) =>
            _Fallback(food: food, iconSize: iconSize),
      );
    }

    return _Fallback(food: food, iconSize: iconSize);
  }
}

class _Fallback extends StatelessWidget {
  const _Fallback({required this.food, required this.iconSize});

  final FoodBrief food;
  final double iconSize;

  @override
  Widget build(BuildContext context) => DecoratedBox(
    decoration: BoxDecoration(
      gradient: LinearGradient(
        colors: food.gradient,
        begin: Alignment.topLeft,
        end: Alignment.bottomRight,
      ),
    ),
    child: Center(
      child: Text(food.emoji, style: TextStyle(fontSize: iconSize)),
    ),
  );
}

/// The line that tells the reader a dish photo was generated.
///
/// Shown wherever a photo is large enough that somebody might read the
/// ingredients off it. Without this line the app is making a claim it
/// cannot support: that this is what the dish looks like, and that what is
/// on the plate is what was counted. Neither is true — the figures come
/// from `food_nutrition`, and the picture had no part in them.
///
/// It is deliberately not a dismissible tooltip. A notice that has to be
/// tapped to be read is a notice most people never read.
class DishImageNotice extends StatelessWidget {
  const DishImageNotice({super.key, this.color});

  final Color? color;

  @override
  Widget build(BuildContext context) {
    final tint = color ?? Theme.of(context).colorScheme.onSurfaceVariant;
    return Row(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Icon(Icons.auto_awesome_outlined, size: 13, color: tint),
        const SizedBox(width: 5),
        Expanded(
          child: Text(
            'Ảnh minh họa do AI tạo, không phải ảnh món thật. '
            'Số liệu dinh dưỡng lấy từ bảng thành phần, không lấy từ ảnh.',
            style: TextStyle(fontSize: 11, height: 1.35, color: tint),
          ),
        ),
      ],
    );
  }
}
