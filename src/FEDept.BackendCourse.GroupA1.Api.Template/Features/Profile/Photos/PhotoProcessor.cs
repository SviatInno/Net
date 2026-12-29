using FEDept.BackendCourse.GroupA1.Api.Template.Infrastructure;
using SkiaSharp;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;

public interface IPhotoProcessor
{
    /// <summary>A normalized WebP: oriented, at most 1024×1024, no metadata, at most 2 MiB.</summary>
    ApiResult<byte[]> Normalize(ReadOnlySpan<byte> content, string? declaredContentType);
}

/// <summary>
/// Accepts one still JPEG, PNG or WebP of 64–4096 px per side whose declared type, signature and
/// decoder agree. Applies EXIF orientation, shrinks (never enlarges) to fit 1024×1024 and re-encodes
/// as WebP; re-encoding drops EXIF, XMP and ICC data.
/// </summary>
public sealed class SkiaPhotoProcessor : IPhotoProcessor
{
    public const int MinSide = 64;
    public const int MaxSide = 4096;
    public const int MaxOutputSide = 1024;
    public const int MaxOutputBytes = 2 * 1024 * 1024;
    private static readonly int[] Qualities = [90, 80, 70, 60, 50];

    private static readonly Dictionary<string, SKEncodedImageFormat> Supported = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/jpeg"] = SKEncodedImageFormat.Jpeg,
        ["image/png"] = SKEncodedImageFormat.Png,
        ["image/webp"] = SKEncodedImageFormat.Webp,
    };

    public ApiResult<byte[]> Normalize(ReadOnlySpan<byte> content, string? declaredContentType)
    {
        var declared = declaredContentType?.Split(';')[0].Trim() ?? string.Empty;
        if (!Supported.TryGetValue(declared, out var format) || Sniff(content) != format)
        {
            return ApiProblem.UnsupportedMediaType("The file must be a JPEG, PNG or WebP image whose type matches its content.");
        }

        using var data = SKData.CreateCopy(content);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat != format)
        {
            return Invalid("The image is damaged.");
        }

        if (codec.FrameCount > 1)
        {
            return Invalid("Animated images are not accepted.");
        }

        var (width, height) = (codec.Info.Width, codec.Info.Height);
        if (width is < MinSide or > MaxSide || height is < MinSide or > MaxSide)
        {
            return Invalid($"The image must be {MinSide} to {MaxSide} pixels on each side.");
        }

        // No color space: pixels are taken as they are and no ICC profile is written back.
        using var decoded = new SKBitmap(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        if (codec.GetPixels(decoded.Info, decoded.GetPixels()) != SKCodecResult.Success)
        {
            return Invalid("The image is damaged.");
        }

        using var oriented = Orient(decoded, codec.EncodedOrigin);
        using var scaled = FitInto(oriented, MaxOutputSide);
        using var image = SKImage.FromBitmap(scaled);
        foreach (var quality in Qualities)
        {
            using var encoded = image.Encode(SKEncodedImageFormat.Webp, quality);
            if (encoded is not null && encoded.Size <= MaxOutputBytes)
            {
                return encoded.ToArray();
            }
        }

        return Invalid("The image cannot be stored within 2 MiB.");
    }

    public static SKEncodedImageFormat? Sniff(ReadOnlySpan<byte> content)
    {
        if (content.StartsWith<byte>([0xFF, 0xD8, 0xFF]))
        {
            return SKEncodedImageFormat.Jpeg;
        }

        if (content.StartsWith<byte>([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return SKEncodedImageFormat.Png;
        }

        return content.Length >= 12 && content[..4].SequenceEqual("RIFF"u8) && content[8..12].SequenceEqual("WEBP"u8)
            ? SKEncodedImageFormat.Webp
            : null;
    }

    private static ApiProblem Invalid(string detail) => ApiProblem.BadRequest("invalid_image", detail);

    /// <summary>Draws the bitmap the way EXIF orientation says it should be displayed.</summary>
    private static SKBitmap Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        var (w, h) = (source.Width, source.Height);
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var result = new SKBitmap(new SKImageInfo(swap ? h : w, swap ? w : h, source.ColorType, source.AlphaType));
        using var canvas = new SKCanvas(result);
        switch (origin)
        {
            case SKEncodedOrigin.TopRight:
                canvas.Translate(w, 0);
                canvas.Scale(-1, 1);
                break;
            case SKEncodedOrigin.BottomRight:
                canvas.Translate(w, h);
                canvas.RotateDegrees(180);
                break;
            case SKEncodedOrigin.BottomLeft:
                canvas.Translate(0, h);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.LeftTop:
                canvas.Scale(-1, 1);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.RightTop:
                canvas.Translate(h, 0);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.RightBottom:
                canvas.Translate(h, w);
                canvas.Scale(1, -1);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.LeftBottom:
                canvas.Translate(0, w);
                canvas.RotateDegrees(270);
                break;
        }

        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, 0, 0, SKSamplingOptions.Default);
        return result;
    }

    private static SKBitmap FitInto(SKBitmap source, int box)
    {
        var scale = Math.Min(1.0, (double)box / Math.Max(source.Width, source.Height));
        var info = new SKImageInfo(
            Math.Max(1, (int)Math.Round(source.Width * scale)),
            Math.Max(1, (int)Math.Round(source.Height * scale)),
            source.ColorType,
            source.AlphaType);
        return source.Resize(info, new SKSamplingOptions(SKCubicResampler.Mitchell))
            ?? throw new InvalidOperationException("Resize failed.");
    }
}
