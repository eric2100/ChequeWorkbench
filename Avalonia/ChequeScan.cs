using System;
using System.IO;
using System.Text.Json;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace ChequeWorkbench.Avalonia;

internal static class ChequeScan
{
    public const string Suffix = ".scan.png";
    public const string PlacementSuffix = ".scan-placement.json";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string? AttachedTo(string layout)
    {
        var path = layout + Suffix;
        return File.Exists(path) ? path : null;
    }

    public static ScanPlacement? ReadPlacement(string layout)
    {
        var path = layout + PlacementSuffix;
        if (!File.Exists(path)) return null;
        try
        {
            var placement = JsonSerializer.Deserialize<ScanPlacement>(File.ReadAllText(path), Json);
            return placement is { WidthMm: > 0 and <= 700, HeightMm: > 0 and <= 700, CenterMm: >= 0, TopMm: >= 0 and <= 700 }
                && placement.CenterMm <= placement.WidthMm ? placement : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    public static void Save(Bitmap scan, Rect crop, string destination)
    {
        var source = new Rect(crop.X * scan.Size.Width, crop.Y * scan.Size.Height,
            crop.Width * scan.Size.Width, crop.Height * scan.Size.Height);
        double scale = Math.Min(1, 3200 / Math.Max(crop.Width * scan.PixelSize.Width, crop.Height * scan.PixelSize.Height));
        var size = new PixelSize(Math.Max(1, (int)Math.Round(crop.Width * scan.PixelSize.Width * scale)),
            Math.Max(1, (int)Math.Round(crop.Height * scan.PixelSize.Height * scale)));
        using var bitmap = new RenderTargetBitmap(size);
        using (var drawing = bitmap.CreateDrawingContext())
            drawing.DrawImage(scan, source, new Rect(bitmap.Size));

        var stage = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            bitmap.Save(stage, PngBitmapEncoderOptions.Default);
            File.Move(stage, destination, overwrite: true);
        }
        finally { File.Delete(stage); }
    }

    public static Bitmap Overlay(Bitmap printing, Bitmap guide, PreviewPage? page = null, ScanPlacement? placement = null)
    {
        var composite = new RenderTargetBitmap(printing.PixelSize);
        try
        {
            using var drawing = composite.CreateDrawingContext();
            var area = new Rect(composite.Size);
            var guideArea = area;
            if (placement is not null && page is { Width10: > 0, Height10: > 0 })
            {
                var widthMm = page.Width10 / 10d;
                var heightMm = page.Height10 / 10d;
                guideArea = new Rect((widthMm / 2 - placement.CenterMm) * area.Width / widthMm,
                    placement.TopMm * area.Height / heightMm,
                    placement.WidthMm * area.Width / widthMm, placement.HeightMm * area.Height / heightMm);
            }
            drawing.FillRectangle(Brushes.White, area);
            drawing.DrawImage(guide, guideArea);
            using (drawing.PushRenderOptions(new RenderOptions { BitmapBlendingMode = BitmapBlendingMode.Multiply }))
                drawing.DrawImage(printing, area);
            return composite;
        }
        catch
        {
            composite.Dispose();
            throw;
        }
    }
}

internal sealed class ChequeScanWindow : Window
{
    private readonly NumericUpDown left = Edge(0);
    private readonly NumericUpDown top = Edge(0);
    private readonly NumericUpDown right = Edge(100);
    private readonly NumericUpDown bottom = Edge(100);

