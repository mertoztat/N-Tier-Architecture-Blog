using BlogAPI.Entity.Dtos.Articles;
using BlogAPI.Entity.Dtos.Category;
using BlogAPI.Entity.Dtos.Profile;
using BlogAPI.Entity.Dtos.Users;
using BlogAPI.Service.FluentValidations.Articles;
using BlogAPI.Service.FluentValidations.Categories;
using BlogAPI.Service.FluentValidations.Common;
using BlogAPI.Service.FluentValidations.Profile;
using BlogAPI.Service.FluentValidations.Users;
using BlogAPI.Tests.Infrastructure;
using FluentAssertions;
using FluentValidation.TestHelper;

namespace BlogAPI.Tests.Validators;

public class ImageFileValidatorTests
{
    private readonly ImageFileValidator _validator = new();

    [Theory]
    [InlineData("a.jpg", "image/jpeg")]
    [InlineData("a.JPEG", "image/jpeg")]
    [InlineData("a.png", "image/png")]
    [InlineData("a.webp", "image/webp")]
    public async Task AllowedImages_AreValid(string name, string contentType)
        => (await _validator.TestValidateAsync(TestApp.FakeFile(name, contentType))).ShouldNotHaveAnyValidationErrors();

    [Theory]
    [InlineData("a.gif")]
    [InlineData("a.pdf")]
    [InlineData("a.exe")]
    [InlineData("noextension")]
    [InlineData("a.png.exe")]
    public async Task OtherExtensions_AreRejected(string name)
        => (await _validator.TestValidateAsync(TestApp.FakeFile(name, "image/png"))).ShouldHaveValidationErrorFor(f => f.FileName);

    [Fact]
    public async Task OtherContentTypes_AreRejected()
        => (await _validator.TestValidateAsync(TestApp.FakeFile("a.png", "application/pdf"))).ShouldHaveValidationErrorFor(f => f.ContentType);

    // ---- content check (magic bytes): the extension and Content-Type come from the client and can lie ----

    [Theory]
    [InlineData("a.jpg")]
    [InlineData("a.jpeg")]
    [InlineData("a.png")]
    [InlineData("a.webp")]
    public async Task RealFileSignatures_AreAccepted(string name)
        => (await _validator.TestValidateAsync(TestApp.FakeFile(name, "image/png", content: TestApp.SignatureFor(name)))).ShouldNotHaveAnyValidationErrors();

