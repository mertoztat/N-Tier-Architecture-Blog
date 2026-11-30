using BlogAPI.Entity.Dtos.Images;
using BlogAPI.Entity.Enums;
using Microsoft.AspNetCore.Http;

namespace BlogAPI.Service.Helpers.Images;

public interface IImageHelper
{
    /// <summary>
    /// Saves the file as "wwwroot/images/{folder}/{safe name}_{unique id}{extension}" and returns
    /// "{folder}/{file name}". The folder defaults to the one of <paramref name="imageType"/>.
    /// A new file never overwrites an existing one.
    /// </summary>
    Task<ImageUploadedDto> UploadImage(string name, IFormFile imageFile, ImageType imageType, string? folderName = null);

    /// <summary>Deletes "{folder}/{file name}" under wwwroot/images. A missing file, or a path that leads outside that folder, is ignored.</summary>
    void DeleteImage(string imageName);
}
