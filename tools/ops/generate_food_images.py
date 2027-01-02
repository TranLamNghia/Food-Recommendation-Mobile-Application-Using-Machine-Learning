"""Sinh ảnh minh họa cho món ăn, đẩy lên Cloudinary, ghi địa chỉ về CSDL.

Ba chặng cho mỗi món:

    Vertex AI  ──►  Cloudinary  ──►  foods.image_url
    (sinh ảnh)      (cất tệp)       (chỉ giữ địa chỉ)

Backend không tham gia. Nó chỉ đọc `image_url` và trả ra, nên đổi khóa
Cloudinary hay đổi cả nhà cung cấp đều không phải deploy lại.

CHẠY LẠI ĐƯỢC. Mỗi lần chỉ lấy những món `image_url IS NULL`, nên dừng
giữa chừng — hết mạng, Ctrl-C, máy sập — rồi chạy tiếp là nó đi tiếp từ
chỗ dở, không làm lại từ đầu. Đây là lý do nó ghi về CSDL sau TỪNG món
chứ không gom cuối buổi: một lần chạy 771 món mà commit một lượt thì một
cú ngắt là mất sạch tiền đã tiêu.

ẢNH NÀY LÀ ẢNH MINH HỌA, KHÔNG PHẢI ẢNH CHỤP MÓN THẬT. Nó do mô hình vẽ
ra từ tên món. Một tô "Bún bò Huế" ở đây trông hợp lý, nhưng không phải
tô bún bò nào có thật trên đời, và các nguyên liệu nhìn thấy trong ảnh
KHÔNG phải căn cứ dinh dưỡng — con số dinh dưỡng nằm ở bảng
`food_nutrition`, lấy từ nguồn khác. Giao diện phải nói rõ điều đó ở chỗ
người dùng nhìn thấy ảnh.

Ví dụ:

    # xem lời nhắc sẽ gửi, không gọi gì, không tốn gì
    python tools/ops/generate_food_images.py --dry-run --limit 10

    # sinh lại thử một món ra đĩa để duyệt, không đụng CSDL hay Cloudinary
    python tools/ops/generate_food_images.py --preview mau --name "Na"

    # làm thật 5 món đầu, để xem ảnh ra có ưng không
    python tools/ops/generate_food_images.py --limit 5

    # làm hết phần còn lại trên CSDL cloud
    python tools/ops/generate_food_images.py --all --cloud
"""

from __future__ import annotations

import argparse
import base64
import hashlib
import json
import os
import re
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

sys.path.insert(0, os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))))

from tools._env import load_env  # noqa: E402

# Mô hình. gemini-2.5-flash-image thắng bản lite trong lần thử tay:
# cùng lời nhắc, bản lite tự thêm khăn ăn và đĩa lót, bản này thì không —
# và với một danh mục 771 món thì ĐỒNG ĐỀU quan trọng hơn đẹp.
MODEL = "gemini-2.5-flash-image"
TOKENS_PER_IMAGE = 1290          # đo được, để ước tính tiền trước khi chạy
USD_PER_1M_TOKENS = 30.0

PROJECT = "datn-nutrition-machinelearning"

# Khung vuông: thẻ món trong app là hình vuông, nên sinh thẳng 1:1 còn hơn
# để Cloudinary cắt — cắt giữa một tấm 16:9 thường mất mép tô.
ASPECT = "1:1"

# Bề ngang khi phục vụ. Thẻ món rộng nhất khoảng 300 pt trên màn 3x, nên
# 600 px là đủ, và nó cắt băng thông đi hơn mười lần so với ảnh gốc.
DELIVER = "f_auto,q_auto,w_600"


# Gia vị tan vào món, không nhìn thấy được. Kể ra thì mô hình bày chúng thành
# đống riêng quanh đĩa.
UNSEEN = {"muối", "đường", "đường cát", "nước", "nước mắm", "hạt nêm", "bột ngọt"}

