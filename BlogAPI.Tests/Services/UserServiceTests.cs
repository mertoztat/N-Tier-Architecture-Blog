using BlogAPI.Core.Exceptions;
using BlogAPI.Entity.Dtos.Users;
using BlogAPI.Entity.Entities;
using BlogAPI.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BlogAPI.Tests.Services;

public class UserServiceTests : IDisposable
{
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    private async Task<AppUser> SignInAsync(string role)
    {
        var user = await _app.CreateUserAsync($"{role.ToLower()}-caller@test.com", role);
        _app.SignInAs(user, role);
        return user;
    }

    private static UserAddDto NewUser(string email = "new@test.com", params string[] roles) => new()
    {
        FirstName = " Yeni ", LastName = " Kullanıcı ", Email = email, Password = TestApp.Password, Roles = roles
    };

    private Task<IList<string>> RolesOfAsync(Guid id) =>
        _app.Get<UserManager<AppUser>>().FindByIdAsync(id.ToString())
            .ContinueWith(t => _app.Get<UserManager<AppUser>>().GetRolesAsync(t.Result!)).Unwrap();

    // ---------- Create ----------

    [Fact]
    public async Task Create_WithoutRoles_GetsTheUserRoleAndTrimmedNames()
    {
        await SignInAsync("Admin");

        var created = await _app.Users.CreateUserAsync(NewUser());

        created.Roles.Should().Equal("User");
        created.FirstName.Should().Be("Yeni");
        created.LastName.Should().Be("Kullanıcı");
        (await RolesOfAsync(created.Id)).Should().Equal("User");
    }

    [Fact]
    public async Task Create_ByAnAdmin_WithAnAdminRole_ThrowsForbiddenAndCreatesNothing()
    {
        await SignInAsync("Admin");

        var act = () => _app.Users.CreateUserAsync(NewUser("sneaky@test.com", "Admin"));

        await act.Should().ThrowAsync<ForbiddenException>();
        _app.Db.Users.Should().NotContain(u => u.Email == "sneaky@test.com");
    }

    [Fact]
    public async Task Create_ByAnAdmin_WithTheSuperadminRole_ThrowsForbidden()
    {
        await SignInAsync("Admin");

        var act = () => _app.Users.CreateUserAsync(NewUser("sneaky@test.com", "Superadmin"));

        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Fact]
    public async Task Create_BySuperadmin_CanAssignSeveralRoles_CaseInsensitively()
    {
        await SignInAsync("Superadmin");

        var created = await _app.Users.CreateUserAsync(NewUser("multi@test.com", "admin", "USER", "user"));

        created.Roles.Should().BeEquivalentTo("Admin", "User"); // canonical spelling, no duplicates
        (await RolesOfAsync(created.Id)).Should().BeEquivalentTo("Admin", "User");
    }

    [Fact]
    public async Task Create_WithAnUnknownRole_ThrowsBadRequest()
    {
        await SignInAsync("Superadmin");

        var act = () => _app.Users.CreateUserAsync(NewUser("x@test.com", "Moderator"));

        await act.Should().ThrowAsync<BadRequestException>().WithMessage("*Moderator*");
    }

    [Fact]
    public async Task Create_WithATakenEmail_ThrowsConflict()
    {
        await SignInAsync("Admin");
        await _app.CreateUserAsync("taken@test.com", "User");

        var act = () => _app.Users.CreateUserAsync(NewUser("taken@test.com"));

        await act.Should().ThrowAsync<ConflictException>();
    }

    [Fact]
    public async Task Create_WithAWeakPassword_ThrowsBadRequestAndLeavesNoUser()
    {
        await SignInAsync("Admin");
        var dto = NewUser("weak@test.com");
        dto.Password = "abcdef"; // no digit

        var act = () => _app.Users.CreateUserAsync(dto);

        await act.Should().ThrowAsync<BadRequestException>();
        _app.Db.Users.Should().NotContain(u => u.Email == "weak@test.com");
    }

