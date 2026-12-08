// SPDX-License-Identifier: GPL-2.0-or-later
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Weims.Manager;

/// <summary>
/// The picture behind the Manager's windows, and the frosted copy of it that the glass panels show. WPF has no
/// backdrop blur, so the theme's wallpaper is blurred once, small, when the theme is applied, and each GlassPanel
/// draws the part of the blurred copy that lies behind it. The effect is that of a backdrop filter, and nothing is
/// rendered twice: the panels draw an image, as any picture is drawn.
/// </summary>
public static class Backdrop
{
    /// <summary>Marks the element whose background is the wallpaper, filling it as Place says; panels inside it frost what lies behind them.</summary>
    public static readonly DependencyProperty IsHostProperty = DependencyProperty.RegisterAttached("IsHost", typeof(bool), typeof(Backdrop), new FrameworkPropertyMetadata(false));
    public static bool GetIsHost(DependencyObject element) => (bool)element.GetValue(IsHostProperty);
    public static void SetIsHost(DependencyObject element, bool value) => element.SetValue(IsHostProperty, value);

    /// <summary>The blurred wallpaper; null where there is none (high contrast), and panels are then plain.</summary>
    public static BitmapSource? Frosted { get; private set; }
    /// <summary>The veil the window lays over the wallpaper, which the panels lay over their part of it too.</summary>
    public static LinearGradientBrush? Veil { get; private set; }
    /// <summary>Raised when the theme gives another picture; the panels draw again.</summary>
    public static event EventHandler? Changed;
    static Size picture;
    static readonly Dictionary<string, BitmapSource> frosted = new(StringComparer.Ordinal);
    const string UserKeyPrefix = "user:";

    /// <param name="key">What names the picture in the cache of frosted copies, where it is not a file of the app's
    /// own (the user's picture); a user's picture replaces the one before it there.</param>
    public static void Use(BitmapSource? wallpaper, LinearGradientBrush? veil, string? key = null)
    {
        Frosted = null; Veil = null; picture = Size.Empty;
        if (wallpaper != null)
        {
            if (key != null) foreach (var old in frosted.Keys.Where(k => k.StartsWith(UserKeyPrefix, StringComparison.Ordinal) && k != UserKeyPrefix + key).ToList()) frosted.Remove(old);
            key = key != null ? UserKeyPrefix + key : wallpaper is BitmapImage { UriSource: { } uri } ? uri.OriginalString : wallpaper.GetHashCode().ToString();
            if (!frosted.TryGetValue(key, out var blurred)) frosted[key] = blurred = Frost(wallpaper);
            Frosted = blurred; picture = new Size(wallpaper.PixelWidth, wallpaper.PixelHeight);
            Veil = veil;
        }
        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// Where the wallpaper lies in a host of the given size: filling it, its right and top edges kept, as the theme's
    /// Wallpaper brush (UniformToFill, AlignmentX Right, AlignmentY Top) draws it.
    /// </summary>
    public static Rect Place(Size host)
    {
        if (picture.IsEmpty || picture.Width <= 0 || picture.Height <= 0 || host.Width <= 0 || host.Height <= 0) return Rect.Empty;
        double scale = Math.Max(host.Width / picture.Width, host.Height / picture.Height);
        double width = picture.Width * scale, height = picture.Height * scale;
        return new Rect(host.Width - width, 0, width, height);
    }

    /// <summary>
    /// The frosted copy: a quarter of the size, three box blurs each way (near enough a Gaussian of about 35 of the
    /// picture's pixels, the design's 28-pixel blur at the size the window shows it), and the colour 45 % more saturated.
    /// </summary>
    static BitmapSource Frost(BitmapSource source)
    {
        const double scale = 0.25; const int radius = 8;
        var small = new FormatConvertedBitmap(new TransformedBitmap(source, new ScaleTransform(scale, scale)), PixelFormats.Bgra32, null, 0);
        int width = small.PixelWidth, height = small.PixelHeight, stride = width * 4;
        var pixels = new byte[height * stride];
        small.CopyPixels(pixels, stride, 0);
        var buffer = new byte[pixels.Length];
        for (int pass = 0; pass < 3; pass++) { Blur(pixels, buffer, width, height, radius, true); Blur(buffer, pixels, width, height, radius, false); }
        Saturate(pixels, 1.45);
        var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
        result.Freeze();
        return result;
    }

    /// <summary>A box blur along rows or columns, the edges repeated.</summary>
    static void Blur(byte[] source, byte[] target, int width, int height, int radius, bool rows)
    {
        int lines = rows ? height : width, length = rows ? width : height;
        int step = rows ? 4 : width * 4, lineStep = rows ? width * 4 : 4, span = 2 * radius + 1;
        for (int line = 0; line < lines; line++)
        {
            int start = line * lineStep;
            for (int channel = 0; channel < 4; channel++)
            {
                int sum = 0;
                for (int i = -radius; i <= radius; i++) sum += source[start + Math.Clamp(i, 0, length - 1) * step + channel];
                for (int i = 0; i < length; i++)
                {
                    target[start + i * step + channel] = (byte)(sum / span);
                    sum += source[start + Math.Min(i + radius + 1, length - 1) * step + channel] - source[start + Math.Max(i - radius, 0) * step + channel];
                }
            }
        }
    }

    /// <summary>CSS's saturate(): the colour moved away from its grey by <paramref name="amount"/>.</summary>
    static void Saturate(byte[] pixels, double amount)
    {
        double s = amount;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            double b = pixels[i], g = pixels[i + 1], r = pixels[i + 2];
            double nr = (0.213 + 0.787 * s) * r + (0.715 - 0.715 * s) * g + (0.072 - 0.072 * s) * b;
            double ng = (0.213 - 0.213 * s) * r + (0.715 + 0.285 * s) * g + (0.072 - 0.072 * s) * b;
            double nb = (0.213 - 0.213 * s) * r + (0.715 - 0.715 * s) * g + (0.072 + 0.928 * s) * b;
            pixels[i] = (byte)Math.Clamp(nb, 0, 255); pixels[i + 1] = (byte)Math.Clamp(ng, 0, 255); pixels[i + 2] = (byte)Math.Clamp(nr, 0, 255);
        }
    }
}

