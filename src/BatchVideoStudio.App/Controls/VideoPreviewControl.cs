using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using BatchVideoStudio.Core;

namespace BatchVideoStudio.App.Controls;

public sealed class BoundaryChangedEventArgs(double value, bool isLocal) : EventArgs
{
    public double Value { get; } = value;
    public bool IsLocal { get; } = isLocal;
}

public sealed class VideoPreviewControl : FrameworkElement
{
    public static readonly DependencyProperty MainImageProperty = DependencyProperty.Register(
        nameof(MainImage), typeof(ImageSource), typeof(VideoPreviewControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnMainImageChanged));

    public static readonly DependencyProperty ReplacementImageProperty = DependencyProperty.Register(
        nameof(ReplacementImage), typeof(ImageSource), typeof(VideoPreviewControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnReplacementImageChanged));

    public static readonly DependencyProperty BoundaryPercentProperty = DependencyProperty.Register(
        nameof(BoundaryPercent), typeof(double), typeof(VideoPreviewControl), new FrameworkPropertyMetadata(CropGeometry.DefaultBoundaryPercent, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsOverrideProperty = DependencyProperty.Register(
        nameof(IsOverride), typeof(bool), typeof(VideoPreviewControl), new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    private bool _dragging;
    private bool _localDrag;
    private ImageBrush? _mainBrush;
    private ImageBrush? _replacementBrush;

    public event EventHandler<BoundaryChangedEventArgs>? BoundaryChanged;

    public VideoPreviewControl()
    {
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.LowQuality);
    }

    private static void OnMainImageChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs e)
    {
        ((VideoPreviewControl)dependencyObject)._mainBrush = CreateBrush(e.NewValue as ImageSource);
    }

    private static void OnReplacementImageChanged(DependencyObject dependencyObject, DependencyPropertyChangedEventArgs e)
    {
        ((VideoPreviewControl)dependencyObject)._replacementBrush = CreateBrush(e.NewValue as ImageSource);
    }

    private static ImageBrush? CreateBrush(ImageSource? image)
    {
        if (image is null)
            return null;
        var brush = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        if (brush.CanFreeze)
            brush.Freeze();
        return brush;
    }

    public ImageSource? MainImage
    {
        get => (ImageSource?)GetValue(MainImageProperty);
        set => SetValue(MainImageProperty, value);
    }

    public ImageSource? ReplacementImage
    {
        get => (ImageSource?)GetValue(ReplacementImageProperty);
        set => SetValue(ReplacementImageProperty, value);
    }

    public double BoundaryPercent
    {
        get => (double)GetValue(BoundaryPercentProperty);
        set => SetValue(BoundaryPercentProperty, CropGeometry.ClampBoundary(value));
    }

    public bool IsOverride
    {
        get => (bool)GetValue(IsOverrideProperty);
        set => SetValue(IsOverrideProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);
        var full = new Rect(0, 0, ActualWidth, ActualHeight);
        drawingContext.DrawRectangle(new SolidColorBrush(Color.FromRgb(15, 23, 42)), null, full);

        if (_mainBrush is not null)
            drawingContext.DrawRectangle(_mainBrush, null, full);
        else
            DrawCenteredText(drawingContext, "پیش‌نمایش در حال بارگذاری است", full, Brushes.LightGray, 12);

        var y = ActualHeight * CropGeometry.ClampBoundary(BoundaryPercent) / 100.0;
        var lower = new Rect(0, y, ActualWidth, Math.Max(0, ActualHeight - y));
        if (_replacementBrush is not null)
        {
            drawingContext.DrawRectangle(_replacementBrush, null, lower);
        }
        else
        {
            drawingContext.DrawRectangle(new SolidColorBrush(Color.FromArgb(125, 220, 38, 58)), null, lower);
            DrawCenteredText(drawingContext, "ویدیوی جایگزین", lower, Brushes.White, 12);
        }

        var lineColor = IsOverride ? Color.FromRgb(245, 158, 11) : Color.FromRgb(248, 63, 85);
        var pen = new Pen(new SolidColorBrush(lineColor), 2.5);
        drawingContext.DrawLine(pen, new Point(0, y), new Point(ActualWidth, y));
        drawingContext.DrawEllipse(new SolidColorBrush(lineColor), null, new Point(ActualWidth - 9, y), 5, 5);

        var tag = IsOverride ? "مرز اختصاصی" : "مرز گروهی";
        DrawSmallTag(drawingContext, tag, Math.Max(0, y - 23));
    }

    private void DrawSmallTag(DrawingContext dc, string text, double top)
    {
        var formatted = new FormattedText(text, CultureInfo.GetCultureInfo("fa-IR"), FlowDirection.RightToLeft,
            new Typeface("Segoe UI"), 10, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var width = formatted.Width + 14;
        var rect = new Rect(Math.Max(4, ActualWidth - width - 5), top, width, 19);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(210, 15, 23, 42)), null, rect, 5, 5);
        dc.DrawText(formatted, new Point(rect.Right - formatted.Width - 7, rect.Top + 2));
    }

    private void DrawCenteredText(DrawingContext dc, string text, Rect rect, Brush brush, double fontSize)
    {
        if (rect.Width < 1 || rect.Height < 1)
            return;
        var formatted = new FormattedText(text, CultureInfo.GetCultureInfo("fa-IR"), FlowDirection.RightToLeft,
            new Typeface("Segoe UI"), fontSize, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = Math.Max(20, rect.Width - 10),
            TextAlignment = TextAlignment.Center
        };
        dc.DrawText(formatted, new Point(rect.X + (rect.Width - formatted.Width) / 2, rect.Y + (rect.Height - formatted.Height) / 2));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var boundaryY = ActualHeight * CropGeometry.ClampBoundary(BoundaryPercent) / 100.0;
        if (Math.Abs(e.GetPosition(this).Y - boundaryY) <= 15)
        {
            _dragging = true;
            _localDrag = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
            CaptureMouse();
            Cursor = Cursors.SizeNS;
            e.Handled = true;
            return;
        }
        base.OnMouseLeftButtonDown(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var position = e.GetPosition(this);
        var boundaryY = ActualHeight * CropGeometry.ClampBoundary(BoundaryPercent) / 100.0;
        if (_dragging)
        {
            if (ActualHeight > 0)
            {
                var next = CropGeometry.ClampBoundary(position.Y / ActualHeight * 100.0);
                BoundaryPercent = next;
                BoundaryChanged?.Invoke(this, new BoundaryChangedEventArgs(next, _localDrag));
            }
            e.Handled = true;
            return;
        }

        Cursor = Math.Abs(position.Y - boundaryY) <= 15 ? Cursors.SizeNS : Cursors.Arrow;
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (_dragging)
        {
            _dragging = false;
            ReleaseMouseCapture();
            Cursor = Cursors.Arrow;
            e.Handled = true;
            return;
        }
        base.OnMouseLeftButtonUp(e);
    }
}
