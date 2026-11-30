using BlogAPI.Entity.Dtos.Common;
using FluentValidation;

namespace BlogAPI.Service.FluentValidations.Common;

// Base for the validators of every paged query; abstract, so it is not registered on its own.
public abstract class PagedQueryDtoValidator<T> : AbstractValidator<T> where T : PagedQueryDto
{
    protected PagedQueryDtoValidator()
    {
        RuleFor(x => x.Page)
            .GreaterThanOrEqualTo(1)
            .WithName("Sayfa");

        RuleFor(x => x.PageSize)
            .InclusiveBetween(1, PagedQueryDto.MaxPageSize)
            .WithName("Sayfa boyutu");
    }
}