# Những món mà chỉ tên thôi thì mô hình vẽ sai. Câu tả bằng tiếng Anh, chỉ nói
# hình dáng — không nói lại nguyên liệu.
VISUAL_HINTS = {
    "Bánh mì xíu mại": "A crusty Vietnamese baguette served next to a small "
        "bowl of pork meatballs in tomato sauce; the bread must be clearly visible.",
    "Bánh tiêu": "Two solid-surfaced, completely closed, puffy round discs of "
        "golden fried dough covered in sesame seeds, like inflated pita bread. One "
        "is torn in half to show the empty hollow pocket inside.",
    "Bánh cốm": "Small square soft green young-rice cakes with a yellow mung bean "
        "filling, one cut open.",
    "Canh mướp nấu nấm rơm": "Mướp is luffa (sponge gourd), fully peeled: soft "
        "pale off-white to light green half-moon chunks, spongy and slightly "
        "translucent, with no dark green rind, with straw mushrooms in clear broth.",
    "Cháo gà": "Cháo is rice porridge: a thick, smooth, soupy congee where the rice "
        "grains have broken down, with shredded chicken on top, served in a bowl. Not steamed rice.",
    "Na": "Sugar apple (sweetsop): one whole green fruit with knobbly segmented "
        "skin and one split open showing creamy white segments with black seeds.",
    "Bánh bao chiên":
        "Whole round white wheat buns deep-fried until golden and crisp outside, one split open showing pork and egg filling. Not a baked bread.",
    "Bánh bò":
        "Small soft spongy steamed rice cakes, white, shiny and chewy, one torn to show the honeycomb holes inside.",
    "Bánh canh bột xắt":
        "A soup bowl of short thick white hand-cut rice noodles in clear light broth with chopped duck pieces on the bone.",
    "Bánh canh tôm":
        "A bowl of thick round white-translucent noodles in creamy orange broth with whole shrimp. No coconut pieces.",
    "Bánh chuối hấp":
        "Squares of soft translucent steamed banana cake with banana slices set inside the dough, drizzled with white coconut sauce.",
    "Bánh giò":
        "A pointed pyramid-shaped soft white rice-flour dumpling on an opened banana leaf, cut to show the minced pork filling inside.",
    "Bánh khọt":
        "Several small round crispy cup-shaped pancakes, golden edges, each topped with a shrimp and chopped scallion. No coconut pieces.",
    "Bánh ram ít":
        "Small white sticky rice dumplings topped with shrimp, each sitting on a small round golden crispy fried rice base. No coconut pieces.",
    "Bánh tôm Hồ Tây":
        "Crispy golden fritters of shredded sweet potato batter with whole shrimp fried on top, joined in one piece.",
    "Bánh xu xê":
        "Small translucent golden-yellow chewy square cakes with a visible mung bean filling inside.",
    "Bánh đậu xanh":
        "Several small pale-yellow rectangular blocks of compressed mung bean powder sweet, crumbly fine texture.",
    "Bún kèn":
        "Rice vermicelli with a thick yellow curried fish and coconut sauce and shredded green papaya. No coconut pieces.",
    "Bún mắm":
        "A bowl of rice vermicelli in brown fermented fish broth with cooked white fish pieces, shrimp, squid and eggplant. Everything fully cooked.",
    "Bún mắm nêm":
        "A dry rice vermicelli bowl with sliced boiled pork, fresh herbs and a little light-brown anchovy sauce on top. No broth.",
    "Bắp cải luộc":
        "Plain boiled cabbage: soft pale green cabbage wedges and leaves. Not rolled, not stuffed.",
    "Cháo canh":
        "A bowl of soup with short straight thick wheat-or-rice noodle strips in clear broth with pork and shrimp. No ring shapes.",
    "Cháo thịt bằm":
        "Cháo is rice porridge: a thick smooth soupy congee with broken grains, topped with minced pork, served in a bowl. Not steamed rice.",
    "Chè cốm":
        "A glass bowl of clear thick sweet pudding with many small flat green young-rice flakes suspended in it. No green strands.",
    "Chả quế":
        "Slices of cooked Vietnamese cinnamon pork sausage: smooth uniform pale pinkish-beige inside with a roasted brown crust on the edge.",
    "Cá hú kho":
        "Cross-cut catfish steaks braised in dark caramel sauce in a bowl.",
    "Cơm gạo tẻ với đậu rồng luộc":
        "Steamed white rice with boiled winged beans: pods with four frilly ridged wings, cut to show a star-like cross section.",
    "Củ ấu luộc":
        "Boiled water caltrops: dark black-brown hard shells with two curved pointed horns, shaped like a bull's head; one cut open showing white flesh.",
    "Giò bò":
        "Slices of Vietnamese beef sausage: firm smooth uniform pinkish-brown paste with a few black peppercorns. No jelly.",
    "Há cảo":
        "Cantonese har gow: round shrimp dumplings with thin translucent white skin and fine pleats, pink shrimp visible through. Not gyoza, not fried.",
    "Hồng":
        "Fresh persimmon fruit: whole orange fruits with a four-leaf green calyx, and fresh cut wedges.",
    "Hồng xiêm":
        "Sapodilla fruit: oval fruits with rough light-brown skin, one halved showing light brown-orange flesh and flat shiny black seeds.",
    "Kem dừa":
        "Scoops of white coconut ice cream in half a coconut shell with a few roasted peanuts.",
    "Lựu":
        "Fresh pomegranate: one whole red fruit and one broken open showing many jewel-like red seeds.",
    "Mãng cầu xiêm":
        "Soursop fruit: a large dark green heart-shaped fruit with soft curved spines, and a cut half with white fibrous pulp and black seeds.",
    "Nho":
        "A bunch of fresh dark purple table grapes on the stem, glossy skin.",
    "Nước ép cam cà rốt":
        "Only one glass of smooth orange juice.",
    "Nước ép cà rốt":
        "Only one glass of smooth bright orange carrot juice.",
    "Xôi xéo":
        "Yellow turmeric sticky rice topped with thin shavings of pale yellow mung bean paste and fried shallots. Nothing green.",
    "Ốc hương hấp sả":
        "Babylonia areolata sea snails: small elongated cream-white spiral shells with rows of brown square spots, steamed with lemongrass stalks.",
    "Bánh rán":
        "Vietnamese fried glutinous rice balls: several perfectly spherical golden balls fully covered in sesame seeds, one cut open showing a yellow mung bean filling. No hole or dimple.",
    "Bánh xu xê":
        "Banh phu the: small square cakes of clear glassy pale-yellow tapioca jelly, you can see through to a round yellow mung bean centre, a few black sesame seeds, each sitting on a small square of green leaf. No banana.",
    "Bún mắm":
        "A bowl of rice vermicelli in murky brown broth topped with white cooked fish fillet, cooked orange shrimp, squid rings, roast pork and purple eggplant. Nothing raw, nothing pink.",
    "Chè cốm":
        "A glass bowl of smooth thick translucent pale-green sweet pudding dotted with tiny young-rice grains. No leaves, no jelly pieces, no beans.",
    "Gỏi gà măng cụt":
        "Shredded chicken salad with many bright white mangosteen segments, juicy white cloves arranged like small garlic-shaped wedges, with herbs and shallot.",
    "Há cảo":
        "Dim sum har gow: several plump half-moon steamed dumplings whose wrapper is glossy and translucent like glass, pink shrimp clearly showing through, many tiny pleats on one side, served in a bamboo steamer. Never an opaque wheat wrapper.",
    "Lựu":
        "Only fresh pomegranate fruit on one plate: one whole red fruit and one half showing red seeds. No bowl, no dessert, no milk.",
}


