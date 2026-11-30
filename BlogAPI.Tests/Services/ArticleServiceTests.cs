using BlogAPI.Core.Exceptions;
using BlogAPI.Entity.Dtos.Articles;
using BlogAPI.Entity.Entities;
using BlogAPI.Entity.Enums;
using BlogAPI.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace BlogAPI.Tests.Services;

public class ArticleServiceTests : IDisposable
{
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    private async Task<(AppUser author, Category category)> SignedInAuthorAsync(string email = "author@test.com")
    {
        var author = await _app.CreateUserAsync(email, "User");
        _app.SignInAs(author, "User");
        return (author, await _app.CreateCategoryAsync($"Cat-{Guid.NewGuid():N}"));
    }

    private ArticleAddDto NewArticle(Guid categoryId, string title = "Başlık", Microsoft.AspNetCore.Http.IFormFile? photo = null)
        => new() { Title = title, Content = "İçerik", CategoryId = categoryId, Photo = photo! };

    // ---------- Create ----------

    [Fact]
    public async Task Create_WithoutPhoto_SavesArticleForTheCurrentUser()
    {
        var (author, category) = await SignedInAuthorAsync();

        var created = await _app.Articles.CreateArticleAsync(NewArticle(category.Id));

        created.Category.Id.Should().Be(category.Id);
        created.ImageFileName.Should().BeNull();
        var stored = _app.Db.Articles.AsNoTracking().Single(a => a.Id == created.Id);
        stored.UserId.Should().Be(author.Id);
        stored.CreatedBy.Should().Be("Test author");
        stored.ImageId.Should().BeNull();
        await _app.Images.DidNotReceiveWithAnyArgs().UploadImage(default!, default!, default, default!);
    }

    [Fact]
    public async Task Create_WithPhoto_UploadsItAndLinksANewImageRecord()
    {
        var (_, category) = await SignedInAuthorAsync();
        var photo = TestApp.FakeFile("kapak.png", "image/png");

        var created = await _app.Articles.CreateArticleAsync(NewArticle(category.Id, "Resimli", photo));

        created.ImageFileName.Should().Be("article-images/Resimli_new.png");
        await _app.Images.Received(1).UploadImage("Resimli", photo, ImageType.Post, "article-images");
        _app.Db.Images.AsNoTracking().Should().ContainSingle(i => i.FileName == "article-images/Resimli_new.png" && i.FileType == "image/png");
    }

    [Fact]
    public async Task Create_TrimsTheTitle()
    {
        var (_, category) = await SignedInAuthorAsync();

        var created = await _app.Articles.CreateArticleAsync(NewArticle(category.Id, "   Boşluklu   "));

        created.Title.Should().Be("Boşluklu");
    }

    [Fact]
    public async Task Create_WithTheSameTitleAsAnotherOfMyArticles_ThrowsConflictBeforeUploadingAnything()
    {
        var (author, category) = await SignedInAuthorAsync();
        await _app.CreateArticleAsync(author.Id, category.Id, "Aynı");

        var act = () => _app.Articles.CreateArticleAsync(NewArticle(category.Id, "Aynı", TestApp.FakeFile()));

        await act.Should().ThrowAsync<ConflictException>();
        await _app.Images.DidNotReceiveWithAnyArgs().UploadImage(default!, default!, default, default!);
    }

    [Fact]
    public async Task Create_WithATitleAnotherAuthorUses_IsAllowed()
    {
        var other = await _app.CreateUserAsync("other@test.com", "User");
        var (_, category) = await SignedInAuthorAsync();
        await _app.CreateArticleAsync(other.Id, category.Id, "Ortak");

        var created = await _app.Articles.CreateArticleAsync(NewArticle(category.Id, "Ortak"));

        created.Title.Should().Be("Ortak");
    }

    [Fact]
    public async Task Create_WithTheTitleOfMyDeletedArticle_IsAllowed()
    {
        var (author, category) = await SignedInAuthorAsync();
        var old = await _app.CreateArticleAsync(author.Id, category.Id, "Eski");
        old.IsDeleted = true;
        await _app.Db.SaveChangesAsync();

        var created = await _app.Articles.CreateArticleAsync(NewArticle(category.Id, "Eski"));

        created.Id.Should().NotBe(old.Id);
    }

    [Fact]
    public async Task Create_WithUnknownCategory_ThrowsBadRequest()
    {
        await SignedInAuthorAsync();

        var act = () => _app.Articles.CreateArticleAsync(NewArticle(Guid.NewGuid()));

        await act.Should().ThrowAsync<BadRequestException>();
    }

