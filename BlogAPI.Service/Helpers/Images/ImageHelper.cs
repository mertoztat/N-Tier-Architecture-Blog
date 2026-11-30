using System.Text;
using BlogAPI.Entity.Dtos.Images;
using BlogAPI.Entity.Enums;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace BlogAPI.Service.Helpers.Images;

public class ImageHelper : IImageHelper
{
    private const string ImagesFolder = "images";
    private const string FallbackName = "image";
    private const int MaxNameLength = 50;

    private static readonly Dictionary<char, char> TurkishToAscii = new()
    {
        ['İ'] = 'I', ['ı'] = 'i', ['Ğ'] = 'G', ['ğ'] = 'g', ['Ü'] = 'U', ['ü'] = 'u',
        ['Ş'] = 'S', ['ş'] = 's', ['Ö'] = 'O', ['ö'] = 'o', ['Ç'] = 'C', ['ç'] = 'c'
    };

    // Absolute path of wwwroot/images; every file this class touches must stay inside it.
    private readonly string _imagesRoot;

    public ImageHelper(IWebHostEnvironment environment)
    {
        // WebRootPath is null when the wwwroot folder does not exist yet.
        var webRoot = environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot");
        _imagesRoot = Path.GetFullPath(Path.Combine(webRoot, ImagesFolder));
    }

    public async Task<ImageUploadedDto> UploadImage(string name, IFormFile imageFile, ImageType imageType, string? folderName = null)
    {
        folderName ??= imageType == ImageType.Post ? ImageFolders.Articles : ImageFolders.Users;
        var folderPath = ResolveInsideImagesRoot(folderName)
                         ?? throw new ArgumentException("The folder must be inside the images folder.", nameof(folderName));
        Directory.CreateDirectory(folderPath);

        var extension = Path.GetExtension(imageFile.FileName).ToLowerInvariant();
        var fileName = $"{ToSafeName(name)}_{Guid.NewGuid():N}{extension}";

        // CreateNew: if a file with this name somehow exists, fail instead of silently overwriting it.
        await using var stream = new FileStream(Path.Combine(folderPath, fileName), FileMode.CreateNew,
            FileAccess.Write, FileShare.None, bufferSize: 81920, useAsync: true);
        await imageFile.CopyToAsync(stream);

        return new ImageUploadedDto { FullName = $"{folderName}/{fileName}" };
    }

    public void DeleteImage(string imageName)
    {
        var path = ResolveInsideImagesRoot(imageName);
        if (path is not null && File.Exists(path))
        {
            File.Delete(path);
        }
    }

    /// <summary>The absolute path of <paramref name="relativePath"/>, or null if it points outside wwwroot/images.</summary>
    private string? ResolveInsideImagesRoot(string relativePath)
    {
        var fullPath = Path.GetFullPath(Path.Combine(_imagesRoot, relativePath));
        return fullPath.StartsWith(_imagesRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? fullPath : null;
    }

    /// <summary>Turkish letters become ASCII, everything except letters, digits and '-' is dropped.</summary>
    private static string ToSafeName(string? name)
    {
        var safe = new StringBuilder();
        foreach (var original in name ?? string.Empty)
        {
            var c = TurkishToAscii.GetValueOrDefault(original, original);
            if (char.IsAsciiLetterOrDigit(c) || c == '-')
            {
                safe.Append(c);
            }
        }

        var result = safe.ToString().Trim('-');
        if (result.Length > MaxNameLength)
        {
            result = result[..MaxNameLength].TrimEnd('-');
        }

        return result.Length > 0 ? result : FallbackName;
    }
}
