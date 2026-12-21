using System.ComponentModel.DataAnnotations;
using Api.Catalogue;
using Api.Http;
using Api.Profile;

namespace Api.Admin;

/// <summary>
/// One page of the catalogue as an administrator sees it — specification
/// §7.11.1.
///
/// <para>A separate shape from <see cref="FoodPageResponse"/> on purpose.
/// The browse list answers "may I eat this, and did I bookmark it", which
/// are questions about <b>one reader</b>; this list answers "is the data
/// complete and is the dish published", which are questions about the
/// <b>record</b>. Sharing one DTO would mean every admin row carrying an
/// <c>isSafeForUser</c> computed against the administrator's own medical
/// profile — a field that means nothing here and would cost an F1 call per
/// page.</para>
/// </summary>
public sealed class AdminFoodPageResponse
{
    public List<AdminFoodListItemDto> Items { get; init; } = [];
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalItems { get; init; }
    public int TotalPages { get; init; }
}

/// <summary>One row of the admin catalogue list.</summary>
public sealed class AdminFoodListItemDto
{
    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string CategoryId { get; init; } = string.Empty;
    public string CategoryName { get; init; } = string.Empty;
    public string DishRole { get; init; } = string.Empty;
    public int SpiceLevel { get; init; }
    public bool IsActive { get; init; }

    /// <summary>
    /// <c>null</c> for a catalogue dish, the owner's id for somebody's own
    /// dish. Shown because the two are edited under different rules: a
    /// private dish's figures are self-declared and §4.2 keeps it out of the
    /// shared model, so an administrator "fixing" one is editing a person's
    /// own record rather than reference data.
    /// </summary>
    public string? OwnerId { get; init; }

    public int? ServingSizeG { get; init; }
    public decimal? CaloriesKcal { get; init; }

    /// <summary>The dish's photo, or <c>null</c> — most have none.</summary>
    public string? ImageUrl { get; init; }

    /// <summary>
    /// The nutrition columns that are <c>NULL</c> for this dish, by their
    /// schema names.
    ///
    /// <para>This is the field the screen is built around. §7.11.1 calls
    /// <c>hasMissingNutrition=true</c> its most-used filter because the list
    /// it returns is exactly the dishes the F1 filter has to skip for want
    /// of a figure — and a dish skipped that way produces no error anywhere,
    /// it just quietly never appears in anybody's plan.</para>
    ///
    /// <para>Empty means complete. A dish with no <c>food_nutrition</c> row
    /// at all reports every column instead, because that is the same problem
    /// in a worse form.</para>
    /// </summary>
    public List<string> MissingNutrients { get; init; } = [];
}

/// <summary>
/// The body of <c>PUT /admin/foods/{id}</c> — specification §7.11.2: the
/// §7.5.3 create body plus <c>isActive</c>.
///
/// <para>It does not reuse <see cref="CreateFoodRequest"/> by inheritance.
/// Two of that type's rules are wrong here and would be inherited silently:
/// its <c>tagIds</c> accepts only <c>allergen</c> and <c>diet</c> tags
/// (because a user typing their own dish has no business declaring a dish
/// "high purine"), and it has no <c>isActive</c> at all. An administrator
/// sets any tag and publishes or retires the dish.</para>
/// </summary>
/// <summary>
/// §7.11.9's body: §7.5.3's, plus the recipe line.
/// </summary>
///
/// <remarks>
/// <para>Inherited rather than copied, so the two cannot drift. The one
/// field added is <c>Description</c>: a catalogue dish carries its recipe
/// there — "Công thức: sữa đặc 50g + cùi dừa 48g + nước 122g" — and
/// §7.5.3 has no place for it because a user typing their own dish is not
/// writing the catalogue.</para>
/// </remarks>
public sealed class AdminCreateFoodRequest : CreateFoodRequest
{
    [StringLength(500, ErrorMessage = "Mô tả tối đa 500 ký tự")]
    public string? Description { get; init; }

    /// <summary>
    /// Where the dish's photo lives — a Cloudinary URL, or nothing.
    ///
    /// <para>The column holds a URL, never the bytes. A 50 KB photo per
    /// dish is 38 MB across the catalogue, and a database is the most
    /// expensive place to keep a file that never changes and is never
    /// queried.</para>
    /// </summary>
    [StringLength(500, ErrorMessage = "Địa chỉ ảnh tối đa 500 ký tự")]
    [HttpsUrl]
    public string? ImageUrl { get; init; }
}

