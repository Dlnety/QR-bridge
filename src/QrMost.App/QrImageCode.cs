using SkiaSharp;
using ZXing;
using ZXing.Common;
using ZXing.QrCode;

namespace QrMost.App;

public static class QrImageCode
{
    internal static BitMatrix MakeMatrix(string text) =>
        new QRCodeWriter().encode(text, BarcodeFormat.QR_CODE, 1, 1);

    public static byte[] Draw(string text) => Draw(MakeMatrix(text));

    internal static byte[] Draw(BitMatrix matrix)
    {
        const int scale = 24;
        int size = matrix.Width * scale;
        using var bitmap = new SKBitmap(size, size);
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Color = SKColors.Black };
        canvas.Clear(SKColors.White);
        for (int y = 0; y < matrix.Height; y++)
        {
            for (int x = 0; x < matrix.Width; x++)
            {
                if (matrix[x, y])
                    canvas.DrawRect(x * scale, y * scale, scale, scale, paint);
            }
        }

        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    public static string? Read(Stream input)
    {
        // Некоторые системные диалоги возвращают поток без поддержки перемотки.
        using var copy = new MemoryStream();
        byte[] buffer = new byte[8192];
        int count;
        while ((count = input.Read(buffer)) > 0)
        {
            if (copy.Length + count > 32 * 1024 * 1024)
                throw new InvalidDataException("Изображение QR слишком большое.");
            copy.Write(buffer, 0, count);
        }

        copy.Position = 0;
        using var codec = SKCodec.Create(copy);
        if (codec is null || (long)codec.Info.Width * codec.Info.Height > 36_000_000)
            throw new InvalidDataException("Не удалось прочитать изображение QR.");

        using var source = SKBitmap.Decode(codec);
        if (source is null)
            throw new InvalidDataException("Не удалось прочитать изображение QR.");

        using var bitmap = new SKBitmap(source.Width, source.Height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        canvas.DrawBitmap(source, 0, 0);
        return MakeReader().Decode(bitmap.Bytes, bitmap.Width, bitmap.Height,
            RGBLuminanceSource.BitmapFormat.BGRA32)?.Text;
    }

    public static string? ReadCamera(byte[] pixels, int width, int height)
    {
        if (width <= 0 || height <= 0 || (long)width * height > pixels.Length)
            return null;

        var image = new PlanarYUVLuminanceSource(pixels, width, height, 0, 0, width, height, false);
        return MakeReader().Decode(image)?.Text;
    }

    private static BarcodeReaderGeneric MakeReader() => new()
    {
        AutoRotate = true,
        Options = new DecodingOptions { PossibleFormats = [BarcodeFormat.QR_CODE], TryHarder = true }
    };
}

