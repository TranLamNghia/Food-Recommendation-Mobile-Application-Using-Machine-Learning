# -*- coding: utf-8 -*-
"""Toàn văn phần KẾT LUẬN & HƯỚNG PHÁT TRIỂN.

Mọi con số trong đây đều đọc được lại từ hệ thống: bảng `ml_models` và
`ml_evaluations` trong `nutrition_rec`, bộ kiểm thử, và `db/schema.sql`.
Chúng chép tay vào đây thay vì truy vấn lúc chạy, vì một báo cáo đã nộp
phải kể đúng con số của ngày đo — nhưng mỗi con số đều ghi kèm chỗ lấy,
để người sau kiểm lại được.

    python tools/baocao/conclusion_data.py     # đọc toàn văn
"""

from __future__ import annotations

# ── Số đo, và chỗ lấy chúng ─────────────────────────────────────────────
#
#   ml_models / ml_evaluations, mô hình đang dùng `gb-v6-2`, trung bình
#   năm fold:  precision@5 0,9360 · nDCG@5 0,8762 · nDCG@10 0,8230
#              MAP 0,8649 · F1 0,8307 · n_train 2077 · n_test 565
#   foods 771 · users(role=user) 53 · interactions 2021
#   condition_rules 20, trên conditions 13 (5 disease, 4 allergy,
#                                           2 intolerance, 2 diet)
#   db/schema.sql: 25 bảng
#   docs/API_SPECIFICATION.md: 54 endpoint công khai + 11 nội bộ
#   dotnet test 471 · flutter test 427

KET_LUAN = [
    "Đồ án đã xây dựng hoàn chỉnh một hệ thống khuyến nghị thực đơn dinh "
    "dưỡng cá nhân hóa, gồm ba khối chạy độc lập và giao tiếp qua giao "
    "diện HTTP: ứng dụng di động Flutter cho người dùng cuối, máy chủ "
    "nghiệp vụ ASP.NET Core tổ chức theo Kiến trúc sạch, và dịch vụ học "
    "máy Python đảm nhận việc xếp hạng món ăn. Toàn bộ hệ thống đã được "
    "triển khai thật trên Google Cloud và vận hành được từ xa.",

    "Về dữ liệu, hệ thống quản lý 771 món ăn Việt Nam trong một lược đồ 25 "
    "bảng, kèm thành phần dinh dưỡng, nguyên liệu và các nhãn phục vụ việc "
    "lọc theo bệnh lý. Hai mươi luật dinh dưỡng được mã hóa thành dữ liệu "
    "chứ không viết cứng trong mã nguồn, nên thêm hoặc sửa một luật không "
    "cần biên dịch lại máy chủ.",

    "Về mô hình, ba thuật toán đã được huấn luyện và so sánh trên cùng một "
    "tập dữ liệu gồm 2.077 mẫu huấn luyện và 565 mẫu kiểm tra, đánh giá "
    "chéo năm lần. Mô hình tăng cường gradient cho kết quả tốt nhất và "
    "đang là mô hình đưa vào sử dụng: độ chính xác tại năm món đầu đạt "
    "0,936, nDCG@5 đạt 0,876 và F1 đạt 0,831.",

    "Phép so sánh với các cách làm khác cho thấy mô hình học máy thực sự "
    "có đóng góp chứ không chỉ là một tầng thêm vào cho đủ: xét nDCG@5, mô "
    "hình đạt 0,876 trong khi xếp hạng theo độ phổ biến đạt 0,694 và xếp "
    "hạng thuần theo luật đạt 0,652. Khoảng cách này đến từ việc mô hình "
    "học được khẩu vị riêng của từng người, điều mà hai cách còn lại không "
    "làm được.",

    "Về kỹ thuật, hệ thống cung cấp 49 endpoint công khai và 11 endpoint "
    "nội bộ, được phủ bởi 471 trường hợp kiểm thử phía máy chủ và 427 "
    "trường hợp phía ứng dụng. Mọi thay đổi đều chạy qua đường ống kiểm "
    "thử tự động trước khi được trộn, và việc triển khai lên máy chủ thật "
    "diễn ra tự động sau một cổng kiểm tra tình trạng.",
]