public sealed class AdminFoodUpdateRequest
{
    [Required(ErrorMessage = "Thiếu tên món")]
    [StringLength(200, MinimumLength = 2,
                  ErrorMessage = "Tên món dài từ 2 đến 200 ký tự")]
    public string? Name { get; init; }

    [Required(ErrorMessage = "Thiếu nhóm món")]
    public string? CategoryId { get; init; }

    [Required(ErrorMessage = "Thiếu vai trò của món")]
    [InEnum(nameof(Enums.DishRole))]
    public string? DishRole { get; init; }

    [Required(ErrorMessage = "Thiếu khối lượng một suất")]
    [Range(1, 5000, ErrorMessage = "Khối lượng một suất từ 1 đến 5000 g")]
    public int? ServingSizeG { get; init; }

    [Range(0, 3, ErrorMessage = "Mức cay từ 0 đến 3")]
    public int? SpiceLevel { get; init; }

    [StringLength(500, ErrorMessage = "Mô tả tối đa 500 ký tự")]
    public string? Description { get; init; }

    /// <summary>
    /// Where the dish's photo lives — a Cloudinary URL, or nothing.
    ///
    /// <para>The column holds a URL, never the bytes. A 50 KB photo per
    /// dish is 38 MB across the catalogue, and a database is the most
    /// expensive place to keep a file that never changes and is never
    /// queried.</para>
    /// </summary>
    [StringLength(500, ErrorMessage = "Địa chỉ ảnh tối đa 500 ký tự")]
    [HttpsUrl]
    public string? ImageUrl { get; init; }

    /// <summary>
    /// Publishing state. Retiring a dish is the catalogue's soft delete, and
    /// the only one: <c>foods</c> is referenced by <c>food_diary</c>,
    /// <c>interactions</c>, <c>ml_training_samples</c> and five more tables,
    /// so a hard delete would take somebody's eaten history and a frozen
    /// training set with it — the same reasoning §7.11.4 gives for accounts.
    /// </summary>
    [Required(ErrorMessage = "Thiếu trạng thái hiển thị")]
    public bool? IsActive { get; init; }

    [Required(ErrorMessage = "Thiếu thành phần dinh dưỡng")]
    public CreateFoodNutrition? Nutrition { get; init; }

    /// <summary>
    /// Replaces <b>every</b> tag on the dish, per §7.11.2. A partial list
    /// therefore removes the tags left out, which is what makes it possible
    /// to correct a wrong allergen tag at all.
    /// </summary>
    [MaxLength(30, ErrorMessage = "Tối đa 30 nhãn")]
    public List<uint>? TagIds { get; init; }
}

/// <summary>
/// What <c>PUT /admin/foods/{id}</c> answers — the saved dish plus the one
/// warning §7.11.2 requires.
/// </summary>
public sealed class AdminFoodUpdateResponse
{
    public AdminFoodListItemDto Food { get; init; } = new();

    /// <summary>
    /// <c>true</c> when this edit changed something the food's feature
    /// vector is built from, so the vector held elsewhere no longer
    /// describes the dish.
    ///
    /// <para>Seven of the twenty dimensions come straight off these columns:
    /// the three macro ratios and energy from <c>food_nutrition</c>, sweet
    /// and salty and fibre from <c>sugar_g</c> / <c>sodium_mg</c> /
    /// <c>fiber_g</c>, spice from <c>spice_level</c> — and the category
    /// decides the one-hot block. Editing any of them without rebuilding
    /// leaves the model scoring this dish by a vector that describes the
    /// dish as it used to be. Nothing raises an error; the scores are just
    /// wrong.</para>
    ///
    /// <para>Renaming a dish or editing its description does not set it:
    /// no dimension reads those.</para>
    /// </summary>
    public bool FeatureVectorStale { get; init; }

    /// <summary>
    /// Which columns caused <see cref="FeatureVectorStale"/>, so the log
    /// says why a rebuild was asked for rather than only that it was.
    /// </summary>
    public List<string> ChangedVectorInputs { get; init; } = [];
}
