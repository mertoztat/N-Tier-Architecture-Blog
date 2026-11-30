using BlogAPI.Entity.Dtos.Common;

namespace BlogAPI.Entity.Dtos.Users;

// GET /api/users?page=1&pageSize=10&search=...
// Validation rules: BlogAPI.Service/FluentValidations/Users/UserQueryDtoValidator.cs
public class UserQueryDto : PagedQueryDto
{
    /// <summary>Part of the first name, last name or e-mail.</summary>
    public string? Search { get; set; }
}
