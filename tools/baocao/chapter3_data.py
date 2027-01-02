# -*- coding: utf-8 -*-
"""Toàn văn Chương 3 — XÂY DỰNG CHƯƠNG TRÌNH.

Tách khỏi `build_chapter3.py` vì hai việc khác nhau: tệp này là nội dung để
đọc và sửa như đọc một bản thảo, tệp kia là phép biến nó thành XML.

Phiên bản thư viện KHÔNG chép tay. Chúng đọc thẳng từ `backend/*/*.csproj`,
`mobile/pubspec.yaml` và `requirements.txt` lúc chạy, nên một lần nâng cấp
gói không để lại con số cũ trong báo cáo — lỗi mà chẳng ai soát ra, vì báo
cáo vẫn đọc trôi chảy.

Đọc toàn văn:
    python tools/baocao/chapter3_data.py
"""

from __future__ import annotations

import pathlib
import re

ROOT = pathlib.Path(__file__).resolve().parent.parent.parent


# ── Phiên bản, đọc từ chính các tệp khai báo ────────────────────────────

def goi_backend() -> dict[str, str]:
    """{tên gói: phiên bản} từ mọi .csproj, trừ gói chỉ dùng khi kiểm thử."""
    bo_qua = {
        "coverlet.collector", "Microsoft.NET.Test.Sdk",
        "xunit", "xunit.runner.visualstudio",
    }
    ra: dict[str, str] = {}
    for tep in sorted((ROOT / "backend").glob("*/*.csproj")):
        for ten, ver in re.findall(
            r'<PackageReference\s+Include="([^"]+)"\s+Version="([^"]+)"', tep.read_text(encoding="utf-8")
        ):
            if ten not in bo_qua:
                ra[ten] = ver
    return ra


# Gói của tính năng còn thử nghiệm, chưa trình bày trong báo cáo. Để
# ngoài danh sách thay vì mô tả vòng vo — một dòng né tránh còn khó hiểu
# hơn là không có dòng nào.
MOBILE_BO_QUA = {"record"}


def goi_mobile() -> dict[str, str]:
    """{tên gói: ràng buộc} trong mục `dependencies` của pubspec."""
    t = (ROOT / "mobile" / "pubspec.yaml").read_text(encoding="utf-8")
    m = re.search(r"^dependencies:\n(.*?)^\w", t, re.S | re.M)
    ra: dict[str, str] = {}
    for dong in (m.group(1) if m else "").splitlines():
        k = re.match(r"^  ([a-z_0-9]+):\s*(\^?[\d.]+)\s*$", dong)
        if k and k.group(1) not in MOBILE_BO_QUA:
            ra[k.group(1)] = k.group(2)
    return ra


def goi_ml() -> dict[str, str]:
    """{tên gói: ràng buộc} từ requirements.txt, bỏ gói chỉ cho Windows."""
    ra: dict[str, str] = {}
    for dong in (ROOT / "requirements.txt").read_text(encoding="utf-8").splitlines():
        dong = dong.strip()
        if not dong or dong.startswith("#") or ";" in dong:
            continue
        k = re.match(r"^([A-Za-z0-9_.-]+)\s*([<>=!~]+\s*[\d.]+)?", dong)
        if k:
            ra[k.group(1)] = (k.group(2) or "").replace(" ", "")
    return ra


# ── 3.1 Công cụ xây dựng chương trình ───────────────────────────────────

MO_DAU_31 = (
    "Hệ thống gồm ba khối chạy độc lập — máy chủ nghiệp vụ, ứng dụng di động "
    "và dịch vụ học máy — nên công cụ được trình bày theo từng khối. Mỗi khối "
    "có ngôn ngữ, trình biên dịch và bộ thư viện riêng; chúng chỉ gặp nhau ở "
    "giao diện HTTP đã đặc tả trong Chương 2."
)