def ingredients(description: str | None) -> list[str]:
    """Rút tên nguyên liệu ra khỏi công thức, bỏ hết số gam.

    `foods.description` có dạng `Công thức: bột gạo 48g + cà chua 34g + …`.
    Đưa nguyên cả chuỗi đó cho mô hình ảnh là đưa nhiễu: nó không vẽ được
    "48g", nhưng con số vẫn kéo sự chú ý và đôi khi làm nó bày nguyên liệu
    ra riêng như ảnh dạy nấu ăn thay vì vẽ món đã hoàn thành.

    Cắt ở sáu nguyên liệu đầu. Công thức xếp theo khối lượng giảm dần, nên
    sáu cái đầu là những thứ thật sự nhìn thấy trong tô; phần đuôi thường
    là muối, hành, gia vị — không hiện lên ảnh, mà kể ra thì mô hình lại
    cố vẽ chúng.
    """
    if not description:
        return []
    text = description.strip()
    for prefix in ("Công thức:", "Cong thuc:"):
        if text.startswith(prefix):
            text = text[len(prefix):]
    # Sau dấu chấm đầu tiên là ghi chú cho người đọc ("đã bỏ vỏ và hạt", "phải
    # gắn nhãn dị nguyên"). Để lọt vào lời nhắc thì mô hình vẽ chữ lên ảnh.
    text = re.split(r"\.\s", text, maxsplit=1)[0]
    # Cùi dừa ghi thay cho nước cốt, đừng vẽ thành miếng dừa.
    text = text.replace("cùi dừa (quy từ nước cốt dừa)", "nước cốt dừa")
    out: list[str] = []
    for chunk in text.split("+"):
        name = re.sub(r"[\d.,]+\s*(g|ml|kg|l)\b", "", chunk, flags=re.I)
        name = re.sub(r"\([^)]*\)", "", name).strip(" .,;")
        if name and not name.isdigit() and name.lower() not in UNSEEN:
            out.append(name)
    return out[:6]


