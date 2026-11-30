using BlogAPI.Entity.Dtos.Users;
using BlogAPI.Service.FluentValidations.Common;
using FluentValidation;

namespace BlogAPI.Service.FluentValidations.Users;

public class UserQueryDtoValidator : PagedQueryDtoValidator<UserQueryDto>
{
    public UserQueryDtoValidator()
    {
        RuleFor(x => x.Search)
            .MaximumLength(100)
            .WithName("Arama");
    }
}
