-- ════════════════════════════════════════════════════════════════════════
-- 011 — `user_conditions.severity`: mặc định chuyển sang `severe`
--
-- Ứng dụng đã bỏ câu hỏi "nhẹ · vừa · nặng" dưới mỗi bệnh lý. Đo trên
-- danh mục 771 món thì câu hỏi đó sai theo cả hai hướng cùng lúc:
--
--   · Trong 20 dòng `condition_rules`, chỉ 2 dòng có `severity_min` trên
--     `mild` — Gút `exclude_tag` từ `moderate`, và Tăng huyết áp
--     `sodium_mg <= 500/khẩu phần` từ `severe`. Với 11 trong 13 bệnh lý,
--     cả ba mức cho ra CÙNG một tập món. Một câu hỏi mà câu trả lời không
--     đổi gì sẽ dạy người dùng rằng các câu trả lời đều không quan trọng.
--
--   · Chỗ duy nhất nó đổi kết quả thì lại đổi sai hướng. Người bị gút chọn
--     "nhẹ" giữ nguyên cả 771 món, trong khi "vừa" trở lên còn 580 — tức
--     là người bệnh tự tắt một luật an toàn, bằng cách tự chấm điểm mức độ
--     bệnh của chính mình. Đó không phải việc của họ.
--
-- Nên mọi khai báo giờ đi với `severe`: khai một bệnh nghĩa là mọi luật
-- viết cho bệnh đó đều áp dụng.
--
-- Hai cột `severity` và `condition_rules.severity_min` VẪN GIỮ. Quản trị
-- viên còn nâng `severity_min` của một luật lên được, và khi đó cơ chế cũ
-- hoạt động trở lại mà không cần migration nào.
--
-- Phần dữ liệu đã có được cập nhật riêng, trước khi chạy tệp này: 61 dòng
-- `moderate` thành `severe`, 4 dòng đã là `severe` giữ nguyên. Câu UPDATE
-- dưới đây viết lại cho idempotent — chạy lần hai không đổi gì thêm.
--
-- Backend bản cũ vẫn chạy được trên lược đồ này: ENUM không đổi, chỉ đổi
-- giá trị mặc định của cột.
-- ════════════════════════════════════════════════════════════════════════

ALTER TABLE user_conditions
    MODIFY COLUMN severity ENUM('mild','moderate','severe')
        NOT NULL DEFAULT 'severe';

UPDATE user_conditions SET severity = 'severe' WHERE severity <> 'severe';
