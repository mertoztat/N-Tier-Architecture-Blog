namespace BlogAPI.Service.Helpers.Images;

public enum ImageFormat
{
    Jpeg,
    Png,
    Webp
}

/// <summary>
/// Recognises an image by its first bytes (its "magic bytes") instead of trusting the file name or the
/// Content-Type header, which both come from the client and can say anything.
/// </summary>
public static class ImageSignature
{
    private const int HeaderLength = 12; // enough for every supported format (WebP needs 12)

    /// <summary>The format the file name claims, or null for an extension that is not a supported image.</summary>
    public static ImageFormat? FromFileName(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() switch
        {
            ".jpg" or ".jpeg" => ImageFormat.Jpeg,
            ".png" => ImageFormat.Png,
            ".webp" => ImageFormat.Webp,
            _ => null
        };

    /// <summary>The format the content really is, or null when it is not a supported image.</summary>
    public static async Task<ImageFormat?> DetectAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        var header = new byte[HeaderLength];
        var read = await stream.ReadAtLeastAsync(header, HeaderLength, throwOnEndOfStream: false, cancellationToken);

        return Detect(header.AsSpan(0, read));
    }

    public static ImageFormat? Detect(ReadOnlySpan<byte> header)
    {
        // JPEG: FF D8 FF
        if (header.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }))
            return ImageFormat.Jpeg;

        // PNG: 89 50 4E 47 0D 0A 1A 0A
        if (header.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
            return ImageFormat.Png;

        // WebP: "RIFF" <4 bytes size> "WEBP" (other RIFF files, e.g. WAV, share the first 4 bytes)
        if (header.Length >= 12 && header[..4].SequenceEqual("RIFF"u8) && header.Slice(8, 4).SequenceEqual("WEBP"u8))
            return ImageFormat.Webp;

        return null;
    }
}
