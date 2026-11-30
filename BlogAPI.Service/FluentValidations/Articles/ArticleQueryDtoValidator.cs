using BlogAPI.Entity.Dtos.Articles;
using BlogAPI.Service.FluentValidations.Common;
using FluentValidation;

namespace BlogAPI.Service.FluentValidations.Articles;

public class ArticleQueryDtoValidator : PagedQueryDtoValidator<ArticleQueryDto>
{
    public ArticleQueryDtoValidator()
    {
        RuleFor(x => x.Search)
            .MaximumLength(100)
            .WithName("Arama");
    }
}
