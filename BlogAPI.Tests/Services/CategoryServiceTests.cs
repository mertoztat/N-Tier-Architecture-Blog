using BlogAPI.Core.Exceptions;
using BlogAPI.Entity.Dtos.Category;
using BlogAPI.Tests.Infrastructure;
using FluentAssertions;

namespace BlogAPI.Tests.Services;

public class CategoryServiceTests : IDisposable
{
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    private async Task SignInAsAdminAsync()
    {
        var admin = await _app.CreateUserAsync("admin-test@test.com", "Admin");
        _app.SignInAs(admin, "Admin");
    }

    [Fact]
    public async Task Create_TrimsNameAndStoresIt()
    {
        await SignInAsAdminAsync();

        var created = await _app.Categories.CreateCategoryAsync(new CategoryAddDto { Name = "  Teknoloji  " });

        created.Name.Should().Be("Teknoloji");
        _app.Db.Categories.Should().ContainSingle(c => c.Id == created.Id && c.Name == "Teknoloji" && !c.IsDeleted);
    }

    [Fact]
    public async Task Create_WithExistingName_ThrowsConflict()
    {
        await SignInAsAdminAsync();
        await _app.CreateCategoryAsync("Spor");

        var act = () => _app.Categories.CreateCategoryAsync(new CategoryAddDto { Name = "Spor" });

        await act.Should().ThrowAsync<ConflictException>();
    }

    [Fact]
    public async Task Create_WithNameOfDeletedCategory_IsAllowed()
    {
        await SignInAsAdminAsync();
        var old = await _app.CreateCategoryAsync("Müzik");
        old.IsDeleted = true;
        await _app.Db.SaveChangesAsync();

        var created = await _app.Categories.CreateCategoryAsync(new CategoryAddDto { Name = "Müzik" });

        created.Id.Should().NotBe(old.Id);
    }

    [Fact]
    public async Task Update_ToNameOfAnotherCategory_ThrowsConflict()
    {
        await SignInAsAdminAsync();
        await _app.CreateCategoryAsync("A");
        var b = await _app.CreateCategoryAsync("B");

        var act = () => _app.Categories.UpdateCategoryAsync(b.Id, new CategoryUpdateDto { Name = "A" });

        await act.Should().ThrowAsync<ConflictException>();
    }

    [Fact]
    public async Task Update_KeepingItsOwnName_Succeeds()
    {
        await SignInAsAdminAsync();
        var a = await _app.CreateCategoryAsync("A");

        await _app.Categories.UpdateCategoryAsync(a.Id, new CategoryUpdateDto { Name = "A" });

        _app.Db.Categories.Single(c => c.Id == a.Id).ModifiedDate.Should().NotBeNull();
    }

    [Fact]
    public async Task Update_UnknownCategory_ThrowsNotFound()
    {
        await SignInAsAdminAsync();

        var act = () => _app.Categories.UpdateCategoryAsync(Guid.NewGuid(), new CategoryUpdateDto { Name = "X" });

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Delete_CategoryWithArticles_ThrowsConflictAndKeepsIt()
    {
        await SignInAsAdminAsync();
        var author = await _app.CreateUserAsync("author@test.com", "User");
        var category = await _app.CreateCategoryAsync("Dolu");
        await _app.CreateArticleAsync(author.Id, category.Id, "Makale");

        var act = () => _app.Categories.SafeDeleteCategoryAsync(category.Id);

        await act.Should().ThrowAsync<ConflictException>();
        _app.Db.Categories.Single(c => c.Id == category.Id).IsDeleted.Should().BeFalse();
    }

    [Fact]
    public async Task Delete_CategoryWhoseArticlesAreAllDeleted_Succeeds()
    {
        await SignInAsAdminAsync();
        var author = await _app.CreateUserAsync("author@test.com", "User");
        var category = await _app.CreateCategoryAsync("Eski");
        var article = await _app.CreateArticleAsync(author.Id, category.Id, "Silinmiş");
        article.IsDeleted = true;
        await _app.Db.SaveChangesAsync();

        await _app.Categories.SafeDeleteCategoryAsync(category.Id);

        var stored = _app.Db.Categories.Single(c => c.Id == category.Id);
        stored.IsDeleted.Should().BeTrue();
        stored.DeletedBy.Should().Be("Test admin-test");
    }

    [Fact]
    public async Task GetAll_ReturnsOnlyActiveCategoriesOrderedByName()
    {
        await SignInAsAdminAsync();
        await _app.CreateCategoryAsync("Zzz");
        await _app.CreateCategoryAsync("Aaa");
        var removed = await _app.CreateCategoryAsync("Mmm");
        removed.IsDeleted = true;
        await _app.Db.SaveChangesAsync();

        var all = await _app.Categories.GetAllCategoriesNonDeletedAsync();

        all.Select(c => c.Name).Should().BeInAscendingOrder();
        all.Should().Contain(c => c.Name == "Aaa").And.Contain(c => c.Name == "Zzz").And.NotContain(c => c.Name == "Mmm");
    }
}
