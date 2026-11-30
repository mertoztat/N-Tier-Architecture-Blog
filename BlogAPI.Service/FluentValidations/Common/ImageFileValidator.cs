using BlogAPI.Service.Helpers.Images;
using FluentValidation;
using Microsoft.AspNetCore.Http;

namespace BlogAPI.Service.FluentValidations.Common;

// Shared by the article and profile photo validators.
public class ImageFileValidator : AbstractValidator<IFormFile>
{
    private const long MaxPhotoBytes = 5 * 1024 * 1024; // 5 MB
    private static readonly string[] AllowedContentTypes = { "image/jpeg", "image/png", "image/webp" };

    public ImageFileValidator()
    {
        RuleFor(x => x.Length)
            .GreaterThan(0).WithMessage("Görsel dosyası boş olamaz.")
            .LessThanOrEqualTo(MaxPhotoBytes).WithMessage("Görsel boyutu en fazla 5 MB olabilir.");

        RuleFor(x => x.FileName)
            .Must(name => ImageSignature.FromFileName(name) is not null)
            .WithMessage("Görsel yalnızca .jpg, .jpeg, .png veya .webp olabilir.");

        RuleFor(x => x.ContentType)
            .Must(t => AllowedContentTypes.Contains(t.ToLowerInvariant()))
            .WithMessage("Geçersiz görsel türü.");

        // The extension and Content-Type are claimed by the client; the first bytes of the file are the proof.
        // Skipped when the extension or size is already reported above, so the user sees one clear message.
        RuleFor(x => x)
            .MustAsync(ContentMatchesExtensionAsync)
            .WithMessage("Dosya içeriği seçilen görsel türüyle uyuşmuyor.")
            .When(x => x.Length > 0 && ImageSignature.FromFileName(x.FileName) is not null);
    }

    private static async Task<bool> ContentMatchesExtensionAsync(IFormFile file, CancellationToken cancellationToken)
    {
        await using var stream = file.OpenReadStream();
        return await ImageSignature.DetectAsync(stream, cancellationToken) == ImageSignature.FromFileName(file.FileName);
    }
}
