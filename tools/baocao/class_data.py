# -*- coding: utf-8 -*-
"""Nội dung ba biểu đồ lớp; tên lấy đúng theo mã trong backend/.

lớp = (tên, loại, (trái, trên, rộng, cao tối thiểu), [thuộc tính], [phương thức])
quan hệ = (loại, từ, tới, điểm, bội số đầu, bội số cuối)
"""

# ── Biểu đồ 1 ─────────────────────────────────────────────────────────────
# Mỗi quan hệ là một đường riêng, có bội số ở cả hai đầu. Users và Foods nằm
# giữa chiều cao biểu đồ; mỗi đường rời lớp gốc ở một cổng riêng. Lớp càng xa
# thì trục dọc càng gần lớp gốc, nên các đường không cắt nhau.

_KHE = 100       # khoảng giữa hai cột
_TRUC = (28, 41, 54)     # các trục dọc, tính từ cạnh lớp gốc
_CONG = 22       # khoảng cách giữa hai cổng
_XA, _WA = 20, 180
_XB, _WB = _XA + _WA + _KHE, 200
_XC, _WC = _XB + _WB + _KHE, 204
_XD, _WD = _XC + _WC + _KHE, 130


def _cot(x, rong, ds):
    """Xếp các lớp theo cột: (tên, đỉnh, thuộc tính, phương thức, cao nhất)."""
    ra = []
    for t, y, thuoc, pt, cao in ds:
        h = max(cao, 25 + 15 * len(thuoc) + 10 + 15 * len(pt) + 10)
        ra.append((t, "class", (x, y, rong, h), thuoc, pt))
    return ra


_cot_a = _cot(_XA, _WA, [
    ("NutritionTargets", 20, [],
     ["Age()", "Bmi()", "BmiCategory()", "Bmr()", "Tdee()",
      "EnergyTarget()", "Compute()"], 0),
    ("ProfileFigures", 222, [], ["ComputeStep1()", "BuildTargets()"], 0),
    ("UserPreferenceProfiles", 372,
     ["Weights: string", "NSignals: uint", "Stage: string",
      "Alpha: decimal"], [], 0),
    ("BodyLogs", 520, ["LoggedOn: DateOnly", "WeightKg: decimal"], [], 0),
    ("UserConditions", 640, ["ConditionId: uint", "Severity: string"], [], 0),
])
_cot_b = _cot(_XB, _WB, [
    ("HealthProfiles", 150,
     ["Gender: string", "DateOfBirth: DateOnly", "HeightCm: decimal",
      "WeightKg: decimal", "Bmi: decimal?", "ActivityLevel: string",
      "Goal: string", "TdeeKcal: ushort?", "DailyCaloriesTarget: ushort?"],
     [], 0),
    ("Users", 399,
     ["Id: string", "Email: string", "Role: string", "IsActive: bool",
      "GoogleSub: string?"], [], 150),
    ("RefreshTokens", 612,
     ["TokenHash: string", "ExpiresAt: DateTime", "RevokedAt: DateTime?"],
     [], 0),
    ("PasswordResets", 735,
     ["TokenHash: string", "ExpiresAt: DateTime", "UsedAt: DateTime?"],
     [], 0),
])
_cot_c = _cot(_XC, _WC, [
    ("MealPlans", 20,
     ["PlanDate: DateOnly", "TargetCaloriesKcal: ushort",
      "ActualCaloriesKcal: decimal?", "GenerationSource: string"], [], 0),
    ("MealPlanItems", 191,
     ["MealType: string", "PortionMultiplier: decimal",
      "PredictedScore: decimal?", "Status: string",
      "ReplacedByFoodId: string?"], [], 0),
    ("FoodDiary", 331, ["AteOn: DateOnly", "MealType: string",
                        "PortionMultiplier: decimal"], [], 0),
    ("Feedbacks", 441, ["Rating: byte", "Comment: string?"], [], 0),
    ("Interactions", 536, ["Action: string", "SessionId: string"], [], 0),
    ("Recommendations", 631, ["Score: decimal", "Alpha: decimal?",
                              "WasSelected: bool"], [], 0),
    ("UserFoodMarks", 741, ["Kind: string"], [], 0),
])
_cot_d = _cot(_XD, _WD, [
    ("Foods", 399, ["Id: string", "Name: string", "DishRole: string",
                    "IsActive: bool", "OwnerId: string?"], [], 150),
])
_LOP1 = _cot_a + _cot_b + _cot_c + _cot_d
_o1 = {l[0]: l[2] for l in _LOP1}


def _giua(t):
    _x, y, _w, h = _o1[t]
    return round(y + h / 2)


