using SkiaSharp;

namespace ratisparapi.Infrastructure.MediaProcessing;

public sealed record ImageOutput(string Path, int Width, int Height, long SizeBytes);

/// <summary>
/// Decodes JPEG/PNG/WebP, applies the EXIF orientation, resizes and re-encodes to JPEG. Re-encoding produces files without EXIF/GPS metadata.
/// Rejects decompression bombs before decoding.
/// </summary>
public static class ImageProcessor
{
    public static (int Width, int Height) ReadSize(string path)
    {
        using var codec = SKCodec.Create(path) ?? throw new MediaProcessingException("The image could not be decoded.");
        return (codec.Info.Width, codec.Info.Height);
    }

    /// <summary>Returns one JPEG per requested max dimension (longest edge), never upscaling.</summary>
    public static List<ImageOutput> Render(string input, IReadOnlyList<(int MaxDimension, string OutputPath, int Quality)> outputs, int maxMegapixels)
    {
        using var codec = SKCodec.Create(input) ?? throw new MediaProcessingException("The image could not be decoded.");
        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0 || (long)info.Width * info.Height > maxMegapixels * 1_000_000L)
            throw new MediaProcessingException("The image dimensions are too large.");

        using var decoded = SKBitmap.Decode(codec) ?? throw new MediaProcessingException("The image could not be decoded.");
        using var oriented = ApplyOrientation(decoded, codec.EncodedOrigin);

        var results = new List<ImageOutput>();
        foreach (var (maxDim, outputPath, quality) in outputs)
        {
            var scale = Math.Min(1.0, (double)maxDim / Math.Max(oriented.Width, oriented.Height));
            var w = Math.Max(1, (int)Math.Round(oriented.Width * scale));
            var h = Math.Max(1, (int)Math.Round(oriented.Height * scale));
            using var resized = scale < 1.0
                ? oriented.Resize(new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul), new SKSamplingOptions(SKCubicResampler.Mitchell))
                  ?? throw new MediaProcessingException("The image could not be resized.")
                : oriented.Copy();
            using var flattened = FlattenOnWhite(resized); // JPEG has no alpha
            using var image = SKImage.FromBitmap(flattened);
            using var data = image.Encode(SKEncodedImageFormat.Jpeg, quality) ?? throw new MediaProcessingException("The image could not be encoded.");
            using (var file = File.Create(outputPath)) data.SaveTo(file);
            results.Add(new ImageOutput(outputPath, w, h, new FileInfo(outputPath).Length));
        }
        return results;
    }

    private static SKBitmap FlattenOnWhite(SKBitmap source)
    {
        var target = new SKBitmap(new SKImageInfo(source.Width, source.Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using var canvas = new SKCanvas(target);
        canvas.Clear(SKColors.White);
        canvas.DrawBitmap(source, 0, 0);
        return target;
    }

    private static SKBitmap ApplyOrientation(SKBitmap src, SKEncodedOrigin origin)
    {
        if (origin is SKEncodedOrigin.TopLeft or SKEncodedOrigin.Default) return src.Copy();
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var dst = new SKBitmap(swap ? src.Height : src.Width, swap ? src.Width : src.Height, src.ColorType, src.AlphaType);
        using var canvas = new SKCanvas(dst);
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: canvas.Scale(-1, 1, src.Width / 2f, 0); break;
            case SKEncodedOrigin.BottomRight: canvas.RotateDegrees(180, src.Width / 2f, src.Height / 2f); break;
            case SKEncodedOrigin.BottomLeft: canvas.Scale(1, -1, 0, src.Height / 2f); break;
            case SKEncodedOrigin.LeftTop: canvas.Translate(dst.Width, 0); canvas.RotateDegrees(90); canvas.Scale(1, -1, 0, src.Height / 2f); break;
            case SKEncodedOrigin.RightTop: canvas.Translate(dst.Width, 0); canvas.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom: canvas.Translate(dst.Width, 0); canvas.RotateDegrees(90); canvas.Scale(-1, 1, src.Width / 2f, 0); break;
            case SKEncodedOrigin.LeftBottom: canvas.Translate(0, dst.Height); canvas.RotateDegrees(270); break;
        }
        canvas.DrawBitmap(src, 0, 0);
        return dst;
    }
}
