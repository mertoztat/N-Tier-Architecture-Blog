using BlogAPI.Core.Exceptions;
using BlogAPI.Entity.Dtos.Profile;
using BlogAPI.Entity.Entities;
using BlogAPI.Entity.Enums;
using BlogAPI.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NSubstitute;

namespace BlogAPI.Tests.Services;

public class ProfileServiceTests : IDisposable
{
    private readonly TestApp _app = new();

    public void Dispose() => _app.Dispose();

    private async Task<AppUser> SignedInUserAsync(string email = "me@test.com")
    {
        var user = await _app.CreateUserAsync(email, "User");
        _app.SignInAs(user, "User");
        return user;
    }

    // ---------- Profile ----------

    [Fact]
    public async Task GetProfile_ReturnsMyDataRolesAndPhoto()
    {
        var user = await SignedInUserAsync();
        var image = await _app.CreateImageAsync("users-images/me_1.png");
        _app.Db.Users.Single(u => u.Id == user.Id).ImageId = image.Id;
        await _app.Db.SaveChangesAsync();

        var profile = await _app.Profile.GetProfileAsync();

        profile.Email.Should().Be("me@test.com");
        profile.Roles.Should().Equal("User");
        profile.ImageFileName.Should().Be("users-images/me_1.png");
    }

    [Fact]
    public async Task GetProfile_WithoutAPhoto_HasNoImageFileName()
    {
        await SignedInUserAsync();

        var profile = await _app.Profile.GetProfileAsync();

        profile.ImageFileName.Should().BeNull();
    }

    // ---------- Password ----------

    [Fact]
    public async Task ChangePassword_WithAWrongCurrentPassword_ThrowsBadRequestAndKeepsTheOldPassword()
    {
        var user = await SignedInUserAsync();

        var act = () => _app.Profile.ChangePasswordAsync(new ChangePasswordDto { CurrentPassword = "Wrong999", NewPassword = "Yeni1234" });

        await act.Should().ThrowAsync<BadRequestException>().WithMessage("Mevcut şifre hatalı.");
        var userManager = _app.Get<UserManager<AppUser>>();
        (await userManager.CheckPasswordAsync(user, TestApp.Password)).Should().BeTrue();
    }

    [Fact]
    public async Task ChangePassword_WithAWeakNewPassword_ThrowsBadRequest()
    {
        await SignedInUserAsync();

        var act = () => _app.Profile.ChangePasswordAsync(new ChangePasswordDto { CurrentPassword = TestApp.Password, NewPassword = "abcdef" });

        await act.Should().ThrowAsync<BadRequestException>();
    }

    [Fact]
    public async Task ChangePassword_SetsTheNewPassword_AndRevokesOnlyMyActiveRefreshTokens()
    {
        var user = await SignedInUserAsync();
        var someoneElse = await _app.CreateUserAsync("other@test.com", "User");
        var now = DateTime.UtcNow;
        RefreshToken Token(Guid userId, string hash, DateTime expires, DateTime? revoked = null) => new()
            { Id = Guid.NewGuid(), UserId = userId, TokenHash = hash, CreatedAt = now, ExpiresAt = expires, RevokedAt = revoked };
        var alreadyRevokedAt = now.AddDays(-1);
        _app.Db.RefreshTokens.AddRange(
            Token(user.Id, "mine-1", now.AddDays(5)),
            Token(user.Id, "mine-2", now.AddDays(5)),
            Token(user.Id, "mine-old", now.AddDays(5), alreadyRevokedAt),
            Token(someoneElse.Id, "theirs", now.AddDays(5)));
        await _app.Db.SaveChangesAsync();
        _app.Db.ChangeTracker.Clear(); // the real request starts with an empty change tracker

        await _app.Profile.ChangePasswordAsync(new ChangePasswordDto { CurrentPassword = TestApp.Password, NewPassword = "Yeni1234" });

        var userManager = _app.Get<UserManager<AppUser>>();
        var reloaded = (await userManager.FindByIdAsync(user.Id.ToString()))!; // our `user` is a stale copy after the clear
        (await userManager.CheckPasswordAsync(reloaded, "Yeni1234")).Should().BeTrue();
        (await userManager.CheckPasswordAsync(reloaded, TestApp.Password)).Should().BeFalse();
        var tokens = _app.Db.RefreshTokens.AsNoTracking().ToList();
        tokens.Where(t => t.TokenHash is "mine-1" or "mine-2").Should().OnlyContain(t => t.RevokedAt != null);
        tokens.Single(t => t.TokenHash == "mine-old").RevokedAt.Should().Be(alreadyRevokedAt); // untouched
        tokens.Single(t => t.TokenHash == "theirs").RevokedAt.Should().BeNull();
    }

    // ---------- Photo ----------

