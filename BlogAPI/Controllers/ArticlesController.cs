using BlogAPI.Entity.Dtos.Articles;
using BlogAPI.Extensions;
using BlogAPI.Service.Services.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BlogAPI.Controllers;

// Not-found / forbidden / bad-request cases are thrown by the service as AppExceptions
// and turned into ProblemDetails responses by GlobalExceptionHandler.
[ApiController]
[Route("api/[controller]")]
public class ArticlesController : ControllerBase
{
    private readonly IArticleService _articleService;

    public ArticlesController(IArticleService articleService)
    {
        _articleService = articleService;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll([FromQuery] ArticleQueryDto query)
    {
        var articles = await _articleService.GetArticlesAsync(query);
        return Ok(articles);
    }

    // Public, like the list. Every call counts as one view.
    [HttpGet("{id:guid}")]
    [EnableRateLimiting(RateLimitPolicies.ArticleView)]
    public async Task<IActionResult> GetById(Guid id)
    {
        var article = await _articleService.GetArticleByIdAsync(id);
        return Ok(article);
    }

    [HttpPost]
    [Authorize]
    [EnableRateLimiting(RateLimitPolicies.ArticleCreate)]
    public async Task<IActionResult> Create([FromForm] ArticleAddDto dto)
    {
        var article = await _articleService.CreateArticleAsync(dto);
        return StatusCode(StatusCodes.Status201Created, article);
    }

    [HttpPut("{id:guid}")]
    [Authorize]
    public async Task<IActionResult> Update(Guid id, [FromForm] ArticleUpdateDto dto)
    {
        await _articleService.UpdateArticleAsync(id, dto);
        return NoContent();
    }

    [HttpDelete("{id:guid}")]
    [Authorize]
    public async Task<IActionResult> Delete(Guid id)
    {
        await _articleService.SafeDeleteArticleAsync(id);
        return NoContent();
    }
}
