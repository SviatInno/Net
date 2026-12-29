using System.Text;
using FEDept.BackendCourse.GroupA1.Api.Template.Features.Profile.Photos;
using SkiaSharp;
using Xunit;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Profile;

public sealed class PhotoProcessorTests
{
    private static readonly SkiaPhotoProcessor Processor = new();

    private static byte[] Ok(byte[] content, string contentType)
    {
        var result = Processor.Normalize(content, contentType);
        Assert.Null(result.Problem);
        return result.Value!;
    }

    private static string Code(byte[] content, string contentType) => Processor.Normalize(content, contentType).Problem!.Code;

    [Theory]
    [InlineData("image/png")]
    [InlineData("image/jpeg")]
    [InlineData("image/webp")]
    [InlineData("IMAGE/PNG; charset=x")]
    public void SupportedFormats_BecomeWebp(string contentType)
    {
        var input = contentType.ToLowerInvariant() switch
        {
            var t when t.StartsWith("image/png") => TestImages.Png(200, 100),
            "image/jpeg" => TestImages.Jpeg(200, 100),
            _ => TestImages.Webp(200, 100),
        };

        var output = Ok(input, contentType);

        Assert.Equal(SKEncodedImageFormat.Webp, SkiaPhotoProcessor.Sniff(output));
        Assert.Equal((200, 100), TestImages.SizeOf(output));
    }

    [Fact]
    public void LargeImage_IsShrunkIntoTheBox_KeepingProportions() =>
        Assert.Equal((1024, 512), TestImages.SizeOf(Ok(TestImages.Png(4000, 2000), "image/png")));

    [Fact]
    public void SmallImage_IsNotEnlarged() =>
        Assert.Equal((64, 64), TestImages.SizeOf(Ok(TestImages.Png(64, 64), "image/png")));

    [Fact]
    public void ExifOrientation_IsApplied_AndMetadataIsDropped()
    {
        // Orientation 6: the stored image must be rotated 90° clockwise for display.
        var input = TestImages.JpegWithOrientation(200, 100, 6);

        var output = Ok(input, "image/jpeg");

        Assert.Equal((100, 200), TestImages.SizeOf(output));
        // The blue top-left quarter of the stored image ends up in the top-right corner.
        Assert.True(TestImages.ColorAt(output, 0.75, 0.25).Blue > 200);
        Assert.True(TestImages.ColorAt(output, 0.25, 0.25).Red > 200);
        var text = Encoding.ASCII.GetString(output);
        Assert.DoesNotContain("EXIF", text);
        Assert.DoesNotContain("Exif", text);
        Assert.DoesNotContain("XMP ", text);
        Assert.DoesNotContain("ICCP", text);
    }

    [Theory]
    [InlineData(1, 200, 100, 0.25, 0.25)]
    [InlineData(2, 200, 100, 0.75, 0.25)]
    [InlineData(3, 200, 100, 0.75, 0.75)]
    [InlineData(4, 200, 100, 0.25, 0.75)]
    [InlineData(5, 100, 200, 0.25, 0.25)]
    [InlineData(6, 100, 200, 0.75, 0.25)]
    [InlineData(7, 100, 200, 0.75, 0.75)]
    [InlineData(8, 100, 200, 0.25, 0.75)]
    public void EveryExifOrientation_PutsTheBlueCornerWhereItIsDisplayed(ushort orientation, int width, int height, double blueX, double blueY)
    {
        var output = Ok(TestImages.JpegWithOrientation(200, 100, orientation), "image/jpeg");

        Assert.Equal((width, height), TestImages.SizeOf(output));
        Assert.True(TestImages.ColorAt(output, blueX, blueY).Blue > 200);
        Assert.True(TestImages.ColorAt(output, 1 - blueX, 1 - blueY).Red > 200);
    }

    [Theory]
    [InlineData("image/gif")]
    [InlineData("text/plain")]
    [InlineData(null)]
    [InlineData("image/jpeg")]
    public void WrongOrMismatchedType_Is415(string? contentType) =>
        Assert.Equal("unsupported_media_type", Code(TestImages.Png(100, 100), contentType!));

    [Fact]
    public void UnknownSignature_Is415() =>
        Assert.Equal("unsupported_media_type", Code("GIF89a not really"u8.ToArray(), "image/png"));

    [Fact]
    public void DamagedImage_Is400()
    {
        var png = TestImages.Png(300, 300);

        Assert.Equal("invalid_image", Code(png[..(png.Length / 2)], "image/png"));
        Assert.Equal("invalid_image", Code([.. png[..16], .. new byte[200]], "image/png"));
    }

    [Theory]
    [InlineData(63, 100)]
    [InlineData(100, 63)]
    [InlineData(4097, 100)]
    public void OutOfRangeSize_Is400(int width, int height) =>
        Assert.Equal("invalid_image", Code(TestImages.Png(width, height), "image/png"));

    [Fact]
    public void AnimatedImage_Is400() =>
        Assert.Equal("invalid_image", Code(TestImages.AnimatedWebp(100, 100), "image/webp"));
}