    // ---------- Delete ----------

    [Fact]
    public async Task Delete_Yourself_ThrowsBadRequest()
    {
        var me = await SignInAsync("Superadmin");

        var act = () => _app.Users.DeleteUserAsync(me.Id);

        await act.Should().ThrowAsync<BadRequestException>();
        _app.Db.Users.Should().Contain(u => u.Id == me.Id);
    }

    [Fact]
    public async Task Delete_UnknownUser_ThrowsNotFound()
    {
        await SignInAsync("Admin");

        var act = () => _app.Users.DeleteUserAsync(Guid.NewGuid());

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Superadmin")]
    public async Task Delete_ByAnAdmin_OfAnAdminOrSuperadmin_ThrowsForbidden(string targetRole)
    {
        await SignInAsync("Admin");
        var target = await _app.CreateUserAsync("target@test.com", targetRole);

        var act = () => _app.Users.DeleteUserAsync(target.Id);

        await act.Should().ThrowAsync<ForbiddenException>();
        _app.Db.Users.Should().Contain(u => u.Id == target.Id);
    }

    [Fact]
    public async Task Delete_ByAnAdmin_OfAPlainUser_Succeeds()
    {
        await SignInAsync("Admin");
        var target = await _app.CreateUserAsync("plain@test.com", "User");

        await _app.Users.DeleteUserAsync(target.Id);

        _app.Db.Users.AsNoTracking().Should().NotContain(u => u.Id == target.Id);
    }

    [Fact]
    public async Task Delete_BySuperadmin_OfAnAdmin_Succeeds()
    {
        await SignInAsync("Superadmin");
        var target = await _app.CreateUserAsync("admin-target@test.com", "Admin");

        await _app.Users.DeleteUserAsync(target.Id);

        _app.Db.Users.AsNoTracking().Should().NotContain(u => u.Id == target.Id);
    }

    [Fact]
    public async Task Delete_UserWhoOwnsArticles_ThrowsConflict_EvenIfTheyAreSoftDeleted()
    {
        await SignInAsync("Admin");
        var target = await _app.CreateUserAsync("writer@test.com", "User");
        var category = await _app.CreateCategoryAsync("K");
        var article = await _app.CreateArticleAsync(target.Id, category.Id, "Makale");
        article.IsDeleted = true; // the row still exists, so the foreign key would still block the delete
        await _app.Db.SaveChangesAsync();

        var act = () => _app.Users.DeleteUserAsync(target.Id);

        await act.Should().ThrowAsync<ConflictException>();
        _app.Db.Users.AsNoTracking().Should().Contain(u => u.Id == target.Id);
    }

    // ---------- List ----------

    [Fact]
    public async Task GetUsers_IncludesRoles_IsPaged_AndSearchable()
    {
        await SignInAsync("Admin");
        await _app.CreateUserAsync("zeynep.list@test.com", "User", "Admin");
        await _app.CreateUserAsync("ali.list@test.com", "User");
        await _app.CreateUserAsync("veli.list@test.com", "User");

        var found = await _app.Users.GetUsersAsync(new UserQueryDto { Search = ".list@" });
        var firstPage = await _app.Users.GetUsersAsync(new UserQueryDto { Search = ".list@", Page = 1, PageSize = 2 });
        var secondPage = await _app.Users.GetUsersAsync(new UserQueryDto { Search = ".list@", Page = 2, PageSize = 2 });

        found.TotalCount.Should().Be(3);
        found.Items.Single(u => u.Email == "zeynep.list@test.com").Roles.Should().Equal("Admin", "User");
        firstPage.Items.Should().HaveCount(2);
        secondPage.Items.Should().HaveCount(1);
        firstPage.TotalPages.Should().Be(2);
        firstPage.Items.Concat(secondPage.Items).Select(u => u.Email).Should().OnlyHaveUniqueItems();
    }
}