def _toa(goc, ben, con, thang):
    """Đường riêng từ một cạnh của `goc` tới từng lớp trong `con` (từ trên
    xuống). `thang` là lớp có đường thẳng, định vị trí các cổng."""
    x, _y, w, _h = _o1[goc]
    dau, huong = (x + w, 1) if ben == "phai" else (x, -1)
    k0 = con.index(thang)
    ra = {}
    for k, t in enumerate(con):
        xc, _yc, wc, _hc = _o1[t]
        cong, y = _giua(thang) + (k - k0) * _CONG, _giua(t)
        cuoi = xc if (xc > dau) else xc + wc
        if ben == "trai" and xc == x:      # lớp cùng cột, vòng vào cạnh trái
            cuoi = xc
        if k == k0:
            ra[t] = f"{dau}:{y};{cuoi}:{y}"
            continue
        bac = k if k < k0 else len(con) - 1 - k
        truc = dau + huong * _TRUC[bac]
        ra[t] = f"{dau}:{cong};{truc}:{cong};{truc}:{y};{cuoi}:{y}"
    return ra


def _dung(tren, duoi):
    x, y, w, h = _o1[tren]
    g = x + w // 2
    return f"{g}:{y + h};{g}:{_o1[duoi][1]}"


def _nguoc(d):
    return ";".join(reversed(d.split(";")))


_trai = _toa("Users", "trai", ["UserPreferenceProfiles", "BodyLogs",
                               "UserConditions", "PasswordResets"],
             "UserPreferenceProfiles")
_phai = _toa("Users", "phai", ["MealPlans", "FoodDiary", "Feedbacks",
                               "Interactions", "Recommendations",
                               "UserFoodMarks"], "Feedbacks")
_mon = _toa("Foods", "trai", ["MealPlanItems", "FoodDiary", "Feedbacks",
                              "Interactions", "Recommendations",
                              "UserFoodMarks"], "Feedbacks")
_yPF = _giua("ProfileFigures")
_qh1 = (
    [("assoc", "Users", t, d, "1",
      "0..1" if t == "UserPreferenceProfiles" else "0..*")
     for t, d in _trai.items()]
    # Vẽ từ lớp con về Users để bội số nằm phía trên đường, như bên trái.
    + [("assoc", t, "Users", _nguoc(d), "0..*", "1")
       for t, d in _phai.items()]
    + [("assoc", "Foods", t, d, "1", "0..*") for t, d in _mon.items()]
    + [
        ("assoc", "Users", "RefreshTokens", _dung("Users", "RefreshTokens"),
         "1", "0..*"),
        ("assoc", "HealthProfiles", "Users",
         _dung("HealthProfiles", "Users"), "0..1", "1"),
        ("comp", "MealPlans", "MealPlanItems",
         _dung("MealPlans", "MealPlanItems"), "1", "0..*"),
        # ProfileFigures nhận HealthProfiles làm tham số rồi gọi
        # NutritionTargets; HealthProfiles không biết tới hai lớp này.
        ("dep", "ProfileFigures", "HealthProfiles",
         f"{_XA + _WA}:{_yPF};{_XB}:{_yPF}", "", ""),
        ("dep", "ProfileFigures", "NutritionTargets",
         _nguoc(_dung("NutritionTargets", "ProfileFigures")), "", ""),
    ])

# ── Biểu đồ 2 ─────────────────────────────────────────────────────────────

_LOP2 = [
    ("FoodCategories", "class", (20, 20, 200, 0), ["Id: string",
                                                 "Name: string"], []),
    ("Tags", "class", (20, 236, 200, 0),
     ["Id: uint", "NameVi: string", "TagType: string"], []),
    ("ConditionRules", "class", (20, 390, 200, 0),
     ["RuleType: string", "Nutrient: string?", "Comparator: string?",
      "Threshold: decimal?", "Scope: string", "SeverityMin: string",
      "IsHard: bool", "Penalty: decimal?", "EvidenceLevel: string"], []),
    ("Conditions", "class", (310, 435, 210, 0),
     ["Code: string", "NameVi: string", "ConditionType: string"], []),
    ("Foods", "class", (310, 20, 210, 0),
     ["Id: string", "Name: string", "DishRole: string", "SpiceLevel: byte",
      "PopularityScore: decimal", "IsActive: bool", "OwnerId: string?"], []),
    ("FoodTags", "class", (310, 236, 210, 0), ["FoodId: string",
                                              "TagId: uint"], []),
    ("UserConditions", "class", (310, 591, 210, 0),
     ["UserId: string", "Severity: string"], []),
    ("RdaReference", "class", (20, 636, 200, 0),
     ["Gender: string", "AgeMin: byte", "AgeMax: byte", "Nutrient: string",
      "RdaValue: decimal", "Source: string"], []),
    ("FoodNutrition", "class", (610, 20, 210, 0),
     ["ServingSizeG: ushort", "CaloriesKcal: decimal", "ProteinG: decimal",
      "CarbsG: decimal", "FatG: decimal", "SodiumMg: decimal?",
      "FiberG: decimal?"], []),
    ("MlTrainingSamples", "class", (610, 236, 210, 0),
     ["DatasetVersion: string", "Label: decimal", "SampleWeight: decimal",
      "Source: string", "Split: string"], []),
    ("MlModels", "class", (610, 390, 210, 0),
     ["Version: string", "Algorithm: string", "DatasetVersion: string",
      "NTrain: uint", "NTest: uint", "IsActive: bool"], []),
    ("MlEvaluations", "class", (610, 591, 210, 0),
     ["Variant: string", "Metric: string", "KValue: byte", "Value: decimal",
      "Fold: byte"], []),
]
_QH2 = [
    ("assoc", "Foods", "FoodCategories", "310:58;220:58", "0..*", "1"),
    ("comp", "Foods", "FoodNutrition", "520:80;610:80", "1", "0..1"),
    ("comp", "Foods", "FoodTags", "415:170;415:236", "1", "0..*"),
    ("assoc", "FoodTags", "Tags", "310:273;220:273", "0..*", "1"),
    ("assoc", "Tags", "ConditionRules", "120:326;120:390", "0..1", "0..*"),
    ("comp", "Conditions", "ConditionRules", "310:480;220:480", "1", "0..*"),
    ("assoc", "Conditions", "UserConditions", "415:525;415:591", "1", "0..*"),
    ("assoc", "Foods", "MlTrainingSamples", "520:140;565:140;565:296;"
     "610:296", "1", "0..*"),
    ("comp", "MlModels", "MlEvaluations", "715:525;715:591", "1", "0..*"),
]

