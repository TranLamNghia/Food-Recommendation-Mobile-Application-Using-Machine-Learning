import 'package:flutter/material.dart';

import '../../core/theme/app_colors.dart';
import '../../data/api/failure.dart';
import '../../data/api/feedback_api.dart';
import '../../data/session.dart';

/// Every rating the user has sent, newest first — §7.8.2.
///
/// Rating a dish again writes a new row, so one dish can appear twice: the
/// older answer is history, not a mistake.
class MyRatingsScreen extends StatefulWidget {
  const MyRatingsScreen({super.key});

  static const pageSize = 20;

  static Future<void> open(BuildContext context) => Navigator.of(
    context,
  ).push(MaterialPageRoute(builder: (_) => const MyRatingsScreen()));

  @override
  State<MyRatingsScreen> createState() => _MyRatingsScreenState();
}

class _MyRatingsScreenState extends State<MyRatingsScreen> {
  final _ratings = <FeedbackResult>[];
  int _page = 0;
  bool _more = true;
  bool _loading = false;
  bool _started = false;
  ApiFailure? _error;

  @override
  void didChangeDependencies() {
    super.didChangeDependencies();
    if (_started) return;
    _started = true;
    _loadMore();
  }

  Future<void> _loadMore() async {
    if (_loading) return;
    final session = SessionScope.of(context);
    setState(() {
      _loading = true;
      _error = null;
    });
    try {
      final rows = await session.myRatings(
        page: _page + 1,
        pageSize: MyRatingsScreen.pageSize,
      );
      if (!mounted) return;
      setState(() {
        _page++;
        _ratings.addAll(rows);
        _more = rows.length == MyRatingsScreen.pageSize;
      });
    } on ApiFailure catch (failure) {
      if (mounted) setState(() => _error = failure);
    } finally {
      if (mounted) setState(() => _loading = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      backgroundColor: AppColors.background,
      appBar: AppBar(
        backgroundColor: AppColors.background,
        surfaceTintColor: Colors.transparent,
        title: Text(
          'Đánh giá của tôi',
          style: Theme.of(context).textTheme.titleLarge,
        ),
      ),
      body: _ratings.isEmpty && !_loading && _error == null
          ? Center(
              child: Padding(
                padding: const EdgeInsets.all(40),
                child: Text(
                  'Chưa có đánh giá nào. Ghi món đã ăn rồi chấm sao ngay '
                  'trong nhật ký.',
                  textAlign: TextAlign.center,
                  style: Theme.of(context).textTheme.bodyMedium,
                ),
              ),
            )
          : ListView.separated(
              padding: const EdgeInsets.fromLTRB(20, 8, 20, 28),
              itemCount: _ratings.length + 1,
              separatorBuilder: (_, _) => const SizedBox(height: 10),
              itemBuilder: (context, i) =>
                  i < _ratings.length ? _RatingTile(_ratings[i]) : _footer(),
            ),
    );
  }

  Widget _footer() {
    if (_loading) {
      return const Padding(
        padding: EdgeInsets.all(20),
        child: Center(child: CircularProgressIndicator()),
      );
    }
    if (_error case final ApiFailure failure) {
      return Column(
        children: [
          Text(failure.message, textAlign: TextAlign.center),
          TextButton(onPressed: _loadMore, child: const Text('Thử lại')),
        ],
      );
    }
    if (!_more) return const SizedBox.shrink();
    return TextButton(onPressed: _loadMore, child: const Text('Xem thêm'));
  }
}

class _RatingTile extends StatelessWidget {
  const _RatingTile(this.rating);

  final FeedbackResult rating;

  @override
  Widget build(BuildContext context) {
    final at = rating.createdAt.toLocal();
    String two(int n) => n.toString().padLeft(2, '0');
    return Container(
      padding: const EdgeInsets.all(14),
      decoration: BoxDecoration(
        color: AppColors.surface,
        borderRadius: BorderRadius.circular(18),
        border: Border.all(color: AppColors.border),
      ),
      child: Column(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          Text(
            rating.foodName,
            style: const TextStyle(
              fontSize: 15.5,
              color: AppColors.textPrimary,
              fontVariations: [FontVariation('wght', 700)],
            ),
          ),
          const SizedBox(height: 6),
          Row(
            children: [
              Semantics(
                label: '${rating.rating} trên 5 sao',
                child: Row(
                  children: [
                    for (var i = 1; i <= 5; i++)
                      Icon(
                        i <= rating.rating
                            ? Icons.star_rounded
                            : Icons.star_outline_rounded,
                        size: 18,
                        color: i <= rating.rating
                            ? AppColors.carb
                            : AppColors.textTertiary,
                      ),
                  ],
                ),
              ),
              const Spacer(),
              Text(
                '${two(at.day)}/${two(at.month)}/${at.year}',
                style: const TextStyle(
                  fontSize: 12.5,
                  color: AppColors.textSecondary,
                ),
              ),
            ],
          ),
          if (rating.comment case final String comment
              when comment.isNotEmpty) ...[
            const SizedBox(height: 8),
            Text(comment, style: Theme.of(context).textTheme.bodyMedium),
          ],
        ],
      ),
    );
  }
}
