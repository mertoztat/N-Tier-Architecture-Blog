using BlogAPI.Entity.Dtos.Articles;
using BlogAPI.Entity.Dtos.Common;

namespace BlogAPI.Service.Services.Abstractions;

/// <summary>
/// Failures are reported with exceptions from BlogAPI.Core.Exceptions
/// (NotFoundException, ForbiddenException, BadRequestException), not return values.
/// </summary>
public interface IArticleService
{
    /// <summary>Newest first. Filters: category and part of the title; paged.</summary>
    Task<PagedResultDto<ArticleDto>> GetArticlesAsync(ArticleQueryDto query);
    /// <summary>Returns one article and counts the view (ViewCount + 1). Throws NotFoundException if it does not exist.</summary>
    Task<ArticleDto> GetArticleByIdAsync(Guid id);
    Task<ArticleDto> CreateArticleAsync(ArticleAddDto dto);
    Task UpdateArticleAsync(Guid id, ArticleUpdateDto dto);
    Task SafeDeleteArticleAsync(Guid id);
}
