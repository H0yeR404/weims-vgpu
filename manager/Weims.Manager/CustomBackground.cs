// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Weims.Core;

namespace Weims.Manager;

/// <summary>The user's own picture for the custom appearance, decoded, and whether it reads as a dark one.</summary>
/// <param name="Key">Names this copy of the picture, so the frosted copy made of it is made once.</param>
public sealed record CustomPicture(BitmapSource Image, bool Dark, string Key);

/// <summary>
/// The custom appearance's picture. The chosen file is checked and copied into the Manager's data folder, so that
/// moving or deleting the original changes nothing; it is decoded from memory, so the copy is never held open.
/// </summary>
public static class CustomBackground
{
    public const string FileName = "background-picture";
    /// <summary>A larger file is refused before it is read.</summary>
    public const long MaxBytes = 64L << 20;
    /// <summary>A picture is shown at most this many pixels on its longer side: more is memory spent for nothing.</summary>
    public const int MaxSide = 3840;
    public const string DialogFilter = "*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.heic;*.jxr";

    public static string PathIn(string dataDirectory) => Path.Combine(dataDirectory, FileName);

    /// <summary>The picture saved in the data folder, or null where there is none or it cannot be read.</summary>
    public static CustomPicture? Load(string? dataDirectory)
    {
        if (dataDirectory == null) return null;
        var path = PathIn(dataDirectory);
        try
        {
            if (!File.Exists(path)) return null;
            return Decode(File.ReadAllBytes(path), path + "|" + File.GetLastWriteTimeUtc(path).Ticks);
        }
        catch (Exception e) when (Unreadable(e)) { return null; }
    }

    /// <summary>
    /// Checks that <paramref name="source"/> is a picture this can show and copies it into the data folder in place of
    /// the one before. Throws InvalidDataException with a message for the user where it is not.
    /// </summary>
    public static void Import(string source, string dataDirectory)
    {
        if (new FileInfo(source).Length > MaxBytes)
            throw new InvalidDataException(Text.Get("这张图片超过 64 MB，请换一张小一些的。", "This picture is larger than 64 MB. Please choose a smaller one.", "この画像は 64 MB を超えています。もっと小さい画像を選んでください。"));
        var bytes = File.ReadAllBytes(source);
        try { Decode(bytes, "check"); }
        catch (Exception e) when (Unreadable(e))
        {
            throw new InvalidDataException(Text.Get("无法读取这张图片。请选择 JPEG、PNG、BMP、GIF、TIFF 或 WebP 图片。", "This picture cannot be read. Please choose a JPEG, PNG, BMP, GIF, TIFF or WebP picture.", "この画像は読み込めません。JPEG、PNG、BMP、GIF、TIFF、WebP の画像を選んでください。"), e);
        }
        Directory.CreateDirectory(dataDirectory);
        var target = PathIn(dataDirectory); var temporary = target + ".new";
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, target, true);
    }

    /// <summary>
    /// The picture upright (as a camera's orientation tag says), no larger than MaxSide, frozen; and whether its
    /// average brightness is below the middle.
    /// </summary>
    public static CustomPicture Decode(byte[] bytes, string key)
    {
        BitmapFrame frame;
        using (var stream = new MemoryStream(bytes, false))
            frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        if (frame.PixelWidth < 1 || frame.PixelHeight < 1) throw new InvalidDataException("empty picture");
        var transform = new TransformGroup();
        double scale = Math.Min(1.0, MaxSide / (double)Math.Max(frame.PixelWidth, frame.PixelHeight));
        if (scale < 1) transform.Children.Add(new ScaleTransform(scale, scale));
        int turn = Orientation(frame) switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
        if (turn != 0) transform.Children.Add(new RotateTransform(turn));
        BitmapSource image = transform.Children.Count > 0 ? new TransformedBitmap(frame, transform) : frame;
        image = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var cached = new CachedBitmap(image, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        cached.Freeze();
        return new CustomPicture(cached, Brightness(cached) < 0.5, key);
    }

    /// <summary>The EXIF orientation, 1 where the picture has none.</summary>
    static int Orientation(BitmapFrame frame)
    {
        try { return frame.Metadata is BitmapMetadata metadata && metadata.GetQuery("System.Photo.Orientation") is ushort value ? value : 1; }
        catch (Exception e) when (e is NotSupportedException or InvalidOperationException or ArgumentException or COMException) { return 1; }
    }

    /// <summary>The average relative luminance, 0 to 1, of the picture seen small.</summary>
    public static double Brightness(BitmapSource image)
    {
        double scale = 32.0 / Math.Max(image.PixelWidth, image.PixelHeight);
        var small = new FormatConvertedBitmap(new TransformedBitmap(image, new ScaleTransform(Math.Min(1, scale), Math.Min(1, scale))), PixelFormats.Bgra32, null, 0);
        int stride = small.PixelWidth * 4;
        var pixels = new byte[stride * small.PixelHeight];
        small.CopyPixels(pixels, stride, 0);
        double sum = 0; int count = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            if (pixels[i + 3] == 0) continue;
            sum += (0.0722 * pixels[i] + 0.7152 * pixels[i + 1] + 0.2126 * pixels[i + 2]) / 255; count++;
        }
        return count == 0 ? 1 : sum / count;
    }

    static bool Unreadable(Exception e) => e is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException or OverflowException or COMException or InvalidDataException;
}
