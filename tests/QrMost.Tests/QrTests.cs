using System.Net;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using QrMost.App;
using QrMost.Core;

namespace QrMost.Tests;

[TestClass]
public sealed class QrTests
{
    [TestMethod]
    public void PrintedInvitationCanBeScanned()
    {
        using var host = new PairingHost(IPAddress.Loopback);
        using var image = new MemoryStream(QrImageCode.Draw(host.Invitation.Text));
        string? text = QrImageCode.Read(image);
        Assert.IsTrue(Invitation.TryRead(text, out var invite));
        Assert.AreEqual(host.Invitation, invite);
    }

    [TestMethod]
    public void DesktopCameraCanReadABitmapFrame()
    {
        using var host = new PairingHost(IPAddress.Loopback);
        using var bitmap = SkiaSharp.SKBitmap.Decode(QrImageCode.Draw(host.Invitation.Text));
        using var frame = new MemoryStream();
        using var writer = new BinaryWriter(frame);
        int rowSize = (bitmap.Width * 3 + 3) & ~3;

        // Несжатый BMP, который камера может вернуть вместо JPEG.
        writer.Write((ushort)0x4D42);
        writer.Write(54 + rowSize * bitmap.Height);
        writer.Write(0);
        writer.Write(54);
        writer.Write(40);
        writer.Write(bitmap.Width);
        writer.Write(-bitmap.Height);
        writer.Write((ushort)1);
        writer.Write((ushort)24);
        writer.Write(new byte[24]);
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                var pixel = bitmap.GetPixel(x, y);
                writer.Write(pixel.Blue);
                writer.Write(pixel.Green);
                writer.Write(pixel.Red);
            }
            writer.Write(new byte[rowSize - bitmap.Width * 3]);
        }

        frame.Position = 0;
        Assert.AreEqual(host.Invitation.Text, QrImageCode.Read(frame));
    }

    [TestMethod]
    public void CameraNeedsOnlyTheGrayscalePartOfAFrame()
    {
        using var host = new PairingHost(IPAddress.Loopback);
        using var bitmap = SkiaSharp.SKBitmap.Decode(QrImageCode.Draw(host.Invitation.Text));
        byte[] pixels = bitmap.Pixels.Select(color => color.Red).ToArray();

        Assert.AreEqual(host.Invitation.Text, QrImageCode.ReadCamera(pixels, bitmap.Width, bitmap.Height));
    }

    [TestMethod]
    public void IncompleteCameraFrameIsIgnored()
    {
        Assert.IsNull(QrImageCode.ReadCamera(new byte[8], 640, 480));
        Assert.IsNull(QrImageCode.ReadCamera(new byte[8], 0, 480));
    }

    [TestMethod]
    public void WebsiteQrIsReadAsTextAndRejectedForPairing()
    {
        const string address = "https://example.com/pay";
        using var image = new MemoryStream(QrImageCode.Draw(address));
        string? text = QrImageCode.Read(image);
        Assert.AreEqual(address, text);
        Assert.IsFalse(Invitation.TryRead(text, out _));
    }
}

