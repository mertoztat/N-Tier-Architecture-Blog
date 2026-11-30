using BlogAPI.Entity.Dtos.Common;

namespace BlogAPI.Entity.Dtos.Articles;

// GET /api/articles?page=1&pageSize=10&categoryId=...&search=...
// Validation rules: BlogAPI.Service/FluentValidations/Articles/ArticleQueryDtoValidator.cs
public class ArticleQueryDto : PagedQueryDto
{
    /// <summary>Only articles of this category.</summary>
    public Guid? CategoryId { get; set; }

    /// <summary>Part of the title.</summary>
    public string? Search { get; set; }
}