/// <summary>
/// A panel of frosted glass: under its translucent background it draws the blurred wallpaper that lies behind it
/// (Backdrop), and around it a soft shadow and a thin light along its top edge. It follows its own place in the window,
/// so the frost stays put when the page scrolls or the window changes size.
/// </summary>
public class GlassPanel : System.Windows.Controls.Border
{
    public static readonly DependencyProperty ShadowBrushProperty = DependencyProperty.Register(nameof(ShadowBrush), typeof(Brush), typeof(GlassPanel), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty HighlightProperty = DependencyProperty.Register(nameof(Highlight), typeof(Brush), typeof(GlassPanel), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ShadowDepthProperty = DependencyProperty.Register(nameof(ShadowDepth), typeof(double), typeof(GlassPanel), new FrameworkPropertyMetadata(9.0, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ShadowBlurProperty = DependencyProperty.Register(nameof(ShadowBlur), typeof(double), typeof(GlassPanel), new FrameworkPropertyMetadata(30.0, FrameworkPropertyMetadataOptions.AffectsRender));
    /// <summary>The colour of the shadow; its alpha is how dark it is where the panel's edge is sharpest.</summary>
    public Brush? ShadowBrush { get => (Brush?)GetValue(ShadowBrushProperty); set => SetValue(ShadowBrushProperty, value); }
    /// <summary>The light along the panel's top edge, as of glass catching it.</summary>
    public Brush? Highlight { get => (Brush?)GetValue(HighlightProperty); set => SetValue(HighlightProperty, value); }
    public double ShadowDepth { get => (double)GetValue(ShadowDepthProperty); set => SetValue(ShadowDepthProperty, value); }
    public double ShadowBlur { get => (double)GetValue(ShadowBlurProperty); set => SetValue(ShadowBlurProperty, value); }

    FrameworkElement? host;
    Point at = new(double.NaN, double.NaN);
    Size hostSize;

    public GlassPanel()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear);
        Loaded += (_, _) => { host = Host(); LayoutUpdated += Follow; Backdrop.Changed += Repaint; Follow(null, EventArgs.Empty); };
        Unloaded += (_, _) => { LayoutUpdated -= Follow; Backdrop.Changed -= Repaint; host = null; };
    }

    void Repaint(object? sender, EventArgs e) => InvalidateVisual();

    /// <summary>Draws again where the panel has moved against the wallpaper, or the wallpaper's host changed size.</summary>
    void Follow(object? sender, EventArgs e)
    {
        if (host == null || PresentationSource.FromVisual(this) == null) return;
        Point now;
        try { now = TransformToAncestor(host).Transform(new Point()); }
        catch (InvalidOperationException) { host = Host(); return; }
        if (now != at || host.RenderSize != hostSize) { at = now; hostSize = host.RenderSize; InvalidateVisual(); }
    }

    FrameworkElement? Host()
    {
        for (DependencyObject? item = VisualTreeHelper.GetParent(this); item != null; item = VisualTreeHelper.GetParent(item))
            if (item is FrameworkElement element && Backdrop.GetIsHost(element)) return element;
        return null;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var bounds = new Rect(RenderSize);
        if (bounds.Width <= 0 || bounds.Height <= 0) { base.OnRender(dc); return; }
        double radius = Math.Min(CornerRadius.TopLeft, Math.Min(bounds.Width, bounds.Height) / 2);
        var shape = new RectangleGeometry(bounds, radius, radius);
        if (ShadowBrush is SolidColorBrush { Color.A: > 0 } shadow && ShadowBlur > 0) DrawShadow(dc, bounds, radius, shape, shadow.Color);
        if (Backdrop.Frosted is { } frosted && host != null && !double.IsNaN(at.X) && Backdrop.Place(hostSize) is { IsEmpty: false } place)
        {
            dc.PushClip(shape);
            dc.DrawImage(frosted, new Rect(place.X - at.X, place.Y - at.Y, place.Width, place.Height));
            if (Backdrop.Veil is { } veil)
            {
                // The window's veil lies over the whole host; this is the part of it behind the panel.
                Point InHost(Point p) => veil.MappingMode == BrushMappingMode.Absolute ? p : new Point(p.X * hostSize.Width, p.Y * hostSize.Height);
                Point start = InHost(veil.StartPoint), end = InHost(veil.EndPoint);
                var part = new LinearGradientBrush(veil.GradientStops, new Point(start.X - at.X, start.Y - at.Y), new Point(end.X - at.X, end.Y - at.Y)) { MappingMode = BrushMappingMode.Absolute };
                dc.DrawRectangle(part, null, bounds);
            }
            dc.Pop();
        }
        base.OnRender(dc);
        if (Highlight != null && bounds.Width > radius * 2 + 2)
            dc.DrawLine(new Pen(Highlight, 1), new Point(bounds.Left + radius, 1.5), new Point(bounds.Right - radius, 1.5));
    }

    /// <summary>
    /// A shadow below the panel, fading over ShadowBlur: rings of the panel's shape, each a little larger and as faint,
    /// so that they add up to a soft edge. Only outside the panel, which is translucent: as CSS draws box-shadow.
    /// </summary>
    void DrawShadow(DrawingContext dc, Rect bounds, double radius, Geometry shape, Color color)
    {
        const int rings = 8;
        double blur = ShadowBlur, depth = ShadowDepth;
        double strength = color.A / 255.0 * 0.6;
        byte alpha = (byte)Math.Clamp(Math.Round((1 - Math.Pow(1 - strength, 1.0 / rings)) * 255), 1, 255);
        var ring = new SolidColorBrush(Color.FromArgb(alpha, color.R, color.G, color.B)); ring.Freeze();
        var outside = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(Rect.Inflate(bounds, blur + depth, blur + depth)), shape);
        dc.PushClip(outside);
        for (int i = 1; i <= rings; i++)
        {
            double grow = blur * i / rings * 0.6;
            var rect = new Rect(bounds.X - grow, bounds.Y - grow + depth * 0.6, bounds.Width + grow * 2, bounds.Height + grow * 2);
            dc.DrawRoundedRectangle(ring, null, rect, radius + grow, radius + grow);
        }
        dc.Pop();
    }
}
