using BlogAPI.Entity.Enums;
using BlogAPI.Service.Helpers.Images;
using BlogAPI.Tests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using NSubstitute;

namespace BlogAPI.Tests.Helpers;

/// <summary>Writes real files, into a throw-away folder next to the test binaries.</summary>
public class ImageHelperTests : IDisposable
{
    private readonly string _webRoot = Path.Combine(AppContext.BaseDirectory, "image-tests", Guid.NewGuid().ToString("N"));
    private readonly ImageHelper _helper;

    public ImageHelperTests()
    {
        Directory.CreateDirectory(_webRoot);
        var env = Substitute.For<IWebHostEnvironment>();
        env.WebRootPath.Returns(_webRoot);
        _helper = new ImageHelper(env);
    }

    public void Dispose() => Directory.Delete(_webRoot, recursive: true);

    private string PathOf(string fullName) => Path.Combine(_webRoot, "images", fullName);

    [Fact]
    public async Task Upload_WritesTheFileContentIntoImagesFolder()
    {
        var content = TestApp.SignatureFor(".png");

        var result = await _helper.UploadImage("Merhaba", TestApp.FakeFile("kapak.png", content: content), ImageType.Post, "article-images");

        result.FullName.Should().StartWith("article-images/Merhaba_").And.EndWith(".png");
        File.ReadAllBytes(PathOf(result.FullName)).Should().Equal(content);
    }

    [Fact]
    public async Task Upload_ManyFilesWithTheSameName_NeverOverwriteEachOther()
    {
        // Same title, uploaded as fast as possible: the old name was "<title>_<millisecond>", so these collided.
        var uploads = await Task.WhenAll(Enumerable.Range(0, 100)
            .Select(i => _helper.UploadImage("Aynı Başlık", TestApp.FakeFile("a.png", content: TestApp.SignatureFor(".png").Append((byte)i).ToArray()), ImageType.Post, "article-images")));

        uploads.Select(u => u.FullName).Should().OnlyHaveUniqueItems();
        Directory.GetFiles(Path.Combine(_webRoot, "images", "article-images")).Should().HaveCount(100);
    }

    [Theory]
    [InlineData("Çağrı Şöyle İşte!", "CagriSoyleIste")]
    [InlineData("Ünlü Öğrenci Ğ", "UnluOgrenciG")]
    [InlineData("a/b\\c:d*e?f", "abcdef")]
    [InlineData("../../etc/passwd", "etcpasswd")]
    [InlineData("kedi-köpek 2024", "kedi-kopek2024")]
    public async Task Upload_TurnsTheNameIntoASafeFileName(string name, string expectedStart)
    {
        var result = await _helper.UploadImage(name, TestApp.FakeFile(), ImageType.Post, "article-images");

        result.FullName.Should().StartWith($"article-images/{expectedStart}_");
        File.Exists(PathOf(result.FullName)).Should().BeTrue();
    }

    [Theory]
    [InlineData("!!!")]
    [InlineData("😀😀")]
    [InlineData("")]
    public async Task Upload_FallsBackToAGenericNameWhenNothingSafeIsLeft(string name)
    {
        var result = await _helper.UploadImage(name, TestApp.FakeFile(), ImageType.Post, "article-images");

        result.FullName.Should().StartWith("article-images/image_");
    }

    [Fact]
    public async Task Upload_CutsVeryLongNames()
    {
        var result = await _helper.UploadImage(new string('a', 200), TestApp.FakeFile(), ImageType.Post, "article-images");

        Path.GetFileName(result.FullName).Length.Should().BeLessThan(100);
    }

    [Theory]
    [InlineData("PHOTO.PNG", ".png")]
    [InlineData("a.b.JpEg", ".jpeg")]
    public async Task Upload_KeepsTheExtensionInLowerCase(string clientFileName, string expectedExtension)
    {
        var result = await _helper.UploadImage("x", TestApp.FakeFile(clientFileName), ImageType.Post, "article-images");

        result.FullName.Should().EndWith(expectedExtension);
    }

    [Theory]
    [InlineData(ImageType.Post, "article-images")]
    [InlineData(ImageType.User, "users-images")]
    public async Task Upload_WithoutAFolder_UsesTheFolderOfTheImageType(ImageType type, string folder)
    {
        var result = await _helper.UploadImage("x", TestApp.FakeFile(), type);

        result.FullName.Should().StartWith($"{folder}/");
    }

    [Fact]
    public async Task Delete_RemovesTheFile_AndIgnoresAMissingOne()
    {
        var result = await _helper.UploadImage("x", TestApp.FakeFile(), ImageType.Post, "article-images");

        _helper.DeleteImage(result.FullName);
        var again = () => _helper.DeleteImage(result.FullName);

        File.Exists(PathOf(result.FullName)).Should().BeFalse();
        again.Should().NotThrow();
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("article-images/../../outside.txt")]
    public void Delete_RefusesToLeaveTheImagesFolder(string imageName)
    {
        Directory.CreateDirectory(Path.Combine(_webRoot, "images"));
        var outside = Path.Combine(_webRoot, "outside.txt");
        File.WriteAllText(outside, "keep me");

        _helper.DeleteImage(imageName);

        File.Exists(outside).Should().BeTrue();
    }

    [Fact]
    public async Task Upload_WhenThereIsNoWwwrootFolder_FallsBackToContentRootWwwroot()
    {
        var contentRoot = Path.Combine(_webRoot, "content-root");
        var env = Substitute.For<IWebHostEnvironment>();
        env.WebRootPath.Returns((string?)null); // ASP.NET Core leaves it null when the wwwroot folder does not exist
        env.ContentRootPath.Returns(contentRoot);

        var result = await new ImageHelper(env).UploadImage("x", TestApp.FakeFile(), ImageType.Post, "article-images");

        File.Exists(Path.Combine(contentRoot, "wwwroot", "images", result.FullName)).Should().BeTrue();
    }
}