MO_DAU_BACKEND = (
    "Máy chủ nghiệp vụ xây dựng trên nền ASP.NET Core, chia thành năm project "
    "theo Kiến trúc sạch (Clean Architecture): Api, Api.Application, "
    "Api.Domain, Api.Infrastructure và Api.Tests. Phụ thuộc chỉ hướng vào "
    "trong — Api.Domain không tham chiếu project nào — nên tầng nghiệp vụ "
    "kiểm thử được mà không cần cơ sở dữ liệu."
)

# Mô tả từng gói. Khóa phải trùng tên gói trong .csproj; gói nào thiếu mô tả
# sẽ bị `kiem_mo_ta()` báo, để một lần thêm thư viện không lọt vào báo cáo
# dưới dạng một dòng trống nghĩa.
MO_TA_BACKEND = {
    "Microsoft.AspNetCore.Authentication.JwtBearer":
        "Xác thực người gọi bằng JSON Web Token theo chuẩn Bearer. Mỗi yêu "
        "cầu tới endpoint có khóa đều phải mang một access token còn hạn.",
    "Microsoft.AspNetCore.OpenApi":
        "Sinh tài liệu OpenAPI trực tiếp từ mã nguồn, nên đặc tả luôn khớp "
        "với bộ điều khiển đang chạy chứ không phải một bản chép tay.",
    "Swashbuckle.AspNetCore.SwaggerUI":
        "Trang đọc tài liệu OpenAPI ngay trong trình duyệt, phục vụ tại "
        "đường dẫn /docs của máy chủ đã triển khai.",
    "Microsoft.OpenApi":
        "Mô hình đối tượng của tài liệu OpenAPI, dùng để chỉnh lược đồ sinh "
        "ra trước khi phát hành.",
    "Pomelo.EntityFrameworkCore.MySql":
        "Trình cung cấp Entity Framework Core cho MySQL: ánh xạ 25 bảng "
        "trong cơ sở dữ liệu thành lớp thực thể và dịch truy vấn LINQ sang "
        "câu lệnh SQL.",
    "MySqlConnector":
        "Trình điều khiển kết nối MySQL mà trình cung cấp trên sử dụng, và "
        "cũng là đường chạy những câu lệnh SQL viết tay trong tầng hạ tầng.",
    "BCrypt.Net-Next":
        "Băm mật khẩu theo thuật toán bcrypt có thêm muối. Cơ sở dữ liệu chỉ "
        "lưu giá trị băm, không nơi nào lưu mật khẩu gốc.",
    "Google.Apis.Auth":
        "Kiểm tra chữ ký và nội dung ID token do Google cấp, phục vụ chức "
        "năng đăng nhập bằng tài khoản Google.",
    "System.IdentityModel.Tokens.Jwt":
        "Phát và kiểm tra JWT của chính hệ thống, gồm cả cơ chế xoay vòng "
        "refresh token.",
    "Microsoft.Extensions.Http":
        "Quản lý vòng đời HttpClient khi máy chủ gọi sang dịch vụ học máy.",
    "Microsoft.Extensions.Configuration.Binder":
        "Ánh xạ biến môi trường và tệp cấu hình vào lớp tùy chọn có kiểu, "
        "thay cho việc đọc chuỗi rời rạc ở nhiều nơi.",
    "Microsoft.Extensions.Hosting.Abstractions":
        "Các giao diện vòng đời ứng dụng mà tầng nghiệp vụ cần, tách khỏi "
        "phần hiện thực để giữ đúng chiều phụ thuộc.",
    "Microsoft.Extensions.Logging.Abstractions":
        "Giao diện ghi nhật ký. Đây là phụ thuộc ngoài duy nhất mà "
        "Api.Application được phép tham chiếu.",
}

MO_DAU_MOBILE = (
    "Ứng dụng di động viết bằng Dart trên nền Flutter, biên dịch ra mã máy "
    "cho Android. Cùng một thư mục mã nguồn còn sinh ra trang quản trị chạy "
    "trên trình duyệt qua một điểm vào thứ hai, nên phần gọi API và các mô "
    "hình dữ liệu không phải viết hai lần."
)

