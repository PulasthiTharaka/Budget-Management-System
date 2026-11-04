using Microsoft.EntityFrameworkCore;
using TripFundPro.Application.Abstractions;

namespace TripFundPro.Application.Features.Categories;

public sealed record CategoryDto(Guid Id, string Name, string Icon, string? Description, string Color, int SortOrder);

public interface ICategoryService
{
    Task<IReadOnlyList<CategoryDto>> ListAsync(CancellationToken ct = default);
}

internal sealed class CategoryService(IAppDbContextFactory dbFactory) : ICategoryService
{
    public async Task<IReadOnlyList<CategoryDto>> ListAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateAsync(ct);
        return await db.ExpenseCategories.AsNoTracking()
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new CategoryDto(c.Id, c.Name, c.Icon, c.Description, c.Color, c.SortOrder))
            .ToListAsync(ct);
    }
}
