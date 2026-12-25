-- ════════════════════════════════════════════════════════════════════════
-- 010 — `users.google_sub`: tài khoản nào được tạo bằng Google
--
-- `sub` là mã Google cấp cho một người và không bao giờ đổi, còn địa chỉ
-- email thì đổi được. Nên lần đăng nhập sau tìm theo cột này, không theo
-- email.
--
-- NULL = tài khoản đăng ký bằng mật khẩu. Hai loại KHÔNG tự gộp: đăng ký
-- bằng mật khẩu không xác minh email, nên gộp theo email sẽ cho người đã
-- đăng ký sẵn bằng Gmail của người khác vào chung tài khoản với họ.
--
-- `password_hash` vẫn NOT NULL. Tài khoản Google nhận băm của một chuỗi ngẫu
-- nhiên không ai biết, nên đăng nhập bằng mật khẩu luôn sai cho tới khi chủ
-- tài khoản tự đặt mật khẩu qua "Quên mật khẩu".
--
-- Backend bản cũ vẫn chạy được trên lược đồ này, vì cột cho phép NULL.
-- Chạy migration TRƯỚC khi đưa backend bản mới lên.
-- ════════════════════════════════════════════════════════════════════════

ALTER TABLE users
    ADD COLUMN google_sub VARCHAR(255) NULL AFTER password_hash,
    ADD UNIQUE KEY uq_user_google_sub (google_sub);
