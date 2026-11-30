using BlogAPI.Service.Helpers.Images;
using BlogAPI.Tests.Infrastructure;
using FluentAssertions;

namespace BlogAPI.Tests.Helpers;

public class ImageSignatureTests
{
    [Theory]
    [InlineData(".jpg", ImageFormat.Jpeg)]
    [InlineData(".jpeg", ImageFormat.Jpeg)]
    [InlineData(".png", ImageFormat.Png)]
    [InlineData(".webp", ImageFormat.Webp)]
    public void Detect_RecognisesTheSupportedFormats(string extension, ImageFormat expected)
        => ImageSignature.Detect(TestApp.SignatureFor(extension)).Should().Be(expected);

    [Fact]
    public void Detect_ReturnsNullForEverythingElse()
    {
        ImageSignature.Detect("GIF89a......"u8).Should().BeNull();
        ImageSignature.Detect("%PDF-1.7...."u8).Should().BeNull();
        ImageSignature.Detect("MZ\x90\0\x03\0\0\0\x04\0\0\0"u8).Should().BeNull(); // a Windows executable
        ImageSignature.Detect(ReadOnlySpan<byte>.Empty).Should().BeNull();
    }

    [Fact]
    public void Detect_DoesNotTreatOtherRiffFilesAsWebp()
        => ImageSignature.Detect("RIFF\0\0\0\0WAVEfmt "u8).Should().BeNull();

    [Fact]
    public async Task DetectAsync_ReadsOnlyTheHeaderAndHandlesShortStreams()
    {
        await using var real = new MemoryStream(TestApp.SignatureFor(".png"));
        await using var tooShort = new MemoryStream(new byte[] { 0x89, 0x50 });
        await using var empty = new MemoryStream();

        (await ImageSignature.DetectAsync(real)).Should().Be(ImageFormat.Png);
        (await ImageSignature.DetectAsync(tooShort)).Should().BeNull();
        (await ImageSignature.DetectAsync(empty)).Should().BeNull();
    }

    [Theory]
    [InlineData("photo.JPG", ImageFormat.Jpeg)]
    [InlineData("a.b.png", ImageFormat.Png)]
    [InlineData("x.WebP", ImageFormat.Webp)]
    public void FromFileName_UsesTheLastExtensionCaseInsensitively(string fileName, ImageFormat expected)
        => ImageSignature.FromFileName(fileName).Should().Be(expected);

    [Theory]
    [InlineData("a.gif")]
    [InlineData("a.png.exe")]
    [InlineData("noextension")]
    [InlineData("")]
    public void FromFileName_ReturnsNullForUnsupportedNames(string fileName)
        => ImageSignature.FromFileName(fileName).Should().BeNull();
}