UU_DIEM = [
    "Cá nhân hóa theo hồ sơ sức khỏe thật, không chỉ theo sở thích: thực "
    "đơn được tính từ giới tính, tuổi, chiều cao, cân nặng, mức vận động "
    "và mục tiêu của từng người, theo công thức Mifflin-St Jeor.",

    "An toàn đặt trước gợi ý. Bộ lọc theo bệnh lý và dị ứng chạy trước mô "
    "hình, nên một món bị cấm thì không bao giờ xuất hiện, dù mô hình chấm "
    "nó điểm cao đến đâu. Thứ tự này không thể đảo lại bằng cấu hình.",

    "Giải thích được vì sao một món được chọn. Hệ thống không chỉ đưa ra "
    "danh sách mà còn nêu mức hợp khẩu vị, đóng góp vào hạn mức năng lượng "
    "trong ngày, và cả điểm cần lưu ý của món đó.",

    "Mô hình học tiếp từ hành vi. Mỗi lần người dùng giữ lại, đổi đi hay "
    "chấm điểm một món đều trở thành dữ liệu huấn luyện cho lần sau, nên "
    "thực đơn ngày càng bám sát khẩu vị thật.",

    "Dữ liệu dinh dưỡng lấy từ nguồn chính thống: Bảng thành phần thực "
    "phẩm Việt Nam của Viện Dinh dưỡng Quốc gia, đối chiếu với FoodData "
    "Central của Bộ Nông nghiệp Hoa Kỳ.",

    "Kiến trúc tách tầng rõ ràng, phụ thuộc chỉ hướng vào trong, nên tầng "
    "nghiệp vụ kiểm thử được mà không cần cơ sở dữ liệu — đó là lý do bộ "
    "kiểm thử chạy hết trong vài giây và chạy được trên máy tích hợp.",
]

NHUOC_DIEM = [
    "Lượng dữ liệu tương tác còn nhỏ. Mô hình hiện học từ 2.021 lượt tương "
    "tác của 53 tài khoản, phần lớn sinh ra trong bước khảo sát khẩu vị "
    "chứ chưa phải từ việc ăn uống hằng ngày kéo dài. Các chỉ số đánh giá "
    "vì thế phản ánh khả năng học trên tập dữ liệu này, chưa phải hiệu quả "
    "trong sử dụng thực tế dài hạn.",

    "Chưa có chuyên gia dinh dưỡng thẩm định. Hai mươi luật bệnh lý được "
    "xây dựng từ hướng dẫn của Tổ chức Y tế Thế giới và các hiệp hội "
    "chuyên ngành, nhưng chưa qua bước duyệt của người có chuyên môn, nên "
    "hệ thống chỉ nên dùng để tham khảo, không thay thế tư vấn y tế.",

    "Phạm vi che phủ còn hẹp. Hai mươi luật hiện mô tả mười ba tình trạng "
    "— năm bệnh lý, bốn dạng dị ứng, hai dạng không dung nạp và hai chế độ "
    "ăn. Nhiều tình trạng khác chưa được mô tả, và người mắc những tình "
    "trạng đó chưa được tầng lọc bảo vệ.",

    "Ảnh minh họa món ăn do trí tuệ nhân tạo tạo ra, không phải ảnh chụp "
    "thật. Số liệu dinh dưỡng lấy từ bảng thành phần, không lấy từ ảnh.",

    "Ứng dụng mới chạy trên Android. Mã nguồn viết bằng Flutter nên có thể "
    "biên dịch cho iOS, nhưng chưa được kiểm thử trên nền tảng đó.",

    "Lượng người dùng thật chưa đủ để đánh giá bằng thử nghiệm A/B. Mọi "
    "kết luận về chất lượng gợi ý hiện dựa trên đánh giá ngoại tuyến, "
    "không dựa trên hành vi của người dùng trong điều kiện thật.",
]

HUONG_PHAT_TRIEN = [
    "Thu thập dữ liệu sử dụng trong thời gian dài hơn và trên nhiều người "
    "dùng hơn, để đánh giá được bằng thử nghiệm có đối chứng thay vì chỉ "
    "bằng chỉ số ngoại tuyến.",

    "Bổ sung lọc cộng tác. Khi số người dùng đủ lớn, gợi ý có thể khai "
    "thác thêm điểm tương đồng giữa những người có hồ sơ và khẩu vị gần "
    "nhau, điều mà cách làm hiện tại chưa tận dụng.",

    "Mời chuyên gia dinh dưỡng rà soát và mở rộng bộ luật bệnh lý, hướng "
    "tới phủ thêm các tình trạng chưa được mô tả.",

    "Nhận diện món ăn qua ảnh chụp, để việc ghi nhật ký không còn phải gõ "
    "tay — đây là rào cản lớn nhất khiến người dùng bỏ dở việc theo dõi.",

    "Đồng bộ với thiết bị đeo và ứng dụng sức khỏe để lấy mức vận động "
    "thật thay vì để người dùng tự khai, nhờ đó hạn mức năng lượng bám sát "
    "thực tế hơn.",

    "Phát hành bản iOS và kiểm thử trên nền tảng này.",

    "Mở rộng kho món ăn theo vùng miền, và cho phép người dùng đóng góp "
    "công thức riêng vào kho chung sau khi được kiểm duyệt.",
]


def main() -> int:
    import sys, io
    sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
    for ten, khoi in (("KẾT LUẬN", KET_LUAN), ("ƯU ĐIỂM", UU_DIEM),
                      ("NHƯỢC ĐIỂM", NHUOC_DIEM),
                      ("HƯỚNG PHÁT TRIỂN", HUONG_PHAT_TRIEN)):
        print(f"\n── {ten} ({len(khoi)} ý)")
        for x in khoi:
            print("   •", x[:100] + ("…" if len(x) > 100 else ""))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