def container(dish_role: str) -> str:
    """Món này được bày trong cái gì."""
    if dish_role == "drink":
        return ("in a clear glass on a plain light-grey surface, presented "
                "like a cafe menu photograph")
    if dish_role == "soup":
        return "in a plain white bowl, centred on a plain light-grey surface"
    if dish_role == "dessert":
        return "on a small plain white plate, centred on a plain light-grey surface"
    return "on a plain white plate, centred on a plain light-grey surface"


def build_prompt(name: str, dish_role: str, description: str | None) -> str:
    """Lời nhắc cho một món.

    Giữ nguyên tên tiếng Việt. Mô hình nhận ra "Bún bò Huế" sát hơn nhiều
    so với bản dịch "Hue beef noodle soup", vì tên riêng của món là thứ nó
    học được từ ảnh có chú thích, còn bản dịch thì chung chung.

    Câu "no props" đứng riêng, và nó có lý do: lần thử đầu không có câu đó
    thì mô hình tự rắc thêm khăn ăn, đũa và đĩa lót vào khung. Mỗi tấm một
    kiểu bày thì cả danh mục trông như chắp vá.
    """
    hint = VISUAL_HINTS.get(name, "")
    hint = f" {hint}" if hint else ""
    recipe = ""
    items = ingredients(description)
    if items and [x.lower() for x in items] != [name.lower()]:
        recipe = (" It is made with: " + ", ".join(items) + "."
                  " Show them cooked together as the finished dish, never laid"
                  " out separately as raw ingredients.")

    return (
        f"Overhead flat-lay photograph of one single serving of the "
        f"Vietnamese dish \"{name}\", {container(dish_role)}."
        f"{hint}{recipe}"
        " Soft even daylight, realistic food photography, sharp focus."
        " No hands, no people. Absolutely no writing of any kind in the image:"
        " no text, no captions, no logos, no labels, no signs."
        " No props: no napkins, no cutlery, no chopsticks, no coasters,"
        " no side plates, no decorations around the dish."
        " Plain uncluttered background."
    )


def access_token() -> str:
    out = subprocess.run(
        ["gcloud", "auth", "print-access-token"],
        capture_output=True, text=True, shell=True, check=False)
    token = out.stdout.strip()
    if not token:
        raise SystemExit(
            "Không lấy được access token. Chạy: gcloud auth login")
    return token


class Token:
    """A gcloud access token that renews itself.

    A gcloud token lives about an hour. This job runs for eleven, and the
    first version read the token once before the loop and used it for the
    whole run: 67 dishes succeeded, then **620 failed in a row** with
    `401 Request had invalid authentication credentials`. One hour of work,
    ten hours of a loop politely retrying with a dead credential.

    The errors even looked plausible. 401 is not 429, so the backoff did
    not slow down, and every line of the log said the same thing in a
    language that reads like a configuration problem rather than a clock.

    Renewed at 45 minutes, which leaves a quarter of an hour of slack
    against a dish that takes a minute — and forced again whenever a call
    comes back 401, because the hour is a guess and the 401 is a fact.
    """

    #: Shorter than the hour gcloud gives, by enough to cover one slow dish.
    LIFETIME_S = 45 * 60

    def __init__(self) -> None:
        self._value = ""
        self._born = 0.0

    def get(self, *, force: bool = False) -> str:
        age = time.time() - self._born
        if force or not self._value or age > self.LIFETIME_S:
            self._value = access_token()
            self._born = time.time()
        return self._value