MO_TA_MOBILE = {
    "http":
        "Thư viện gọi HTTP, là lớp duy nhất trong ứng dụng biết tới mạng. "
        "Mọi lời gọi API đều đi qua đây.",
    "google_sign_in":
        "Luồng đăng nhập bằng tài khoản Google trên Android, trả về ID token "
        "để máy chủ kiểm tra.",
    "flutter_secure_storage":
        "Lưu refresh token vào kho có mã hóa của hệ điều hành "
        "(EncryptedSharedPreferences trên Android), nhờ đó người dùng không "
        "phải đăng nhập lại sau mỗi lần tắt ứng dụng.",
    "cupertino_icons":
        "Bộ biểu tượng dùng cho những thành phần giao diện theo phong cách "
        "iOS.",
}

MO_DAU_ML = (
    "Dịch vụ học máy viết bằng Python, phục vụ hai việc: huấn luyện mô hình "
    "từ dữ liệu tương tác đã thu thập, và trả về điểm dự đoán cho máy chủ "
    "nghiệp vụ khi cần xếp hạng món ăn. Dịch vụ này đóng với bên ngoài — chỉ "
    "máy chủ nghiệp vụ gọi được, bằng ID token."
)

MO_TA_ML = {
    "fastapi":
        "Khung xây dựng API, sinh sẵn lược đồ OpenAPI và kiểm tra kiểu dữ "
        "liệu đầu vào ngay tại biên.",
    "uvicorn":
        "Máy chủ ASGI chạy ứng dụng FastAPI.",
    "pydantic":
        "Khai báo và kiểm tra kiểu cho dữ liệu vào ra, dùng chung với "
        "FastAPI.",
    "scikit-learn":
        "Thư viện học máy: hồi quy logistic, rừng ngẫu nhiên và máy tăng "
        "cường gradient — ba thuật toán được so sánh trong Chương 2.",
    "numpy":
        "Tính toán trên mảng số, nền của scikit-learn và của các phép tính "
        "đặc trưng.",
    "joblib":
        "Lưu và nạp mô hình đã huấn luyện dưới dạng tệp nhị phân, để dịch vụ "
        "không phải huấn luyện lại mỗi lần khởi động.",
    "PyMySQL":
        "Kết nối MySQL cho các kịch bản chuẩn bị dữ liệu và huấn luyện.",
}


# ── 3.1.4 Triển khai và kiểm thử tự động ────────────────────────────────

MO_DAU_HA_TANG = (
    "Hệ thống chạy trên Google Cloud. Mỗi khối là một dịch vụ Cloud Run "
    "riêng, cơ sở dữ liệu đặt trên Cloud SQL, và việc đưa mã nguồn lên máy "
    "chủ được tự động hóa để không phụ thuộc vào một chuỗi lệnh gõ tay."
)

HA_TANG = [
    ("Cloud Run",
     "Nền chạy không máy chủ cho ba dịch vụ: datn-api (máy chủ nghiệp vụ), "
     "datn-ml (dịch vụ học máy, đóng với bên ngoài) và datn-admin (trang "
     "quản trị dạng tĩnh). Mỗi lần triển khai sinh ra một revision mới, nên "
     "quay lui chỉ là chuyển lưu lượng về revision cũ."),
    ("Cloud SQL for MySQL 8",
     "Cơ sở dữ liệu nutrition_rec. Máy chủ nghiệp vụ nối qua socket nội bộ "
     "chứ không qua địa chỉ công khai."),
    ("Artifact Registry",
     "Kho ảnh Docker. Mỗi ảnh mang hai nhãn: latest để lệnh triển khai gọi "
     "tên, và mã lần dựng để một bản cũ vẫn còn tên mà gọi khi cần quay lui."),
    ("Cloud Build",
     "Dựng ảnh và triển khai. Một trigger theo dõi nhánh main; nó chỉ chạy "
     "khi thay đổi chạm vào mã máy chủ, nên một lần sửa giao diện di động "
     "không làm dựng lại ảnh một cách vô ích."),
    ("GitHub Actions",
     # Nguồn: các job trong .github/workflows/test.yml.
     "Chạy toàn bộ kiểm thử trên mỗi pull request. Năm phần việc chạy song "
     "song: máy chủ, ứng dụng di động, quy tắc dựng thực đơn, trang quản "
     "trị, và đối chiếu tài liệu thiết kế với lược đồ cơ sở dữ liệu."),
]