    public ChequeScanWindow(Bitmap scan)
    {
        Title = "設定支票底圖";
        Width = 510;
        Height = 670;
        MinWidth = 440;
        MinHeight = 430;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Classes.Add("workbench");

        var aspect = (double)scan.PixelSize.Width / scan.PixelSize.Height;
        if (Math.Abs(aspect / (aspect > 1 ? 297d / 210 : 210d / 297) - 1) < .035
            && ScanAlignmentWindow.DetectEdges(scan) is { } edges)
        {
            left.Value = (decimal)Math.Round(edges.Left * 100, 1);
            right.Value = (decimal)Math.Round(edges.Right * 100, 1);
        }

        double width = Math.Min(410, 300 * aspect);
        double height = width / aspect;
        var canvas = new Canvas { Width = width, Height = height, ClipToBounds = true };
        canvas.Children.Add(new Image { Source = scan, Width = width, Height = height, Stretch = Stretch.Fill });
        var outline = new Border
        {
            BorderThickness = new Thickness(3), BorderBrush = Brushes.DarkGreen, IsHitTestVisible = false
        };
        canvas.Children.Add(outline);
        AutomationProperties.SetName(canvas, "掃描圖與支票四邊");
        Point? start = null;
        void SetBounds(Point first, Point second)
        {
            left.Value = Percent(Math.Min(first.X, second.X), width);
            right.Value = Percent(Math.Max(first.X, second.X), width);
            top.Value = Percent(Math.Min(first.Y, second.Y), height);
            bottom.Value = Percent(Math.Max(first.Y, second.Y), height);
        }
        canvas.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(canvas).Properties.IsLeftButtonPressed) return;
            start = e.GetPosition(canvas);
            e.Pointer.Capture(canvas);
        };
        canvas.PointerMoved += (_, e) =>
        {
            if (start is { } origin) SetBounds(origin, e.GetPosition(canvas));
        };
        canvas.PointerReleased += (_, e) =>
        {
            var end = e.GetPosition(canvas);
            if (start is { } origin && (Math.Abs(origin.X - end.X) > 3 || Math.Abs(origin.Y - end.Y) > 3))
                SetBounds(origin, end);
            start = null;
            e.Pointer.Capture(null);
        };
        canvas.PointerCaptureLost += (_, _) => start = null;

        var accept = new Button { Content = "套用底圖", IsDefault = true, Classes = { "command", "primary" } };
        var cancel = new Button { Content = "取消", IsCancel = true, Classes = { "command" } };
        cancel.Click += (_, _) => Close(null);
        accept.Click += (_, _) => Close(Crop());
        void Update()
        {
            var crop = Crop();
            accept.IsEnabled = crop is not null;
            outline.IsVisible = crop is not null;
            if (crop is not { } box) return;
            Canvas.SetLeft(outline, box.X * width);
            Canvas.SetTop(outline, box.Y * height);
            outline.Width = box.Width * width;
            outline.Height = box.Height * height;
        }
        var measurements = new UniformGrid { Columns = 2, RowSpacing = 6, ColumnSpacing = 12 };
        foreach (var (name, input) in new[] { ("左緣", left), ("右緣", right), ("上緣", top), ("下緣", bottom) })
        {
            var label = new TextBlock { Text = name + "（%）" };
            AutomationProperties.SetName(input, label.Text);
            AutomationProperties.SetLabeledBy(input, label);
            measurements.Children.Add(new StackPanel { Spacing = 3, Children = { label, input } });
            input.ValueChanged += (_, _) => Update();
        }
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8, Children = { cancel, accept }
        };
        Content = new ScrollViewer
        {
            Content = new StackPanel
            {
                Margin = new Thickness(20), Spacing = 12,
                Children =
                {
                    new TextBlock { Text = "拖曳框住整張支票，含存根。也可用下方數值微調票邊。底圖會對齊版型的紙張範圍。",
                        TextWrapping = TextWrapping.Wrap },
                    new Border { Child = canvas, BorderThickness = new Thickness(1), Classes = { "rule" },
                        HorizontalAlignment = HorizontalAlignment.Center },
                    measurements, buttons
                }
            }
        };
        Update();
    }

    private Rect? Crop()
    {
        if (left.Value is not { } l || right.Value is not { } r || r - l < 1
            || top.Value is not { } t || bottom.Value is not { } b || b - t < 1) return null;
        return new Rect((double)l / 100, (double)t / 100, (double)(r - l) / 100, (double)(b - t) / 100);
    }

    private static NumericUpDown Edge(decimal value) => new()
        { Minimum = 0, Maximum = 100, Increment = .1m, FormatString = "0.0", Value = value, MinHeight = 40 };

    private static decimal Percent(double position, double limit) =>
        (decimal)Math.Round(Math.Clamp(position / limit * 100, 0, 100), 1);
}