    [Theory]
    [InlineData("a.png", ".jpg")]  // a jpeg renamed to .png
    [InlineData("a.jpg", ".png")]  // a png renamed to .jpg
    [InlineData("a.webp", ".png")]
    [InlineData("a.png", ".webp")]
    [InlineData("a.png", ".txt")]  // not an image at all
    public async Task ContentThatDoesNotMatchTheExtension_IsRejected(string name, string actualExtension)
    {
        var file = TestApp.FakeFile(name, "image/png", content: TestApp.SignatureFor(actualExtension));

        var result = await _validator.TestValidateAsync(file);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.ErrorMessage == "Dosya içeriği seçilen görsel türüyle uyuşmuyor.");
    }

    [Fact]
    public async Task AScriptRenamedToPng_IsRejected()
    {
        var file = TestApp.FakeFile("evil.png", "image/png", content: "<script>alert(1)</script>"u8.ToArray());

        (await _validator.TestValidateAsync(file)).IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task ARiffFileThatIsNotWebp_IsRejected()
    {
        var wav = new byte[32];
        "RIFF"u8.CopyTo(wav);
        "WAVE"u8.CopyTo(wav.AsSpan(8));

        (await _validator.TestValidateAsync(TestApp.FakeFile("a.webp", "image/webp", content: wav))).IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task ATooShortFile_IsRejectedWithoutCrashing()
        => (await _validator.TestValidateAsync(TestApp.FakeFile("a.png", "image/png", content: new byte[] { 0x89, 0x50 }))).IsValid.Should().BeFalse();

    [Fact]
    public async Task EmptyFile_IsRejected()
        => (await _validator.TestValidateAsync(TestApp.FakeFile(length: 0))).ShouldHaveValidationErrorFor(f => f.Length);

    [Fact]
    public async Task FiveMegabytes_IsTheLimit()
    {
        (await _validator.TestValidateAsync(TestApp.FakeFile(length: 5 * 1024 * 1024))).ShouldNotHaveAnyValidationErrors();
        (await _validator.TestValidateAsync(TestApp.FakeFile(length: 5 * 1024 * 1024 + 1))).ShouldHaveValidationErrorFor(f => f.Length)
            .WithErrorMessage("Görsel boyutu en fazla 5 MB olabilir.");
    }
}

public class ArticleValidatorTests
{
    [Fact]
    public async Task Add_WithoutAPhoto_IsValid()
        => (await new ArticleAddDtoValidator().TestValidateAsync(new ArticleAddDto { Title = "T", Content = "C", CategoryId = Guid.NewGuid() }))
            .ShouldNotHaveAnyValidationErrors();

    [Fact]
    public async Task Add_RequiresTitleContentAndCategory_AndLimitsTheTitle()
    {
        var validator = new ArticleAddDtoValidator();

        var result = await validator.TestValidateAsync(new ArticleAddDto());
        result.ShouldHaveValidationErrorFor(x => x.Title);
        result.ShouldHaveValidationErrorFor(x => x.Content);
        result.ShouldHaveValidationErrorFor(x => x.CategoryId);

        (await validator.TestValidateAsync(new ArticleAddDto { Title = new string('a', 201), Content = "C", CategoryId = Guid.NewGuid() }))
            .ShouldHaveValidationErrorFor(x => x.Title);
    }

    [Fact]
    public async Task Add_ChecksThePhotoWhenOneIsSent()
        => (await new ArticleAddDtoValidator()
            .TestValidateAsync(new ArticleAddDto { Title = "T", Content = "C", CategoryId = Guid.NewGuid(), Photo = TestApp.FakeFile("a.gif", "image/gif") }))
            .IsValid.Should().BeFalse();

    [Fact]
    public async Task Update_PhotoIsOptionalButChecked()
    {
        var validator = new ArticleUpdateDtoValidator();
        var valid = new ArticleUpdateDto { Title = "T", Content = "C", CategoryId = Guid.NewGuid() };

        (await validator.TestValidateAsync(valid)).ShouldNotHaveAnyValidationErrors();

        valid.Photo = TestApp.FakeFile("a.exe", "application/octet-stream");
        (await validator.TestValidateAsync(valid)).IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData(0, 10, false)]
    [InlineData(-1, 10, false)]
    [InlineData(1, 0, false)]
    [InlineData(1, 51, false)]
    [InlineData(1, 1, true)]
    [InlineData(1, 50, true)]
    [InlineData(999, 10, true)]
    public void Query_ValidatesPageAndPageSize(int page, int pageSize, bool valid)
    {
        var result = new ArticleQueryDtoValidator().TestValidate(new ArticleQueryDto { Page = page, PageSize = pageSize });

        result.IsValid.Should().Be(valid);
    }

    [Fact]
    public void Query_LimitsTheSearchLength()
    {
        var validator = new ArticleQueryDtoValidator();

        validator.TestValidate(new ArticleQueryDto { Search = new string('a', 100) }).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(new ArticleQueryDto { Search = new string('a', 101) }).ShouldHaveValidationErrorFor(x => x.Search);
    }
}

public class CategoryValidatorTests
{
    [Fact]
    public void Name_IsRequiredAndLimitedTo100Characters()
    {
        var add = new CategoryAddDtoValidator();
        var update = new CategoryUpdateDtoValidator();

        add.TestValidate(new CategoryAddDto { Name = "" }).ShouldHaveValidationErrorFor(x => x.Name);
        add.TestValidate(new CategoryAddDto { Name = new string('a', 101) }).ShouldHaveValidationErrorFor(x => x.Name);
        add.TestValidate(new CategoryAddDto { Name = new string('a', 100) }).ShouldNotHaveAnyValidationErrors();
        update.TestValidate(new CategoryUpdateDto { Name = " " }).ShouldHaveValidationErrorFor(x => x.Name);
        update.TestValidate(new CategoryUpdateDto { Name = "Spor" }).ShouldNotHaveAnyValidationErrors();
    }
}

public class UserValidatorTests
{
    private static UserAddDto Valid() => new()
        { FirstName = "Ali", LastName = "Veli", Email = "ali@test.com", Password = "Test123", Roles = new List<string> { "User" } };

    [Fact]
    public void ValidUser_Passes()
        => new UserAddDtoValidator().TestValidate(Valid()).ShouldNotHaveAnyValidationErrors();

    [Theory]
    [InlineData("")]
    [InlineData("not-an-email")]
    public void Email_MustBeValid(string email)
    {
        var dto = Valid();
        dto.Email = email;

        new UserAddDtoValidator().TestValidate(dto).ShouldHaveValidationErrorFor(x => x.Email);
    }

    [Theory]
    [InlineData("")]
    [InlineData("a1")]       // too short
    [InlineData("abcdefgh")] // no digit
    public void Password_FollowsTheIdentityRules(string password)
    {
        var dto = Valid();
        dto.Password = password;

        new UserAddDtoValidator().TestValidate(dto).ShouldHaveValidationErrorFor(x => x.Password);
    }

    [Fact]
    public void BlankRoleNames_AreRejected()
    {
        var dto = Valid();
        dto.Roles = new List<string> { "User", " " };

        new UserAddDtoValidator().TestValidate(dto).IsValid.Should().BeFalse();
    }

    [Fact]
    public void Query_ValidatesPaging()
    {
        var validator = new UserQueryDtoValidator();

        validator.TestValidate(new UserQueryDto { Page = 0 }).ShouldHaveValidationErrorFor(x => x.Page);
        validator.TestValidate(new UserQueryDto { PageSize = 51 }).ShouldHaveValidationErrorFor(x => x.PageSize);
        validator.TestValidate(new UserQueryDto()).ShouldNotHaveAnyValidationErrors();
    }
}

public class ProfileValidatorTests
{
    [Fact]
    public void ChangePassword_NewPasswordMustFollowTheRulesAndDiffer()
    {
        var validator = new ChangePasswordDtoValidator();

        validator.TestValidate(new ChangePasswordDto { CurrentPassword = "Old123", NewPassword = "New4567" }).ShouldNotHaveAnyValidationErrors();
        validator.TestValidate(new ChangePasswordDto { CurrentPassword = "", NewPassword = "New4567" }).ShouldHaveValidationErrorFor(x => x.CurrentPassword);
        validator.TestValidate(new ChangePasswordDto { CurrentPassword = "Old123", NewPassword = "short" }).ShouldHaveValidationErrorFor(x => x.NewPassword);
        validator.TestValidate(new ChangePasswordDto { CurrentPassword = "Old123", NewPassword = "nodigits" }).ShouldHaveValidationErrorFor(x => x.NewPassword);
        validator.TestValidate(new ChangePasswordDto { CurrentPassword = "Same123", NewPassword = "Same123" })
            .ShouldHaveValidationErrorFor(x => x.NewPassword).WithErrorMessage("'Yeni şifre' mevcut şifreyle aynı olamaz.");
    }

    [Fact]
    public async Task Photo_IsRequiredAndChecked()
    {
        var validator = new ProfilePhotoDtoValidator();

        (await validator.TestValidateAsync(new ProfilePhotoDto { Photo = null })).ShouldHaveValidationErrorFor(x => x.Photo);
        (await validator.TestValidateAsync(new ProfilePhotoDto { Photo = TestApp.FakeFile("a.gif", "image/gif") })).IsValid.Should().BeFalse();
        (await validator.TestValidateAsync(new ProfilePhotoDto { Photo = TestApp.FakeFile("a.png", "image/png", content: "<html>"u8.ToArray()) })).IsValid.Should().BeFalse();
        (await validator.TestValidateAsync(new ProfilePhotoDto { Photo = TestApp.FakeFile() })).ShouldNotHaveAnyValidationErrors();
    }
}