QUY_TRINH_TRIEN_KHAI = (
    "Thứ tự ba bước khi nhánh main thay đổi là có chủ ý. Bước thứ nhất dựng "
    "ảnh và tạo revision mới nhưng chưa cho nhận lưu lượng. Bước thứ hai gọi "
    "đường dẫn /health của chính revision vừa tạo: đường dẫn này thực hiện "
    "một truy vấn thật xuống cơ sở dữ liệu, nên nó phân biệt được “tiến "
    "trình đã khởi động” với “hệ thống dùng được”. Chỉ khi nhận mã 200 thì "
    "bước thứ ba mới chuyển toàn bộ lưu lượng sang. Nếu bước thứ hai thất "
    "bại, quá trình dừng lại và revision đang phục vụ giữ nguyên — người "
    "dùng không gặp bản hỏng."
)

KIEM_THU = (
    "Bộ kiểm thử tự động gồm 443 trường hợp cho máy chủ nghiệp vụ và 387 "
    "trường hợp cho ứng dụng di động, chạy hết trong khoảng chín mươi giây "
    "nhờ năm phần việc chạy song song. Ngoài ra còn một phép đối chiếu dựng "
    "lược đồ cơ sở dữ liệu từ tệp schema.sql lên một máy chủ MySQL trống rồi "
    "so với bốn tài liệu thiết kế — nó bắt được trường hợp tài liệu và lược "
    "đồ nói hai điều khác nhau, vốn là lỗi không lộ ra khi đọc riêng từng "
    "tệp."
)


# ── 3.2 Cơ sở dữ liệu đã cài đặt ────────────────────────────────────────

CSDL = (
    "Cơ sở dữ liệu nutrition_rec cài trên MySQL 8, gồm 25 bảng chia theo ba "
    "tầng phụ thuộc đã trình bày ở Chương 2. Bộ ký tự dùng utf8mb4 với thứ "
    "tự so sánh utf8mb4_unicode_ci để lưu đúng tiếng Việt có dấu, kể cả ở "
    "tên món ăn và tên nguyên liệu."
)

CSDL_GHI_CHU = (
    "Toàn bộ lược đồ sinh từ một tệp duy nhất là db/schema.sql; các thay đổi "
    "sau đó nằm trong db/migrations/applied theo thứ tự đánh số. Nhờ vậy một "
    "máy mới chỉ cần chạy lại tệp lược đồ rồi áp lần lượt các tệp chuyển đổi "
    "là có cấu trúc giống hệt máy chủ đang chạy."
)


# ── 3.3 Giao diện chương trình ──────────────────────────────────────────

MO_DAU_33 = (
    "Phần này trình bày các màn hình chính sau khi cài đặt. Ứng dụng di động "
    "và trang quản trị tách riêng: người dùng cuối không bao giờ thấy màn "
    "quản trị, còn quản trị viên không có dữ liệu cá nhân nào của người dùng "
    "trên màn hình của mình."
)

