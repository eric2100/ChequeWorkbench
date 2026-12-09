using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace ChequeWorkbench.Avalonia;

internal sealed record ScanPlacement(double WidthMm, double HeightMm, double CenterMm, double TopMm)
{
    public static ScanPlacement FullPage(double width, double height, double left, double right) =>
        new(width, height, (left + right) / 2, 0);

    public static ScanPlacement Cropped(double width, double height, double top) => new(width, height, width / 2, top);
}

internal sealed class ScanAlignmentWindow : Window
{
    private readonly ComboBox scanType = new() { ItemsSource = new[] { "完整 A4 掃描", "已裁切成支票大小" } };
    private readonly NumericUpDown leftEdge = Measurement(0, 297);
    private readonly NumericUpDown rightEdge = Measurement(0, 297);
    private readonly NumericUpDown chequeWidth = Measurement(1, 297);
    private readonly NumericUpDown topOffset = Measurement(0, 296, 0);
    private readonly TextBlock hint = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Border leftLine = EdgeLine();
    private readonly Border rightLine = EdgeLine();
    private readonly Button design = new() { Content = "開啟設計器", Classes = { "command", "primary" }, IsDefault = true };
    private readonly double paperWidth;
    private readonly double paperHeight;
    private readonly double imageAspect;
    private readonly double imageWidth;
    private readonly bool detected;

    public ScanAlignmentWindow(Bitmap scan)
    {
        Title = "對齊支票中心";
        Width = 510;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanResize = false;
        Classes.Add("workbench");

        imageAspect = (double)scan.PixelSize.Width / scan.PixelSize.Height;
        var landscape = imageAspect > 1;
        paperWidth = landscape ? 297 : 210;
        paperHeight = landscape ? 210 : 297;
        var bounds = DetectEdges(scan);
        detected = bounds.HasValue;
        leftEdge.Maximum = rightEdge.Maximum = (decimal)paperWidth;
        leftEdge.Value = bounds is { } edges ? (decimal)Math.Round(edges.Left * paperWidth, 1) : 0;
        rightEdge.Value = bounds is { } found ? (decimal)Math.Round(found.Right * paperWidth, 1) : (decimal)paperWidth;

        imageWidth = Math.Min(440, 255 * imageAspect);
        var imageHeight = imageWidth / imageAspect;
        var canvas = new Canvas { Width = imageWidth, Height = imageHeight, ClipToBounds = true };
        canvas.Children.Add(new Image { Source = scan, Width = imageWidth, Height = imageHeight, Stretch = Stretch.Fill });
        leftLine.Height = rightLine.Height = imageHeight;
        canvas.Children.Add(leftLine);
        canvas.Children.Add(rightLine);
        canvas.PointerPressed += (_, e) =>
        {
            if (scanType.SelectedIndex != 0 || !e.GetCurrentPoint(canvas).Properties.IsLeftButtonPressed) return;
            var position = Math.Clamp(e.GetPosition(canvas).X / imageWidth * paperWidth, 0, paperWidth);
            var left = (double)(leftEdge.Value ?? 0);
            var right = (double)(rightEdge.Value ?? (decimal)paperWidth);
            var edge = position <= (left + right) / 2 ? leftEdge : rightEdge;
            edge.Value = (decimal)Math.Round(position, 1);
        };
        var frame = new Border { Child = canvas, Classes = { "rule" }, BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetName(canvas, "掃描圖與支票左右邊界");

        var edgesFields = Pair(Field("支票左緣（mm）", leftEdge), Field("支票右緣（mm）", rightEdge));
        var sizeFields = Pair(Field("支票實際寬度（mm）", chequeWidth), Field("距 A4 上緣（mm）", topOffset));
        var cancel = new Button { Content = "取消", IsCancel = true, Classes = { "command" } };
        cancel.Click += (_, _) => Close(null);
        design.Click += (_, _) => Close(Placement());
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right, Children = { cancel, design } };
        Content = new StackPanel { Margin = new Thickness(22), Spacing = 12,
            Children = { Field("掃描範圍", scanType), hint, frame, edgesFields, sizeFields, actions } };

        void Update()
        {
            var full = scanType.SelectedIndex == 0;
            edgesFields.IsVisible = leftLine.IsVisible = rightLine.IsVisible = full;
            sizeFields.IsVisible = !full;
            hint.Text = full
                ? detected ? "確認兩條綠線對準票邊。可點選票邊或微調下方數值。" : "點選掃描圖上的左右票邊，或在下方輸入位置。"
                : "輸入紙票寬度。距 A4 上緣預設為 0 mm。";
            Canvas.SetLeft(leftLine, EdgePosition(leftEdge.Value ?? 0));
            Canvas.SetLeft(rightLine, EdgePosition(rightEdge.Value ?? 0));
            design.IsEnabled = Placement() is not null;
        }

        scanType.SelectionChanged += (_, _) => Update();
        foreach (var input in new[] { leftEdge, rightEdge, chequeWidth, topOffset })
            input.ValueChanged += (_, _) => Update();
        scanType.SelectedIndex = Math.Abs(imageAspect / (paperWidth / paperHeight) - 1) < .035 ? 0 : 1;
        Opened += (_, _) => (scanType.SelectedIndex == 0 ? leftEdge : chequeWidth).Focus();
    }

