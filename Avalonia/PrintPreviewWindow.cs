using System;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace ChequeWorkbench.Avalonia;

internal sealed class PrintPreviewWindow : Window
{
    private readonly PreviewPage page;
    private readonly Func<IntPtr, Task<bool>> printPage;
    private readonly ScrollViewer viewport = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch,
        Focusable = true
    };
    private readonly Image sheet = new() { Stretch = Stretch.Fill };
    private readonly Border paperSurface = new() { Background = Brushes.Transparent, Padding = new Thickness(24) };
    private readonly ComboBox zoom = new() { MinWidth = 118, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBlock feedback = new() { Classes = { "secondary" }, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock scale = new() { Classes = { "secondary" }, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border detailPane = new() { Classes = { "paper", "rule" } };
    private readonly Button print = new() { Classes = { "command", "primary" } };
    private readonly Button close = new() { Classes = { "command" } };
    private readonly ToggleButton hand = new() { VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ToggleButton details = new()
    {
        IsChecked = true, VerticalContentAlignment = VerticalAlignment.Center
    };
    private readonly Grid toolbar = new() { ColumnSpacing = 8, RowSpacing = 8 };
    private readonly Grid body = new() { ColumnDefinitions = new ColumnDefinitions("*,280") };
    private bool printing;
    private bool compact;
    private bool twoToolbarRows;
    private double zoomFactor;
    private IPointer? dragPointer;
    private Point dragStart;
    private Vector dragOffset;
    private readonly Cursor handCursor = new(StandardCursorType.Hand);
    private static readonly double[] ZoomFactors = [0, .25, .5, .75, 1, 1.25, 1.5, 2];

    public PrintPreviewWindow(string bank, PreviewPage page, Bitmap bitmap, Func<IntPtr, Task<bool>> printPage)
    {
        this.page = page;
        this.printPage = printPage;
        Title = "列印預覽";
        Width = 1120;
        Height = 790;
        MinWidth = 460;
        MinHeight = 440;
        Classes.Add("workbench");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        sheet.Source = bitmap;
        AutomationProperties.SetName(sheet, "套印紙張預覽");
        AutomationProperties.SetHelpText(sheet, "可開啟套印內容，用文字核對欄位。");
        paperSurface.Child = sheet;
        viewport.Content = paperSurface;
        AutomationProperties.SetName(viewport, "紙張預覽");
        sheet.HorizontalAlignment = HorizontalAlignment.Center;
        sheet.VerticalAlignment = VerticalAlignment.Center;
        viewport.SizeChanged += (_, _) => ResizePage();
        paperSurface.PointerPressed += BeginPan;
        paperSurface.PointerMoved += Pan;
        paperSurface.PointerReleased += (_, e) =>
        {
            if (e.Pointer == dragPointer && !e.GetCurrentPoint(viewport).Properties.IsLeftButtonPressed)
            {
                EndPan();
                e.Handled = true;
            }
        };
        paperSurface.PointerCaptureLost += (_, e) =>
        {
            if (e.Pointer == dragPointer) dragPointer = null;
        };
        detailPane.BorderThickness = new Thickness(1, 0, 0, 0);
        detailPane.Child = CreateDetails();
        Grid.SetColumn(detailPane, 1);
        body.Children.Add(viewport);
        body.Children.Add(detailPane);

        zoom.ItemsSource = Array.ConvertAll(ZoomFactors, factor => factor == 0 ? "符合視窗" : $"{factor:0%}");
        zoom.SelectedIndex = 0;
        zoom.SelectionChanged += (_, _) =>
        {
            EndPan();
            ResizePage();
        };
        AutomationProperties.SetName(zoom, "預覽縮放");
        AutomationProperties.SetHelpText(zoom, "按住 Ctrl 滾動滑鼠滾輪也可縮放紙張。");
        ToolTip.SetTip(zoom, "按住 Ctrl 滾動滑鼠滾輪可縮放");
        AddHandler(PointerWheelChangedEvent, ZoomWithWheel, RoutingStrategies.Tunnel);
        AutomationProperties.SetHelpText(hand, "開啟後，按住滑鼠左鍵拖曳紙張。");
        ToolTip.SetTip(hand, "按住滑鼠左鍵拖曳紙張");
        hand.IsCheckedChanged += (_, _) =>
        {
            var enabled = hand.IsChecked == true;
            paperSurface.Cursor = enabled ? handCursor : null;
            if (!enabled) EndPan();
            else if (compact) details.IsChecked = false;
        };
        details.IsCheckedChanged += (_, _) => ArrangeDetails();
        close.Click += (_, _) => Close();
        print.Click += async (_, _) => await Print();
        AutomationProperties.SetLiveSetting(feedback, AutomationLiveSetting.Polite);

        var heading = new TextBlock { Text = Title, FontSize = 24, FontWeight = FontWeight.SemiBold, Foreground = Brushes.White };
        AutomationProperties.SetHeadingLevel(heading, 1);
        var bankName = new TextBlock
        {
            Text = bank, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 170, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0)
        };
        ToolTip.SetTip(bankName, bank);
        var titleRow = new DockPanel();
        DockPanel.SetDock(bankName, Dock.Right);
        titleRow.Children.Add(bankName);
        titleRow.Children.Add(heading);

        var shell = new DockPanel();
        DockTop(shell, new Border { Child = titleRow, Classes = { "masthead" } });
        DockTop(shell, CreateToolbar());
        var shortcuts = new KeyboardShortcuts(this, () => !printing);
        var footer = new DockPanel();
        var singleKey = shortcuts.CreateSingleKeyButton();
        DockPanel.SetDock(singleKey, Dock.Left);
        singleKey.Margin = new Thickness(0, 0, 12, 0);
        footer.Children.Add(singleKey);
        DockPanel.SetDock(scale, Dock.Right);
        footer.Children.Add(scale);
        footer.Children.Add(feedback);
        var statusBar = new Border
        {
            Classes = { "paper", "rule" }, BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(24, 9), Child = footer
        };
        DockPanel.SetDock(statusBar, Dock.Bottom);
        shell.Children.Add(statusBar);
        shell.Children.Add(body);
        Content = shell;
        SizeChanged += (_, change) =>
        {
            var twoRows = change.NewSize.Width < 700;
            if (twoToolbarRows != twoRows)
            {
                twoToolbarRows = twoRows;
                ArrangeToolbar();
            }
            var narrow = change.NewSize.Width < 780;
            if (compact == narrow) return;
            compact = narrow;
            details.IsChecked = !compact;
            ArrangeDetails();
        };
        Opened += (_, _) =>
        {
            if (Screens.ScreenFromWindow(this) is { } screen)
            {
                Width = Math.Clamp(screen.WorkingArea.Width / screen.Scaling - 24, MinWidth, Width);
                Height = Math.Clamp(screen.WorkingArea.Height / screen.Scaling - 52, MinHeight, Height);
            }
            zoom.Focus();
            ResizePage();
        };
        Closing += (_, args) => args.Cancel = printing;
        Deactivated += (_, _) => EndPan();
        Closed += (_, _) => handCursor.Dispose();
        shortcuts.Add("Ctrl+P", "選擇印表機並列印", () => _ = Print(), print, letter: 'P');
        shortcuts.Add("Escape", "關閉預覽", Close, close, () => !zoom.IsDropDownOpen, display: "Esc", letter: 'C');
        shortcuts.Add("Alt+H", "切換手掌工具", () =>
        {
            hand.IsChecked = hand.IsChecked != true;
            if (hand.IsChecked == true) viewport.Focus();
        }, hand, letter: 'H');
        KeyboardShortcuts.SetHint(hand, "Alt+H", "按住滑鼠左鍵拖曳紙張", 'H');
        shortcuts.Add("Alt+T", "切換套印內容", () => details.IsChecked = details.IsChecked != true, details, letter: 'T');
        shortcuts.Add("Alt+Z", "開啟縮放選單", () =>
        {
            zoom.Focus();
            zoom.IsDropDownOpen = true;
        }, zoom, letter: 'Z');
        KeyboardShortcuts.SetHint(zoom, "Alt+Z", "Ctrl+= 放大、Ctrl+- 縮小、Ctrl+0 符合視窗", 'Z');
        shortcuts.Add("Ctrl+OemPlus", "放大預覽", () => StepZoom(true), display: "Ctrl+=", letter: 'A',
            alternatives: ["Ctrl+Shift+OemPlus", "Ctrl+Add"]);
        shortcuts.Add("Ctrl+OemMinus", "縮小預覽", () => StepZoom(false), display: "Ctrl+-", letter: 'S',
            alternatives: ["Ctrl+Subtract"]);
        shortcuts.Add("Ctrl+D0", "符合視窗", () => SelectZoom(0), display: "Ctrl+0", letter: '0', alternatives: ["Ctrl+NumPad0"]);
        shortcuts.Add("Ctrl+D1", "原尺寸（100%）", () => SelectZoom(Array.IndexOf(ZoomFactors, 1d)),
            display: "Ctrl+1", letter: '1', alternatives: ["Ctrl+NumPad1"]);
        shortcuts.Add("F1", "鍵盤快捷鍵", () => _ = WorkbenchWindow.ShowShortcutHelp(this, shortcuts), letter: 'J');
    }

    private static void DockTop(DockPanel panel, Control child)
    {
        DockPanel.SetDock(child, Dock.Top);
        panel.Children.Add(child);
    }

    private Control CreateToolbar()
    {
        SetCommandLabel(hand, "手掌工具", "✋︎", 'H');
        SetCommandLabel(details, "套印內容", "≡", 'T');
        SetCommandLabel(print, "選擇印表機並列印", "⎙", 'P');
        SetCommandLabel(close, "關閉預覽", "×", 'C');
        foreach (var control in new TemplatedControl[] { zoom, hand, details, print, close })
        {
            control.Height = 44;
            control.Padding = new Thickness(12, 7);
            control.HorizontalAlignment = HorizontalAlignment.Stretch;
            toolbar.Children.Add(control);
        }
        ArrangeToolbar();
        return new Border
        {
            Classes = { "paper", "rule" }, BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(24, 10), Child = toolbar
        };
    }

    private static void SetCommandLabel(ContentControl control, string label, string symbol, char letter)
    {
        control.Content = WorkbenchWindow.CommandLabel(KeyboardShortcuts.Label(label, letter), symbol);
        AutomationProperties.SetName(control, label);
    }

    private void ArrangeToolbar()
    {
        toolbar.ColumnDefinitions = new ColumnDefinitions(twoToolbarRows ? "*,*,*" : "Auto,Auto,Auto,Auto,Auto");
        toolbar.RowDefinitions = new RowDefinitions(twoToolbarRows ? "Auto,Auto" : "Auto");
        for (var index = 0; index < toolbar.Children.Count; index++)
        {
            var control = toolbar.Children[index];
            var lowerRow = twoToolbarRows && index >= 3;
            Grid.SetColumn(control, lowerRow ? (index - 3) * 2 : index);
            Grid.SetRow(control, lowerRow ? 1 : 0);
            Grid.SetColumnSpan(control, lowerRow && ReferenceEquals(control, print) ? 2 : 1);
        }
    }

    private void BeginPan(object? sender, PointerPressedEventArgs e)
    {
        if (hand.IsChecked != true || dragPointer is not null || e.Pointer.Type != PointerType.Mouse
            || !e.GetCurrentPoint(viewport).Properties.IsLeftButtonPressed
            || (viewport.Extent.Width <= viewport.Viewport.Width && viewport.Extent.Height <= viewport.Viewport.Height))
            return;

        dragStart = e.GetPosition(viewport);
        dragOffset = viewport.Offset;
        dragPointer = e.Pointer;
        e.Pointer.Capture(paperSurface);
        e.Handled = true;
    }

    private void Pan(object? sender, PointerEventArgs e)
    {
        if (e.Pointer != dragPointer) return;
        viewport.Offset = dragOffset + (dragStart - e.GetPosition(viewport));
        e.Handled = true;
    }

    private void EndPan()
    {
        var pointer = dragPointer;
        dragPointer = null;
        if (pointer?.Captured == paperSurface) pointer.Capture(null);
    }

    private void ZoomWithWheel(object? sender, PointerWheelEventArgs e)
    {
        if ((e.KeyModifiers & KeyModifiers.Control) == 0 || e.Delta.Y == 0) return;
        StepZoom(e.Delta.Y > 0);
        e.Handled = true;
    }

    private void StepZoom(bool enlarge)
    {
        var next = enlarge
            ? Array.FindIndex(ZoomFactors, factor => factor > zoomFactor + .001)
            : Array.FindLastIndex(ZoomFactors, factor => factor > 0 && factor < zoomFactor - .001);
        if (next > 0) SelectZoom(next);
    }

    private void SelectZoom(int index)
    {
        if (compact) details.IsChecked = false;
        zoom.SelectedIndex = index;
    }

    private Control CreateDetails()
    {
        var fields = new StackPanel { Margin = new Thickness(18, 20), Spacing = 14 };
        var title = new TextBlock { Text = "套印內容", FontSize = 18, FontWeight = FontWeight.SemiBold };
        AutomationProperties.SetHeadingLevel(title, 2);
        fields.Children.Add(title);
        foreach (var field in page.Fields)
        {
            var value = new SelectableTextBlock
            {
                Text = field.Value.Length == 0 ? "未填寫" : field.Value,
                TextWrapping = TextWrapping.Wrap
            };
            var row = new StackPanel { Spacing = 4 };
            row.Children.Add(new TextBlock { Text = field.Label, Classes = { "secondary" }, TextWrapping = TextWrapping.Wrap });
            row.Children.Add(value);
            fields.Children.Add(row);
        }
        return new ScrollViewer { Content = fields, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    private void ArrangeDetails()
    {
        var visible = details.IsChecked == true;
        body.ColumnDefinitions[1].Width = new GridLength(visible && !compact ? 280 : 0);
        if (visible && compact) Grid.SetColumnSpan(detailPane, 2);
        else Grid.SetColumnSpan(detailPane, 1);
        Grid.SetColumn(detailPane, compact ? 0 : 1);
        detailPane.IsVisible = visible;
        viewport.IsVisible = !compact || !visible;
        if (!viewport.IsVisible) hand.IsChecked = false;
        ResizePage();
    }

    private void ResizePage()
    {
        const double pointsToDips = 96d / 72;
        var index = Math.Max(0, zoom.SelectedIndex);
        var width = page.Width * pointsToDips;
        var height = page.Height * pointsToDips;
        if (index == 0 && (viewport.Bounds.Width <= 0 || viewport.Bounds.Height <= 0)) return;
        zoomFactor = index == 0
            ? Math.Clamp(Math.Min((viewport.Bounds.Width - 49) / width, (viewport.Bounds.Height - 49) / height), .1, 1)
            : ZoomFactors[index];
        sheet.Width = width * zoomFactor;
        sheet.Height = height * zoomFactor;
        scale.Text = $"第 1 頁，共 1 頁　·　縮放 {zoomFactor:P0}";
    }

    private async Task Print()
    {
        if (printing) return;
        printing = true;
        print.IsEnabled = close.IsEnabled = false;
        feedback.Text = "正在開啟列印對話框…";
        feedback.Classes.Set("error", false);
        try
        {
            var printed = await printPage(TryGetPlatformHandle()?.Handle ?? IntPtr.Zero);
            feedback.Text = printed ? "已送到列印佇列。" : "已取消列印。";
        }
        catch (Exception error)
        {
            feedback.Classes.Set("error", true);
            feedback.Text = error.Message;
        }
        finally
        {
            printing = false;
            print.IsEnabled = close.IsEnabled = true;
            print.Focus();
        }
    }
}