def generate(prompt: str, token: str, timeout: int = 180) -> bytes:
    """Gọi Vertex AI, trả về byte ảnh PNG."""
    url = (f"https://aiplatform.googleapis.com/v1/projects/{PROJECT}"
           f"/locations/global/publishers/google/models/{MODEL}:generateContent")
    body = json.dumps({
        "contents": [{"role": "user", "parts": [{"text": prompt}]}],
        "generationConfig": {
            "responseModalities": ["IMAGE"],
            "imageConfig": {"aspectRatio": ASPECT},
        },
    }).encode()
    req = urllib.request.Request(url, data=body, method="POST", headers={
        "Authorization": f"Bearer {token}",
        "Content-Type": "application/json",
        "x-goog-user-project": PROJECT,
    })
    with urllib.request.urlopen(req, timeout=timeout) as r:
        payload = json.load(r)

    candidates = payload.get("candidates") or []
    if not candidates:
        # Bộ lọc an toàn chặn thì không có candidate nào, và lý do nằm ở
        # promptFeedback. Món ăn hiếm khi bị chặn, nhưng khi bị thì phải
        # đọc được lý do chứ không phải một KeyError.
        raise RuntimeError(
            f"không có ảnh trả về: {json.dumps(payload)[:300]}")

    for part in candidates[0].get("content", {}).get("parts", []):
        if "inlineData" in part:
            return base64.b64decode(part["inlineData"]["data"])
    raise RuntimeError(f"phản hồi không có ảnh: {json.dumps(payload)[:300]}")


class QuotaBlocked(RuntimeError):
    """Vertex AI trả 429 — gọi quá nhanh, không phải gọi sai."""


def generate_with_backoff(prompt: str, token: Token, retries: int) -> bytes:
    """Gọi `generate`, lùi dần rồi thử lại khi bị chặn hạn mức.

    Hạn mức ở đây tính theo PHÚT, không theo ngày: lần chạy đầu 768 món
    hỏng 759 cái, nhưng vẫn lác đác thành công tới tận món thứ 631 — tức
    cửa mở lại liên tục, chỉ là công cụ nã nhanh hơn tốc độ nó mở.

    Nên 429 không phải lỗi để ghi ra rồi bỏ qua. Bỏ qua là ném đi đúng
    những món lẽ ra chỉ cần đợi vài giây. Lùi dần 15s, 30s, 60s… tới tối
    đa 4 phút; mỗi lần thành công thì nhịp lại tự thả ra.
    """
    wait = 15.0
    for attempt in range(retries + 1):
        try:
            return generate(prompt, token.get())
        except urllib.error.HTTPError as exc:
            # 401 is a stale token, not a refusal. Renew and go straight
            # back — no backoff, because nothing is overloaded.
            if exc.code == 401 and attempt < retries:
                token.get(force=True)
                continue
            if exc.code != 429 or attempt == retries:
                raise
            time.sleep(wait)
            wait = min(wait * 2, 240.0)
    raise QuotaBlocked("hết lượt thử lại")


