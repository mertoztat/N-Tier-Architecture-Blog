namespace BlogAPI.Entity.Dtos.Common;

// Validation rules: BlogAPI.Service/FluentValidations/Common/PagedQueryDtoValidator.cs
public class PagedQueryDto
{
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 50;

    /// <summary>1-based page number.</summary>
    public int Page { get; set; } = 1;

    public int PageSize { get; set; } = DefaultPageSize;
}
