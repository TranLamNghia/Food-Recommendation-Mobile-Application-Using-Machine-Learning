// The controls every paginated list in the console shares: a search box, a
// drop-down filter, and the pager under the table.

import 'package:flutter/material.dart';

import '../../core/theme/app_colors.dart';
import '../../data/api/admin_api.dart';

/// Rows per page in the console. The server caps it at 100.
const adminPageSize = 50;

/// A search box that asks on Enter, on the arrow, and when it is cleared.
class AdminSearchBox extends StatelessWidget {
  const AdminSearchBox({
    super.key,
    required this.controller,
    required this.hint,
    required this.onSearch,
  });

  final TextEditingController controller;
  final String hint;
  final VoidCallback onSearch;

  @override
  Widget build(BuildContext context) => SizedBox(
    width: 300,
    child: TextField(
      controller: controller,
      onSubmitted: (_) => onSearch(),
      decoration: InputDecoration(
        hintText: hint,
        isDense: true,
        prefixIcon: const Icon(Icons.search_rounded, size: 20),
        border: const OutlineInputBorder(),
        suffixIcon: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            ValueListenableBuilder(
              valueListenable: controller,
              builder: (_, value, _) => value.text.isEmpty
                  ? const SizedBox.shrink()
                  : IconButton(
                      tooltip: 'Xóa từ khóa',
                      icon: const Icon(Icons.close_rounded, size: 18),
                      onPressed: () {
                        controller.clear();
                        onSearch();
                      },
                    ),
            ),
            IconButton(
              tooltip: 'Tìm',
              icon: const Icon(Icons.arrow_forward_rounded, size: 20),
              onPressed: onSearch,
            ),
          ],
        ),
      ),
    ),
  );
}

/// One filter. `null` is always the first choice and means "no filter".
class AdminFilter<T> extends StatelessWidget {
  const AdminFilter({
    super.key,
    required this.value,
    required this.allLabel,
    required this.options,
    required this.onChanged,
  });

  final T? value;
  final String allLabel;
  final Map<T, String> options;
  final ValueChanged<T?> onChanged;

  @override
  Widget build(BuildContext context) => Container(
    height: 44,
    padding: const EdgeInsets.symmetric(horizontal: 12),
    decoration: BoxDecoration(
      color: AppColors.surface,
      borderRadius: BorderRadius.circular(10),
      border: Border.all(color: AppColors.border),
    ),
    child: DropdownButtonHideUnderline(
      child: DropdownButton<T?>(
        value: value,
        // Merged into the theme's: a bare style loses the app's typeface.
        style: Theme.of(context).textTheme.bodyMedium?.copyWith(
          fontSize: 13.5,
          color: AppColors.textPrimary,
        ),
        items: [
          DropdownMenuItem<T?>(child: Text(allLabel)),
          for (final MapEntry(:key, :value) in options.entries)
            DropdownMenuItem<T?>(value: key, child: Text(value)),
        ],
        onChanged: onChanged,
      ),
    ),
  );
}

/// "51–100 trên 611" and the way to the pages on either side.
class AdminPager extends StatelessWidget {
  const AdminPager({super.key, required this.page, required this.onGo});

  final AdminPage<Object> page;
  final ValueChanged<int> onGo;

  @override
  Widget build(BuildContext context) {
    final first = (page.page - 1) * page.pageSize + 1;
    final last = first + page.items.length - 1;
    return Padding(
      padding: const EdgeInsets.only(top: 10),
      child: Row(
        mainAxisAlignment: MainAxisAlignment.end,
        children: [
          Text(
            '$first–$last trên ${page.totalItems}',
            style: const TextStyle(
              fontSize: 13.5,
              color: AppColors.textSecondary,
            ),
          ),
          const SizedBox(width: 12),
          IconButton(
            tooltip: 'Trang trước',
            icon: const Icon(Icons.chevron_left_rounded),
            onPressed: page.page > 1 ? () => onGo(page.page - 1) : null,
          ),
          Text(
            'Trang ${page.page}/${page.totalPages}',
            style: const TextStyle(fontSize: 13.5),
          ),
          IconButton(
            tooltip: 'Trang sau',
            icon: const Icon(Icons.chevron_right_rounded),
            onPressed: page.hasMore ? () => onGo(page.page + 1) : null,
          ),
        ],
      ),
    );
  }
}