# ── Biểu đồ 3: các lớp của chức năng Xem thực đơn ngày ────────────────────
# Xếp theo tầng, từ trên xuống: điều khiển, ca sử dụng, giao diện, hiện thực.
# Mỗi lớp chỉ ghi phương thức mà chức năng này dùng tới; lớp hiện thực ghi
# đúng các phương thức của giao diện tương ứng.

_KHO = ["FindByDateAsync()", "RecentlyServedFoodIdsAsync()", "WriteItems()",
        "RecomputeActualsAsync()", "BuildAsync()"]
_UOW = ["BeginTransactionAsync()", "SaveChangesAsync()", "ReloadAsync()"]
_ML = ["PlanAsync()"]
_LOP3 = [
    ("MealPlanController", "class", (310, 20, 220, 75), [],
     ["GetByDate()", "Generate()"]),
    ("GetPlanByDate", "class", (20, 150, 230, 60), [], ["HandleAsync()"]),
    ("PlanBuilder", "class", (310, 150, 220, 120),
     ["DefaultExplorationRatio: double", "VarietyWindowDays: int"],
     ["AskAsync()", "GenerateAsync()"]),
    ("GeneratePlan", "class", (590, 150, 220, 60), [], ["HandleAsync()"]),
    ("IMealPlanRepository", "interface", (20, 355, 230, 133), [], _KHO),
    ("IMlClient", "interface", (310, 355, 220, 73), [], _ML),
    ("IUnitOfWork", "interface", (590, 355, 220, 103), [], _UOW),
    ("MealPlanRepository", "class", (20, 550, 230, 120), [], _KHO),
    ("MlClient", "class", (310, 550, 220, 60), [], _ML),
    ("UnitOfWork", "class", (590, 550, 220, 90), [], _UOW),
    ("AppDbContext", "class", (290, 690, 260, 75),
     ["MealPlans: DbSet<MealPlans>", "MealPlanItems: DbSet<MealPlanItems>"],
     []),
]
_QH3 = [
    ("dep", "MealPlanController", "GetPlanByDate", "310:57;135:57;135:150",
     "", ""),
    ("dep", "MealPlanController", "GeneratePlan", "530:57;700:57;700:150",
     "", ""),
    ("dep", "GetPlanByDate", "PlanBuilder", "250:180;310:180", "", ""),
    ("dep", "GeneratePlan", "PlanBuilder", "590:180;530:180", "", ""),
    ("dep", "GetPlanByDate", "IMealPlanRepository", "70:210;70:355", "", ""),
    ("dep", "PlanBuilder", "IMealPlanRepository",
     "350:270;350:295;135:295;135:355", "", ""),
    ("dep", "GeneratePlan", "IMealPlanRepository",
     "690:210;690:322;200:322;200:355", "", ""),
    ("dep", "PlanBuilder", "IMlClient", "420:270;420:355", "", ""),
    ("dep", "PlanBuilder", "IUnitOfWork",
     "490:270;490:295;630:295;630:355", "", ""),
    ("dep", "GeneratePlan", "IUnitOfWork", "760:210;760:355", "", ""),
    ("real", "MealPlanRepository", "IMealPlanRepository", "135:550;135:488",
     "", ""),
    ("real", "MlClient", "IMlClient", "420:550;420:428", "", ""),
    ("real", "UnitOfWork", "IUnitOfWork", "700:550;700:458", "", ""),
    ("dep", "MealPlanRepository", "AppDbContext", "135:670;135:727;290:727",
     "", ""),
    ("dep", "UnitOfWork", "AppDbContext", "700:640;700:727;550:727", "", ""),
]

BIEU_DO = [
    ("CD01", "Lớp thực thể — người dùng và ăn uống", _LOP1, _qh1),
    ("CD02", "Lớp thực thể — món ăn, quy tắc và học máy", _LOP2, _QH2),
    ("CD03", "Lớp xử lý — xem thực đơn ngày", _LOP3, _QH3),
]