    private double EdgePosition(decimal millimetres) =>
        Math.Clamp(imageWidth * (double)millimetres / paperWidth - 2, 0, Math.Max(0, imageWidth - 4));

    private static Border EdgeLine() => new() { Background = Brushes.DarkGreen, BorderBrush = Brushes.White,
        BorderThickness = new Thickness(1, 0), Width = 4, IsHitTestVisible = false };

    private ScanPlacement? Placement()
    {
        if (scanType.SelectedIndex == 0)
            return leftEdge.Value is { } left && rightEdge.Value is { } right && right > left
                ? ScanPlacement.FullPage(paperWidth, paperHeight, (double)left, (double)right) : null;
        return chequeWidth.Value is { } width && topOffset.Value is { } top
            ? ScanPlacement.Cropped((double)width, (double)width / imageAspect, (double)top) : null;
    }

    private static NumericUpDown Measurement(decimal low, decimal high, decimal? value = null) =>
        new() { Minimum = low, Maximum = high, Increment = .5m, FormatString = "0.0", Value = value, MinHeight = 40 };

    private static Control Field(string label, Control input)
    {
        AutomationProperties.SetName(input, label);
        return new StackPanel { Spacing = 4, Children = { new TextBlock { Text = label }, input } };
    }

    private static Grid Pair(Control left, Control right)
    {
        Grid.SetColumn(right, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("*,*"), ColumnSpacing = 12, Children = { left, right } };
    }

    internal static (double Left, double Right)? DetectEdges(Bitmap scan)
    {
        var size = scan.PixelSize;
        double ratio = 280.0 / Math.Max(size.Width, size.Height);
        var sampleSize = new PixelSize(Math.Max(1, (int)Math.Round(size.Width * ratio)),
            Math.Max(1, (int)Math.Round(size.Height * ratio)));
        if (sampleSize.Width < 24 || sampleSize.Height < 24) return null;

        using var reduced = scan.CreateScaledBitmap(sampleSize, BitmapInterpolationMode.MediumQuality);
        using var writable = new WriteableBitmap(sampleSize, new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using var frame = writable.Lock();
        reduced.CopyPixels(frame);
        var pixels = new byte[frame.RowBytes * sampleSize.Height];
        Marshal.Copy(frame.Address, pixels, 0, pixels.Length);
        return FindEdges(pixels, frame.RowBytes, sampleSize.Width, sampleSize.Height);
    }

    internal static (double Left, double Right)? FindEdges(byte[] pixels, int stride, int width, int height)
    {
        const int inset = 4;
        var columnVotes = new int[width];
        for (var y = inset; y < height - inset; y++)
        {
            var row = y * stride;
            var left = row + inset * 4;
            var right = row + (width - inset - 1) * 4;
            if (ColorDistance(left, right) > 30) continue;
            for (var x = inset + 1; x < width - inset - 1; x++)
                if (ColorDistance(left, row + x * 4) > 32) columnVotes[x]++;
        }

        var minimumVotes = height / 8;
        var start = Array.FindIndex(columnVotes, count => count >= minimumVotes);
        var end = Array.FindLastIndex(columnVotes, count => count >= minimumVotes);
        if (start < 0 || end - start < width / 8) return null;
        return ((double)start / width, (end + 1d) / width);

        int ColorDistance(int first, int second) => Math.Max(Math.Abs(pixels[first] - pixels[second]),
            Math.Max(Math.Abs(pixels[first + 1] - pixels[second + 1]), Math.Abs(pixels[first + 2] - pixels[second + 2])));
    }
}
