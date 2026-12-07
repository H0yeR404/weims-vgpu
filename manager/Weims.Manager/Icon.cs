// SPDX-License-Identifier: GPL-2.0-or-later
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;

namespace Weims.Manager;

/// <summary>
/// A line icon from Themes/Icons.xaml: a geometry on a 24 x 24 grid, stroked in the text colour around it, so that it
/// follows the theme and a selected item's accent as its label does. Decoration only: the label next to it, or the
/// automation name of its button, says what it means.
/// </summary>
public sealed class Icon : FrameworkElement
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(nameof(Data), typeof(Geometry), typeof(Icon), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Icon), new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
    public Geometry? Data { get => (Geometry?)GetValue(DataProperty); set => SetValue(DataProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    public Icon() { Width = 18; Height = 18; VerticalAlignment = VerticalAlignment.Center; Focusable = false; IsHitTestVisible = false; }

    protected override void OnRender(DrawingContext dc)
    {
        if (Data == null) return;
        double scale = Math.Min(ActualWidth, ActualHeight) / 24;
        var pen = new Pen(Foreground, 1.65) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        dc.PushTransform(new TranslateTransform((ActualWidth - 24 * scale) / 2, (ActualHeight - 24 * scale) / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));
        dc.DrawGeometry(null, pen, Data);
        dc.Pop(); dc.Pop();
    }

    protected override System.Windows.Automation.Peers.AutomationPeer? OnCreateAutomationPeer() => null;
}

/// <summary>Memory in MiB as the overview shows it: 32768 as "32 GiB".</summary>
public sealed class GiBText : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int mib ? (mib / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " GiB" : "";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
