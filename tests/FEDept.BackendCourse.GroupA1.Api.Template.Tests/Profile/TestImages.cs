using System.Buffers.Binary;
using System.Text;
using SkiaSharp;

namespace FEDept.BackendCourse.GroupA1.Api.Template.Tests.Profile;

/// <summary>Images for photo tests: the top-left quarter is blue, the rest red.</summary>
public static class TestImages
{
    public static byte[] Png(int width, int height) => Encode(width, height, SKEncodedImageFormat.Png);

    public static byte[] Jpeg(int width, int height) => Encode(width, height, SKEncodedImageFormat.Jpeg);

    public static byte[] Webp(int width, int height) => Encode(width, height, SKEncodedImageFormat.Webp);

    /// <summary>A JPEG with an EXIF APP1 segment that holds only the orientation tag.</summary>
    public static byte[] JpegWithOrientation(int width, int height, ushort orientation)
    {
        var jpeg = Jpeg(width, height);
        var exif = new byte[36];
        exif[0] = 0xFF;
        exif[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(exif.AsSpan(2), 34);
        "Exif\0\0MM\0*"u8.CopyTo(exif.AsSpan(4));
        BinaryPrimitives.WriteUInt32BigEndian(exif.AsSpan(14), 8);
        BinaryPrimitives.WriteUInt16BigEndian(exif.AsSpan(18), 1);
        BinaryPrimitives.WriteUInt16BigEndian(exif.AsSpan(20), 0x0112);
        BinaryPrimitives.WriteUInt16BigEndian(exif.AsSpan(22), 3);
        BinaryPrimitives.WriteUInt32BigEndian(exif.AsSpan(24), 1);
        BinaryPrimitives.WriteUInt16BigEndian(exif.AsSpan(28), orientation);
        return [.. jpeg[..2], .. exif, .. jpeg[2..]];
    }

    /// <summary>A two-frame animated WebP built from frames Skia encodes.</summary>
    public static byte[] AnimatedWebp(int width, int height)
    {
        var frame = Encode(width, height, SKEncodedImageFormat.Webp)[12..];
        var header = new byte[16];
        WriteUInt24(header, 6, width - 1);
        WriteUInt24(header, 9, height - 1);
        WriteUInt24(header, 12, 100);
        var vp8x = new byte[10];
        vp8x[0] = 0x02;
        WriteUInt24(vp8x, 4, width - 1);
        WriteUInt24(vp8x, 7, height - 1);
        byte[] chunks = [.. Chunk("VP8X", vp8x), .. Chunk("ANIM", new byte[6]), .. Chunk("ANMF", [.. header, .. frame]), .. Chunk("ANMF", [.. header, .. frame])];
        var size = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)(4 + chunks.Length));
        return [.. "RIFF"u8, .. size, .. "WEBP"u8, .. chunks];
    }

    public static (int Width, int Height) SizeOf(byte[] image)
    {
        using var codec = SKCodec.Create(SKData.CreateCopy(image));
        return (codec.Info.Width, codec.Info.Height);
    }

    /// <summary>The color at a relative position of the decoded image.</summary>
    public static SKColor ColorAt(byte[] image, double x, double y)
    {
        using var bitmap = SKBitmap.Decode(image);
        return bitmap.GetPixel((int)(bitmap.Width * x), (int)(bitmap.Height * y));
    }

    public static MultipartFormDataContent Form(byte[] content, string contentType, string name = "file", string fileName = "photo.bin")
    {
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        return new MultipartFormDataContent { { file, name, fileName } };
    }

    private static byte[] Encode(int width, int height, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Red);
            using var paint = new SKPaint { Color = SKColors.Blue };
            canvas.DrawRect(0, 0, width / 2f, height / 2f, paint);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    private static byte[] Chunk(string fourCc, byte[] payload)
    {
        var size = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)payload.Length);
        return [.. Encoding.ASCII.GetBytes(fourCc), .. size, .. payload, .. payload.Length % 2 == 1 ? new byte[1] : []];
    }

    private static void WriteUInt24(byte[] buffer, int offset, int value)
    {
        buffer[offset] = (byte)value;
        buffer[offset + 1] = (byte)(value >> 8);
        buffer[offset + 2] = (byte)(value >> 16);
    }
}