    [Fact]
    public async Task UpdatePhoto_FirstPhoto_UploadsToTheUsersFolderAndLinksIt()
    {
        var user = await SignedInUserAsync();
        var photo = TestApp.FakeFile("ben.png", "image/png");

        var profile = await _app.Profile.UpdatePhotoAsync(new ProfilePhotoDto { Photo = photo });

        var expectedName = $"users-images/{user.Id:N}_new.png";
        profile.ImageFileName.Should().Be(expectedName);
        await _app.Images.Received(1).UploadImage(user.Id.ToString("N"), photo, ImageType.User, "users-images");
        _app.Images.DidNotReceiveWithAnyArgs().DeleteImage(default!);
        var stored = _app.Db.Users.AsNoTracking().Include(u => u.Image).Single(u => u.Id == user.Id);
        stored.Image!.FileName.Should().Be(expectedName);
        stored.Image.FileType.Should().Be("image/png");
    }

    [Fact]
    public async Task UpdatePhoto_ReplacingAnUploadedPhoto_DeletesTheOldFileAfterSaving()
    {
        var user = await SignedInUserAsync();
        var old = await _app.CreateImageAsync("users-images/old_1.png");
        _app.Db.Users.Single(u => u.Id == user.Id).ImageId = old.Id;
        await _app.Db.SaveChangesAsync();

        await _app.Profile.UpdatePhotoAsync(new ProfilePhotoDto { Photo = TestApp.FakeFile() });

        _app.Images.Received(1).DeleteImage("users-images/old_1.png");
        _app.Db.Images.AsNoTracking().Single(i => i.Id == old.Id).IsDeleted.Should().BeTrue();
        _app.Db.Users.AsNoTracking().Single(u => u.Id == user.Id).ImageId.Should().NotBe(old.Id);
    }

    [Fact]
    public async Task UpdatePhoto_NeverDeletesSeedImagesOrImagesAnotherUserShares()
    {
        var seedUser = await SignedInUserAsync("seed@test.com");
        var seedImage = await _app.CreateImageAsync("SuperAdminImage"); // not in users-images/
        _app.Db.Users.Single(u => u.Id == seedUser.Id).ImageId = seedImage.Id;
        await _app.Db.SaveChangesAsync();
        await _app.Profile.UpdatePhotoAsync(new ProfilePhotoDto { Photo = TestApp.FakeFile() });

        var sharer1 = await SignedInUserAsync("share1@test.com");
        var sharer2 = await _app.CreateUserAsync("share2@test.com", "User");
        var shared = await _app.CreateImageAsync("users-images/shared_1.png");
        _app.Db.Users.Single(u => u.Id == sharer1.Id).ImageId = shared.Id;
        _app.Db.Users.Single(u => u.Id == sharer2.Id).ImageId = shared.Id;
        await _app.Db.SaveChangesAsync();
        await _app.Profile.UpdatePhotoAsync(new ProfilePhotoDto { Photo = TestApp.FakeFile() });

        _app.Images.DidNotReceiveWithAnyArgs().DeleteImage(default!);
        _app.Db.Images.AsNoTracking().Where(i => i.Id == seedImage.Id || i.Id == shared.Id).Should().OnlyContain(i => !i.IsDeleted);
    }

    [Fact]
    public async Task UpdatePhoto_WithoutAFile_ThrowsBadRequest()
    {
        await SignedInUserAsync();

        var act = () => _app.Profile.UpdatePhotoAsync(new ProfilePhotoDto { Photo = null });

        await act.Should().ThrowAsync<BadRequestException>();
    }

    [Fact]
    public async Task RemovePhoto_ClearsTheLinkAndDeletesTheFile()
    {
        var user = await SignedInUserAsync();
        var image = await _app.CreateImageAsync("users-images/bye_1.png");
        _app.Db.Users.Single(u => u.Id == user.Id).ImageId = image.Id;
        await _app.Db.SaveChangesAsync();

        await _app.Profile.RemovePhotoAsync();

        _app.Db.Users.AsNoTracking().Single(u => u.Id == user.Id).ImageId.Should().BeNull();
        _app.Images.Received(1).DeleteImage("users-images/bye_1.png");
        (await _app.Profile.GetProfileAsync()).ImageFileName.Should().BeNull();
    }

    [Fact]
    public async Task RemovePhoto_WithoutAPhoto_DoesNothing()
    {
        await SignedInUserAsync();

        await _app.Profile.RemovePhotoAsync();

        _app.Images.DidNotReceiveWithAnyArgs().DeleteImage(default!);
    }

    [Fact]
    public async Task Profile_WithoutALoggedInUser_ThrowsInvalidOperation()
    {
        _app.CurrentUser.UserId.Returns((Guid?)null);

        var act = () => _app.Profile.GetProfileAsync();

        await act.Should().ThrowAsync<InvalidOperationException>();
    }
}
