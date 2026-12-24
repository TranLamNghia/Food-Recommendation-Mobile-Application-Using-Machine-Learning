using Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Api.Catalogue;

/// <inheritdoc cref="ILookupReader"/>
public sealed class LookupReader(AppDbContext db) : ILookupReader
{
    public async Task<List<ConditionDto>> ConditionsAsync(
        string? type, CancellationToken ct)
        => await db.Conditions
            .Where(c => type == null || c.ConditionType == type)
            .OrderBy(c => c.ConditionType)
            .ThenBy(c => c.NameVi)
            .Select(c => new ConditionDto
            {
                Id = c.Id,
                Code = c.Code,
                NameVi = c.NameVi,
                ConditionType = c.ConditionType,
                Description = c.Description,
            })
            .ToListAsync(ct);

    public async Task<List<FoodCategoryDto>> FoodCategoriesAsync(
        CancellationToken ct)
        => await db.FoodCategories
            .OrderBy(c => c.Name)
            .Select(c => new FoodCategoryDto
            {
                Id = c.Id,
                Name = c.Name,
                Description = c.Description,
                IconUrl = c.IconUrl,
            })
            .ToListAsync(ct);

    public async Task<List<TagDto>> TagsAsync(string? type, CancellationToken ct)
        => await db.Tags
            .Where(t => type == null || t.TagType == type)
            .OrderBy(t => t.TagType)
            .ThenBy(t => t.NameVi)
            .Select(t => new TagDto
            {
                Id = t.Id,
                NameVi = t.NameVi,
                TagType = t.TagType,
                Description = t.Description,
            })
            .ToListAsync(ct);

    public async Task<List<uint>> KnownConditionIdsAsync(
        IReadOnlyCollection<uint> ids, CancellationToken ct)
        => await db.Conditions
            .Where(c => ids.Contains(c.Id))
            .Select(c => c.Id)
            .ToListAsync(ct);
}