    [Fact]
    public async Task Create_WithoutALoggedInUser_ThrowsInvalidOperation()
    {
        var category = await _app.CreateCategoryAsync("X");
        _app.CurrentUser.UserId.Returns((Guid?)null);

        var act = () => _app.Articles.CreateArticleAsync(NewArticle(category.Id));

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    // ---------- Update ----------

    [Fact]
    public async Task Update_ByTheAuthor_ChangesTheFieldsAndStampsModified()
    {
        var (author, category) = await SignedInAuthorAsync();
        var other = await _app.CreateCategoryAsync("Başka");
        var article = await _app.CreateArticleAsync(author.Id, category.Id, "Eski başlık");

        await _app.Articles.UpdateArticleAsync(article.Id,
            new ArticleUpdateDto { Title = " Yeni ", Content = "Yeni içerik", CategoryId = other.Id });

        var stored = _app.Db.Articles.AsNoTracking().Single(a => a.Id == article.Id);
        stored.Title.Should().Be("Yeni");
        stored.Content.Should().Be("Yeni içerik");
        stored.CategoryId.Should().Be(other.Id);
        stored.ModifiedBy.Should().Be("Test author");
        stored.ModifiedDate.Should().NotBeNull();
    }

    [Fact]
    public async Task Update_ByAnotherNormalUser_ThrowsForbidden()
    {
        var (author, category) = await SignedInAuthorAsync();
        var article = await _app.CreateArticleAsync(author.Id, category.Id, "Benim");
        var stranger = await _app.CreateUserAsync("stranger@test.com", "User");
        _app.SignInAs(stranger, "User");

        var act = () => _app.Articles.UpdateArticleAsync(article.Id,
            new ArticleUpdateDto { Title = "Hack", Content = "x", CategoryId = category.Id });

        await act.Should().ThrowAsync<ForbiddenException>();
    }

    [Theory]
    [InlineData("Admin")]
    [InlineData("Superadmin")]
    public async Task Update_ByAnAdmin_IsAllowedEvenForSomeoneElsesArticle(string role)
    {
        var (author, category) = await SignedInAuthorAsync();
        var article = await _app.CreateArticleAsync(author.Id, category.Id, "Başkasının");
        var admin = await _app.CreateUserAsync("admin@test.com", role);
        _app.SignInAs(admin, role);

        await _app.Articles.UpdateArticleAsync(article.Id,
            new ArticleUpdateDto { Title = "Düzeltildi", Content = "x", CategoryId = category.Id });

        _app.Db.Articles.AsNoTracking().Single(a => a.Id == article.Id).Title.Should().Be("Düzeltildi");
    }

    [Fact]
    public async Task Update_RenamingToAnotherOfTheAuthorsTitles_ThrowsConflict()
    {
        var (author, category) = await SignedInAuthorAsync();
        await _app.CreateArticleAsync(author.Id, category.Id, "Birinci");
        var second = await _app.CreateArticleAsync(author.Id, category.Id, "İkinci");

        var act = () => _app.Articles.UpdateArticleAsync(second.Id,
            new ArticleUpdateDto { Title = "Birinci", Content = "x", CategoryId = category.Id });

        await act.Should().ThrowAsync<ConflictException>();
    }

    [Fact]
    public async Task Update_KeepingTheSameTitle_IsNotAConflict()
    {
        var (author, category) = await SignedInAuthorAsync();
        var article = await _app.CreateArticleAsync(author.Id, category.Id, "Aynı kalsın");

        var act = () => _app.Articles.UpdateArticleAsync(article.Id,
            new ArticleUpdateDto { Title = "Aynı kalsın", Content = "yeni", CategoryId = category.Id });

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task Update_WhenAnAdminRenames_UniquenessIsCheckedAgainstTheAuthorsArticles()
    {
        var (author, category) = await SignedInAuthorAsync();
        await _app.CreateArticleAsync(author.Id, category.Id, "Birinci");
        var second = await _app.CreateArticleAsync(author.Id, category.Id, "İkinci");
        var admin = await _app.CreateUserAsync("admin@test.com", "Admin");
        _app.SignInAs(admin, "Admin");

        var act = () => _app.Articles.UpdateArticleAsync(second.Id,
            new ArticleUpdateDto { Title = "Birinci", Content = "x", CategoryId = category.Id });

        await act.Should().ThrowAsync<ConflictException>();
    }

    [Fact]
    public async Task Update_ToAnUnknownCategory_ThrowsBadRequest()
    {
        var (author, category) = await SignedInAuthorAsync();
        var article = await _app.CreateArticleAsync(author.Id, category.Id, "A");

        var act = () => _app.Articles.UpdateArticleAsync(article.Id,
            new ArticleUpdateDto { Title = "A", Content = "x", CategoryId = Guid.NewGuid() });

        await act.Should().ThrowAsync<BadRequestException>();
    }

    [Fact]
    public async Task Update_UnknownOrDeletedArticle_ThrowsNotFound()
    {
        var (author, category) = await SignedInAuthorAsync();
        var deleted = await _app.CreateArticleAsync(author.Id, category.Id, "Silinmiş");
        deleted.IsDeleted = true;
        await _app.Db.SaveChangesAsync();
        var dto = new ArticleUpdateDto { Title = "A", Content = "x", CategoryId = category.Id };

        await ((Func<Task>)(() => _app.Articles.UpdateArticleAsync(Guid.NewGuid(), dto))).Should().ThrowAsync<NotFoundException>();
        await ((Func<Task>)(() => _app.Articles.UpdateArticleAsync(deleted.Id, dto))).Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Update_WithANewPhoto_ReplacesTheImageAndDeletesTheOldFileAfterSaving()
    {
        var (author, category) = await SignedInAuthorAsync();
        var oldImage = await _app.CreateImageAsync("article-images/old_1.png");
        var article = await _app.CreateArticleAsync(author.Id, category.Id, "Resimli", image: oldImage);

        await _app.Articles.UpdateArticleAsync(article.Id,
            new ArticleUpdateDto { Title = "Resimli", Content = "x", CategoryId = category.Id, Photo = TestApp.FakeFile() });

        var stored = _app.Db.Articles.AsNoTracking().Include(a => a.Image).Single(a => a.Id == article.Id);
        stored.Image!.FileName.Should().Be("article-images/Resimli_new.png");
        stored.ImageId.Should().NotBe(oldImage.Id);
        _app.Db.Images.AsNoTracking().Single(i => i.Id == oldImage.Id).IsDeleted.Should().BeTrue();
        _app.Images.Received(1).DeleteImage("article-images/old_1.png");
    }

    [Fact]
    public async Task Update_WithANewPhoto_NeverDeletesSeedOrSharedImages()
    {
        var (author, category) = await SignedInAuthorAsync();
        var seedLike = await _app.CreateImageAsync("Image1"); // not under article-images/
        var shared = await _app.CreateImageAsync("article-images/shared_1.png");
        var first = await _app.CreateArticleAsync(author.Id, category.Id, "Seed resimli", image: seedLike);
        var second = await _app.CreateArticleAsync(author.Id, category.Id, "Ortak 1", image: shared);
        await _app.CreateArticleAsync(author.Id, category.Id, "Ortak 2", image: shared);

        await _app.Articles.UpdateArticleAsync(first.Id,
            new ArticleUpdateDto { Title = "Seed resimli", Content = "x", CategoryId = category.Id, Photo = TestApp.FakeFile() });
        await _app.Articles.UpdateArticleAsync(second.Id,
            new ArticleUpdateDto { Title = "Ortak 1", Content = "x", CategoryId = category.Id, Photo = TestApp.FakeFile() });

        _app.Images.DidNotReceiveWithAnyArgs().DeleteImage(default!);
        _app.Db.Images.AsNoTracking().Single(i => i.Id == shared.Id).IsDeleted.Should().BeFalse();
    }

    [Fact]
    public async Task Update_WithoutAPhoto_KeepsTheCurrentImage()
    {
        var (author, category) = await SignedInAuthorAsync();
        var image = await _app.CreateImageAsync("article-images/keep_1.png");
        var article = await _app.CreateArticleAsync(author.Id, category.Id, "Kalsın", image: image);

        await _app.Articles.UpdateArticleAsync(article.Id,
            new ArticleUpdateDto { Title = "Kalsın", Content = "değişti", CategoryId = category.Id });

        _app.Db.Articles.AsNoTracking().Single(a => a.Id == article.Id).ImageId.Should().Be(image.Id);
        _app.Images.DidNotReceiveWithAnyArgs().DeleteImage(default!);
    }

    // ---------- Delete ----------

    [Fact]
    public async Task Delete_SoftDeletesAndKeepsTheRow()
    {
        var (author, category) = await SignedInAuthorAsync();
        var article = await _app.CreateArticleAsync(author.Id, category.Id, "Silinecek");

        await _app.Articles.SafeDeleteArticleAsync(article.Id);

        var stored = _app.Db.Articles.AsNoTracking().Single(a => a.Id == article.Id);
        stored.IsDeleted.Should().BeTrue();
        stored.DeletedBy.Should().Be("Test author");
        stored.DeletedDate.Should().NotBeNull();
    }

    [Fact]
    public async Task Delete_ByAnotherNormalUser_ThrowsForbidden()
    {
        var (author, category) = await SignedInAuthorAsync();
        var article = await _app.CreateArticleAsync(author.Id, category.Id, "Benim");
        var stranger = await _app.CreateUserAsync("stranger@test.com", "User");
        _app.SignInAs(stranger, "User");

        var act = () => _app.Articles.SafeDeleteArticleAsync(article.Id);

        await act.Should().ThrowAsync<ForbiddenException>();
        _app.Db.Articles.AsNoTracking().Single(a => a.Id == article.Id).IsDeleted.Should().BeFalse();
    }

    // ---------- Detail ----------

    [Fact]
    public async Task GetById_CountsTheView()
    {
        var (author, category) = await SignedInAuthorAsync();
        var article = await _app.CreateArticleAsync(author.Id, category.Id, "Okunacak");

        var first = await _app.Articles.GetArticleByIdAsync(article.Id);
        var second = await _app.Articles.GetArticleByIdAsync(article.Id);

        first.ViewCount.Should().Be(1);
        second.ViewCount.Should().Be(2);
        _app.Db.Articles.AsNoTracking().Single(a => a.Id == article.Id).ViewCount.Should().Be(2);
        _app.Db.Articles.AsNoTracking().Single(a => a.Id == article.Id).ModifiedDate.Should().BeNull();
    }

    [Fact]
    public async Task GetById_DeletedOrUnknown_ThrowsNotFoundAndCountsNothing()
    {
        var (author, category) = await SignedInAuthorAsync();
        var deleted = await _app.CreateArticleAsync(author.Id, category.Id, "Silinmiş");
        deleted.IsDeleted = true;
        await _app.Db.SaveChangesAsync();

        await ((Func<Task>)(() => _app.Articles.GetArticleByIdAsync(deleted.Id))).Should().ThrowAsync<NotFoundException>();
        await ((Func<Task>)(() => _app.Articles.GetArticleByIdAsync(Guid.NewGuid()))).Should().ThrowAsync<NotFoundException>();
        _app.Db.Articles.AsNoTracking().Single(a => a.Id == deleted.Id).ViewCount.Should().Be(0);
    }

    // ---------- List ----------

    [Fact]
    public async Task GetArticles_IsNewestFirstAndPaged()
    {
        var (author, category) = await SignedInAuthorAsync();
        for (var i = 1; i <= 5; i++)
            await _app.CreateArticleAsync(author.Id, category.Id, $"Makale {i}", createdDate: new DateTime(2026, 6, i));

        var page2 = await _app.Articles.GetArticlesAsync(new ArticleQueryDto { CategoryId = category.Id, Page = 2, PageSize = 2 });

        page2.TotalCount.Should().Be(5);
        page2.TotalPages.Should().Be(3);
        page2.Page.Should().Be(2);
        page2.Items.Select(a => a.Title).Should().Equal("Makale 3", "Makale 2");
    }

    [Fact]
    public async Task GetArticles_FiltersByCategoryAndTitleAndHidesDeleted()
    {
        var (author, category) = await SignedInAuthorAsync();
        var otherCategory = await _app.CreateCategoryAsync("Diğer");
        await _app.CreateArticleAsync(author.Id, category.Id, "Merhaba Dünya");
        await _app.CreateArticleAsync(author.Id, category.Id, "Başka Bir Şey");
        await _app.CreateArticleAsync(author.Id, otherCategory.Id, "Merhaba Kategori");
        var hidden = await _app.CreateArticleAsync(author.Id, category.Id, "Merhaba Silinmiş");
        hidden.IsDeleted = true;
        await _app.Db.SaveChangesAsync();

        var byCategory = await _app.Articles.GetArticlesAsync(new ArticleQueryDto { CategoryId = category.Id });
        var bySearch = await _app.Articles.GetArticlesAsync(new ArticleQueryDto { CategoryId = category.Id, Search = " Merhaba " }); // trimmed; case sensitivity depends on the DB collation, so it is not tested here

        byCategory.Items.Select(a => a.Title).Should().BeEquivalentTo("Merhaba Dünya", "Başka Bir Şey");
        bySearch.Items.Select(a => a.Title).Should().Equal("Merhaba Dünya");
    }
}
