using BlogAPI.Core.Constants;
using BlogAPI.Core.Exceptions;
using BlogAPI.Core.Services;
using BlogAPI.Data.UnitOfWorks;
using BlogAPI.Entity.Dtos.Common;
using BlogAPI.Entity.Dtos.Users;
using BlogAPI.Entity.Entities;
using BlogAPI.Service.Services.Abstractions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BlogAPI.Service.Services.Concretes;

public class UserService : IUserService
{
    private readonly UserManager<AppUser> _userManager;
    private readonly RoleManager<AppRole> _roleManager;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUserService _currentUser;

    public UserService(
        UserManager<AppUser> userManager,
        RoleManager<AppRole> roleManager,
        IUnitOfWork unitOfWork,
        ICurrentUserService currentUser)
    {
        _userManager = userManager;
        _roleManager = roleManager;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
    }

    public async Task<PagedResultDto<UserDto>> GetUsersAsync(UserQueryDto query)
    {
        var users = _userManager.Users.AsNoTracking();

        var search = query.Search?.Trim();
        if (!string.IsNullOrEmpty(search))
        {
            users = users.Where(u => u.FirstName.Contains(search)
                                     || u.LastName.Contains(search)
                                     || u.Email!.Contains(search));
        }

        var totalCount = await users.CountAsync();
        var page = await users
            .OrderBy(u => u.FirstName).ThenBy(u => u.LastName).ThenBy(u => u.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync();

        // Roles only for the users on this page (at most MaxPageSize small queries).
        var items = new List<UserDto>(page.Count);
        foreach (var user in page)
        {
            items.Add(ToDto(user, await _userManager.GetRolesAsync(user)));
        }

        return PagedResultDto<UserDto>.Create(items, totalCount, query);
    }

    public async Task<UserDto> CreateUserAsync(UserAddDto dto)
    {
        var roles = await ResolveRolesAsync(dto.Roles);
        EnsureCanAssign(roles);

        var email = dto.Email.Trim();
        if (await _userManager.FindByEmailAsync(email) is not null)
        {
            throw new ConflictException("Bu e-posta adresi zaten kayıtlı.");
        }

        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            UserName = email,
            Email = email,
            FirstName = dto.FirstName.Trim(),
            LastName = dto.LastName.Trim()
        };

        var createResult = await _userManager.CreateAsync(user, dto.Password);
        if (!createResult.Succeeded)
        {
            throw new BadRequestException(Describe(createResult));
        }

        var roleResult = await _userManager.AddToRolesAsync(user, roles);
        if (!roleResult.Succeeded)
        {
            // Do not leave a user without roles behind.
            await _userManager.DeleteAsync(user);
            throw new BadRequestException(Describe(roleResult));
        }

        return ToDto(user, roles);
    }

    public async Task DeleteUserAsync(Guid id)
    {
        var user = await _userManager.FindByIdAsync(id.ToString())
                   ?? throw new NotFoundException("Kullanıcı bulunamadı.");

        if (user.Id == _currentUser.UserId)
        {
            throw new BadRequestException("Kendi hesabınızı silemezsiniz.");
        }

        var roles = await _userManager.GetRolesAsync(user);
        if (roles.Any(r => r != RoleNames.User) && !_currentUser.IsInRole(RoleNames.Superadmin))
        {
            throw new ForbiddenException("Yalnızca Superadmin, Admin veya Superadmin hesaplarını silebilir.");
        }

        // Article.UserId is Restrict (soft-deleted articles count too), so the delete would fail in the DB.
        var hasArticles = await _unitOfWork.GetRepository<Article>().AnyAsync(x => x.UserId == id);
        if (hasArticles)
        {
            throw new ConflictException("Bu kullanıcının makaleleri olduğu için silinemez.");
        }

        var result = await _userManager.DeleteAsync(user);
        if (!result.Succeeded)
        {
            throw new BadRequestException(Describe(result));
        }
    }

    /// <summary>Trims, de-duplicates and checks the role names; no roles means the default "User".</summary>
    private async Task<List<string>> ResolveRolesAsync(IEnumerable<string>? requested)
    {
        var names = (requested ?? Enumerable.Empty<string>())
            .Where(r => !string.IsNullOrWhiteSpace(r))
            .Select(r => r.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (names.Count == 0)
        {
            return new List<string> { RoleNames.User };
        }

        var resolved = new List<string>();
        foreach (var name in names)
        {
            // FindByNameAsync is case-insensitive and gives us the canonical spelling.
            var role = await _roleManager.FindByNameAsync(name)
                       ?? throw new BadRequestException($"'{name}' adında bir rol bulunamadı.");
            resolved.Add(role.Name!);
        }

        return resolved;
    }

    private void EnsureCanAssign(IEnumerable<string> roles)
    {
        if (roles.Any(r => r != RoleNames.User) && !_currentUser.IsInRole(RoleNames.Superadmin))
        {
            throw new ForbiddenException("Yalnızca Superadmin, Admin veya Superadmin rolü atayabilir.");
        }
    }

    private static string Describe(IdentityResult result) =>
        string.Join(" ", result.Errors.Select(e => e.Description));

    private static UserDto ToDto(AppUser user, IList<string> roles) => new()
    {
        Id = user.Id,
        FirstName = user.FirstName,
        LastName = user.LastName,
        Email = user.Email ?? string.Empty,
        Roles = roles.OrderBy(r => r).ToList()
    };
}