# Mỗi mục một hình. `anh` là tên tệp trong BAOCAO/png/giaodien, hoặc None
# khi màn hình đó chưa chụp — chỗ nào chưa có thì build sinh một đoạn
# [Chèn ảnh: …] để thấy ngay là còn thiếu, thay vì lặng lẽ bỏ qua mục.
#
# `rong` là bề ngang khi chèn, tính bằng xentimét. Vùng chữ của trang A4
# trong biểu mẫu rộng 16 cm; ảnh chụp điện thoại tỉ lệ 9:20 nên một ảnh
# đơn chỉ lấy 7 cm, còn lại dồn cho ảnh ghép nhiều màn.
#
# Hai mươi ảnh chụp từ máy Android được gom lại còn chín hình: những màn
# thuộc cùng một việc đứng chung một hình, vì tách ra thì người đọc phải
# tự ghép lại trong đầu — tám bước khảo sát là tám ảnh nhưng chỉ là MỘT
# luồng, và một hình cho cả tám nói điều đó rõ hơn tám hình rời.
MAN_HINH = [
    ("Giao diện tạo tài khoản và đăng nhập",
     "Tạo tài khoản và đăng nhập, cùng lối đăng nhập bằng tài khoản Google",
     "tai_khoan", 12.0),
    ("Giao diện khảo sát hồ sơ sức khỏe",
     "Tám bước khảo sát: giới tính, năm sinh, chiều cao, cân nặng, mục tiêu, "
     "mức vận động, bệnh lý và kiêng kỵ",
     "khao_sat_ho_so", 16.0),
    ("Giao diện tính hạn mức năng lượng",
     "Ước tính năng lượng tiêu hao cả ngày theo công thức Mifflin-St Jeor và "
     "hạn mức rút ra từ đó",
     "han_muc", 12.0),
    ("Giao diện khảo sát khẩu vị",
     "Ba mươi lượt vuốt để hệ thống nhận ra gu ăn, và bản tóm tắt sau khi "
     "vuốt xong",
     "khao_sat_khau_vi", 15.0),
    ("Giao diện thực đơn trong ngày",
     "Thực đơn hôm nay, chia theo bữa, kèm năng lượng đã dùng so với hạn mức",
     "thuc_don", 7.0),
    ("Giao diện chi tiết món ăn",
     "Thành phần dinh dưỡng một suất và công tắc loại món khỏi gợi ý sau này",
     "chi_tiet_mon", 7.0),
    ("Giao diện nhật ký ăn uống",
     "Nhật ký theo ngày: món đã ăn, món còn lại và thao tác chấm sao",
     "nhat_ky", 7.0),
    ("Giao diện hồ sơ cá nhân",
     "Những câu trả lời khảo sát đang có hiệu lực, món đã lưu và món đã chặn",
     "ho_so", 7.0),
    ("Giao diện tiến trình",
     "Chỉ số thể trạng, chuyển hóa cơ bản, diễn biến cân nặng và năng lượng "
     "đã ăn",
     "tien_trinh", 7.0),
]


def kiem_mo_ta() -> list[str]:
    """Gói nào có trong tệp khai báo mà chưa có mô tả, và ngược lại."""
    loi = []
    for ten, that, mo_ta in (
        ("backend", goi_backend(), MO_TA_BACKEND),
        ("mobile", goi_mobile(), MO_TA_MOBILE),
        ("ml", goi_ml(), MO_TA_ML),
    ):
        for k in sorted(set(that) - set(mo_ta)):
            loi.append(f"{ten}: gói {k!r} chưa có mô tả trong chapter3_data.py")
        for k in sorted(set(mo_ta) - set(that)):
            loi.append(f"{ten}: mô tả {k!r} nhưng gói đã rời khỏi dự án")
    return loi


def main() -> int:
    import sys, io
    sys.stdout = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8")
    for ten, goi in (("BACKEND", goi_backend()),
                     ("MOBILE", goi_mobile()),
                     ("ML", goi_ml())):
        print(f"── {ten} ({len(goi)} gói)")
        for k, v in sorted(goi.items()):
            print(f"   {k:<52} {v}")
    loi = kiem_mo_ta()
    print("\n── Soát mô tả:", "khớp" if not loi else f"{len(loi)} vấn đề")
    for x in loi:
        print("   -", x)
    return 1 if loi else 0


if __name__ == "__main__":
    raise SystemExit(main())