def upload(image: bytes, public_id: str, cfg: dict[str, str],
           timeout: int = 120) -> str:
    """Đẩy một ảnh lên Cloudinary, trả về địa chỉ ĐÃ kèm tham số tối ưu."""
    stamp = str(int(time.time()))
    folder = "datn/foods"

    # Chữ ký: các tham số có ký, sắp theo abc, nối bằng &, rồi nối thẳng
    # api_secret vào đuôi và băm SHA-1. `file`, `api_key`, `resource_type`
    # KHÔNG tham gia ký — Cloudinary quy định vậy, và ký thừa thì hỏng.
    signed = f"folder={folder}&public_id={public_id}&timestamp={stamp}"
    signature = hashlib.sha1(
        (signed + cfg["secret"]).encode("utf-8")).hexdigest()

    form = urllib.parse.urlencode({
        "file": "data:image/png;base64," + base64.b64encode(image).decode(),
        "public_id": public_id,
        "folder": folder,
        "timestamp": stamp,
        "api_key": cfg["key"],
        "signature": signature,
    }).encode()

    url = f"https://api.cloudinary.com/v1_1/{cfg['name']}/image/upload"
    req = urllib.request.Request(url, data=form, method="POST", headers={
        "Content-Type": "application/x-www-form-urlencoded"})
    with urllib.request.urlopen(req, timeout=timeout) as r:
        res = json.load(r)

    # Dựng lại địa chỉ có tham số phục vụ, thay vì dùng thẳng secure_url.
    # secure_url trỏ ảnh GỐC — khoảng 1,2 MB một tấm. Nhân 771 món nhân mỗi
    # lượt mở app thì băng thông miễn phí bay trong vài ngày.
    return (f"https://res.cloudinary.com/{cfg['name']}/image/upload/"
            f"{DELIVER}/v{res['version']}/{res['public_id']}.{res['format']}")


def connect(use_cloud: bool):
    import pymysql
    if use_cloud:
        out = subprocess.run(
            ["gcloud", "secrets", "versions", "access", "latest",
             "--secret=app-db-password"],
            capture_output=True, text=True, shell=True, check=False)
        password = out.stdout.strip()
        if not password:
            raise SystemExit("Không đọc được bí mật app-db-password.")
        return pymysql.connect(
            host="35.198.214.125", port=3306, user="datn_app",
            password=password, database="nutrition_rec", charset="utf8mb4")
    return pymysql.connect(
        host=os.environ.get("MYSQL_HOST", "127.0.0.1"),
        port=int(os.environ.get("MYSQL_PORT", "3306")),
        user=os.environ.get("MYSQL_USER", "root"),
        password=os.environ.get("MYSQL_PASSWORD", ""),
        database=os.environ.get("MYSQL_DATABASE", "nutrition_rec"),
        charset="utf8mb4")


def preview(conn, args) -> int:
    """Sinh ảnh mẫu ra đĩa. Chỉ đọc CSDL."""
    marks = ",".join(["%s"] * len(args.name))
    with conn.cursor() as cur:
        cur.execute(
            f"""SELECT name, dish_role, description FROM foods
                WHERE owner_id IS NULL AND name IN ({marks})""", args.name)
        rows = cur.fetchall()
    conn.close()
    missing = set(args.name) - {r[0] for r in rows}
    if missing:
        raise SystemExit(f"Không có món: {', '.join(sorted(missing))}")

    os.makedirs(args.preview, exist_ok=True)
    token = Token()
    for i, (name, role, description) in enumerate(rows, 1):
        prompt = build_prompt(name, role, description)
        if args.dry_run:
            print(f"{i:4}. {name}\n      {prompt}\n")
            continue
        image = generate_with_backoff(prompt, token, args.retries)
        with open(os.path.join(args.preview, f"{name}.png"), "wb") as out:
            out.write(image)
        print(f"{i:4}/{len(rows)}  OK   {name}", flush=True)
        if i < len(rows):
            time.sleep(args.sleep)
    return 0


def main() -> int:
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--limit", type=int, default=5,
                    help="số món làm trong lần chạy này (mặc định 5)")
    ap.add_argument("--all", action="store_true",
                    help="làm hết mọi món chưa có ảnh")
    ap.add_argument("--cloud", action="store_true",
                    help="ghi vào Cloud SQL thay vì CSDL trên máy")
    ap.add_argument("--dry-run", action="store_true",
                    help="chỉ in lời nhắc, không gọi gì, không tốn gì")
    ap.add_argument("--yes", action="store_true",
                    help="không hỏi lại trước khi tiêu tiền")
    ap.add_argument("--sleep", type=float, default=4.0,
                    help="giây nghỉ giữa hai món (mặc định 4)")
    ap.add_argument("--retries", type=int, default=6,
                    help="số lần thử lại khi bị chặn hạn mức (mặc định 6)")
    ap.add_argument("--preview", metavar="DIR",
                    help="lưu ảnh ra thư mục để duyệt, không đẩy Cloudinary, "
                         "không ghi CSDL")
    ap.add_argument("--name", action="append", default=[],
                    help="tên món cần xem thử (dùng với --preview, lặp lại được)")
    args = ap.parse_args()
    if args.name and not args.preview:
        ap.error("--name chỉ dùng với --preview")
    if args.preview and not args.name:
        ap.error("--preview cần ít nhất một --name")

    sys.stdout.reconfigure(encoding="utf-8", errors="replace")
    load_env()

    cfg = {
        "name": os.environ.get("CLOUDINARY_CLOUD_NAME", ""),
        "key": os.environ.get("CLOUDINARY_API_KEY", ""),
        "secret": os.environ.get("CLOUDINARY_API_SECRET", ""),
    }
    if not args.dry_run and not args.preview and not all(cfg.values()):
        raise SystemExit(
            "Thiếu CLOUDINARY_* trong .env — xem .env.example.")

    conn = connect(args.cloud)
    if args.preview:
        return preview(conn, args)
    where = "f.image_url IS NULL AND f.owner_id IS NULL AND f.is_active = 1"
    with conn.cursor() as cur:
        cur.execute(f"SELECT COUNT(*) FROM foods f WHERE {where}")
        remaining = cur.fetchone()[0]

        limit = remaining if args.all else min(args.limit, remaining)
        cur.execute(
            f"""SELECT f.id, f.name, f.dish_role, f.description
                FROM foods f WHERE {where}
                ORDER BY f.name LIMIT %s""", (limit,))
        rows = cur.fetchall()

    where_db = "Cloud SQL" if args.cloud else "CSDL trên máy"
    cost = limit * TOKENS_PER_IMAGE * USD_PER_1M_TOKENS / 1_000_000
    print(f"Còn {remaining} món chưa có ảnh. Lần này làm {limit}.")
    print(f"Ghi vào: {where_db}")
    if not args.dry_run:
        print(f"Ước tính: ~{cost:.2f} USD "
              f"({TOKENS_PER_IMAGE} token/ảnh, trừ vào credit Google Cloud)")
        if limit > 20 and not args.yes:
            answer = input("Chạy tiếp? [y/N] ").strip().lower()
            if answer != "y":
                print("Dừng, chưa tiêu gì.")
                return 0
    print()

    token = Token()
    if not args.dry_run:
        token.get()          # fail now, not after the first dish
    done = failed = 0

    for i, (food_id, name, role, description) in enumerate(rows, 1):
        prompt = build_prompt(name, role, description)
        if args.dry_run:
            print(f"{i:4}. {name}  [{role}]")
            print(f"      {prompt}\n")
            continue

        started = time.time()
        try:
            image = generate_with_backoff(prompt, token, args.retries)
            url = upload(image, str(food_id), cfg)
            if len(url) > 500:
                raise RuntimeError(f"địa chỉ dài {len(url)} ký tự, cột chỉ 500")

            # Ghi ngay từng món. Gom lại cuối buổi thì một cú Ctrl-C là mất
            # hết tiền đã tiêu cho những món đã sinh xong.
            with conn.cursor() as cur:
                cur.execute("UPDATE foods SET image_url = %s WHERE id = %s",
                            (url, food_id))
            conn.commit()
            done += 1
            print(f"{i:4}/{limit}  OK   {name[:38]:38} "
                  f"{len(image)/1024:5.0f} KB  {time.time()-started:4.1f}s")
        except (urllib.error.HTTPError, urllib.error.URLError,
                RuntimeError, OSError) as exc:
            failed += 1
            detail = exc.read().decode("utf-8", "replace")[:160] if isinstance(
                exc, urllib.error.HTTPError) else str(exc)[:160]
            print(f"{i:4}/{limit}  LỖI  {name[:38]:38} {detail}")

        # Nghỉ giữa hai món, kể cả sau khi lỗi. Sinh một tấm đã mất ~11
        # giây, nên 4 giây nữa chỉ cộng thêm một phần ba thời gian, mà đổi
        # lại là không đâm vào hạn mức ngay từ món thứ năm.
        if i < limit:
            time.sleep(args.sleep)

    conn.close()
    if not args.dry_run:
        print(f"\nXong {done} món, lỗi {failed}.")
        if failed:
            print("Món lỗi vẫn để image_url NULL — chạy lại là nó làm tiếp.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
