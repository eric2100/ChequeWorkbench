using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace ChequeWorkbench.Avalonia;

internal sealed class PrintPreviewWindow : Window
{
    private readonly PreviewPage page;
    private readonly Func<IntPtr, string?, PrintSettings, Task<PrintResult>> printPage;
    private readonly Func<string, Task<PrinterOptions>> readPrinterOptions;
    private readonly Action<PrintPreferences>? saveDefaults;
    private readonly bool canPrint;
    private readonly List<string> printers;
    private readonly ComboBox printer = new() { Height = 44, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ScrollViewer viewport = new()
    {
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch,
        Focusable = true
    };
    private readonly Image sheet = new() { Stretch = Stretch.Fill };
    private readonly Canvas outputCanvas = new();
    private readonly Border outputSheet = new() { Background = Brushes.White, ClipToBounds = true,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border paperSurface = new() { Background = Brushes.Transparent, Padding = new Thickness(24) };
    private readonly ComboBox zoom = new() { MinWidth = 118, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly ComboBox color = new() { ItemsSource = new[] { "印表機預設", "黑白", "彩色" }, SelectedIndex = 0 };
    private readonly ComboBox paperSize = new() { MaxDropDownHeight = 360 };
    private readonly ComboBox media = new() { MaxDropDownHeight = 360 };
    private readonly ComboBox tray = new() { MaxDropDownHeight = 360 };
    private readonly CheckBox direct = new() { Content = "直接列印", MinHeight = 44, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly CheckBox autoClose = new() { Content = "列印後自動關閉", IsChecked = true, MinHeight = 44 };
    private readonly TextBlock feedback = new() { Classes = { "secondary" }, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock paperDimensions = new() { Classes = { "secondary" }, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock scale = new() { Classes = { "secondary" }, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border detailPane = new() { Classes = { "paper", "rule" } };
    private readonly Button print = new() { Classes = { "command", "primary" } };
    private readonly Button close = new() { Classes = { "command" } };
    private readonly Button save = new() { Content = "設為預設", MinHeight = 44, Classes = { "command" } };
    private readonly ToggleButton details = new()
    {
        IsChecked = true, VerticalContentAlignment = VerticalAlignment.Center
    };
    private readonly Grid toolbar = new() { ColumnSpacing = 8, RowSpacing = 8 };
    private readonly Grid settingsGrid = new() { ColumnSpacing = 12, RowSpacing = 8 };
    private readonly Grid body = new() { ColumnDefinitions = new ColumnDefinitions("*,280") };
    private bool printing;
    private bool loadingOptions;
    private bool optionsAvailable;
    private PrintPreferences? defaults;
    private bool compact;
    private bool twoToolbarRows;
    private bool twoSettingsRows;
    private int optionsRequest;
    private static readonly PrinterChoice DefaultChoice = new("", "印表機預設");
    private double zoomFactor;
    private IPointer? dragPointer;
    private Point dragStart;
    private Vector dragOffset;
    private readonly Cursor handCursor = new(StandardCursorType.Hand);
    private static readonly double[] ZoomFactors = [0, .25, .5, .75, 1, 1.25, 1.5, 2];

    public string? SelectedPrinter => printer.SelectedItem as string;
    public bool HasSubmittedPrint { get; private set; }

    public PrintPreviewWindow(string bank, PreviewPage page, Bitmap bitmap, PrinterCatalog? catalog,
        string? selectedPrinter, Func<IntPtr, string?, PrintSettings, Task<PrintResult>> printPage,
        Func<string, Task<PrinterOptions>>? readPrinterOptions = null,
        PrintPreferences? defaults = null, Action<PrintPreferences>? saveDefaults = null,
        Bitmap? scanPreview = null)
    {
        this.page = page;
        this.printPage = printPage;
        this.readPrinterOptions = readPrinterOptions ?? ReportClient.GetPrinterOptions;
        this.defaults = defaults;
        this.saveDefaults = saveDefaults;
        printers = catalog is null ? [] : new List<string>(catalog.Printers);
        canPrint = catalog is null || printers.Count != 0;
        if (defaults is not null && printers.Contains(defaults.Printer)) selectedPrinter = defaults.Printer;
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
        outputCanvas.Children.Add(sheet);
        outputSheet.Child = outputCanvas;
        paperSurface.Child = outputSheet;
        viewport.Content = paperSurface;
        AutomationProperties.SetName(viewport, "紙張預覽");
        AutomationProperties.SetHelpText(viewport, "放大後可按住滑鼠左鍵拖曳紙張，也可用方向鍵捲動。");
        sheet.HorizontalAlignment = HorizontalAlignment.Left;
        sheet.VerticalAlignment = VerticalAlignment.Top;
        viewport.SizeChanged += (_, _) => ResizePage();
        viewport.PropertyChanged += (_, change) =>
        {
            if (change.Property == ScrollViewer.ExtentProperty || change.Property == ScrollViewer.ViewportProperty)
                paperSurface.Cursor = CanPan ? handCursor : null;
        };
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
        AutomationProperties.SetHelpText(direct, "勾選後，按列印會直接送到目前選擇的印表機。");
        direct.IsCheckedChanged += (_, _) => SetPrintHint();
        details.IsCheckedChanged += (_, _) => ArrangeDetails();
        close.Click += (_, _) => Close();
        print.Click += async (_, _) => await Print();
        AutomationProperties.SetLiveSetting(feedback, AutomationLiveSetting.Polite);

        var shell = new DockPanel();
        DockTop(shell, CreateHeader(bank, catalog, selectedPrinter));
        DockTop(shell, CreatePrintSettings());
        DockTop(shell, CreateToolbar());
        var shortcuts = new KeyboardShortcuts(this, () => !printing);
        var footer = new DockPanel();
        var keyboard = shortcuts.CreateKeyboardButton();
        DockPanel.SetDock(keyboard, Dock.Left);
        keyboard.Margin = new Thickness(0, 0, 12, 0);
        footer.Children.Add(keyboard);
        if (scanPreview is not null)
        {
            var showScan = new CheckBox { Content = "顯示支票底圖", IsChecked = true, MinHeight = 40,
                Margin = new Thickness(0, 0, 12, 0) };
            AutomationProperties.SetHelpText(showScan, "底圖只顯示在畫面，列印只輸出套印內容。");
            sheet.Source = scanPreview;
            showScan.IsCheckedChanged += (_, _) => sheet.Source = showScan.IsChecked == true ? scanPreview : bitmap;
            DockPanel.SetDock(showScan, Dock.Left);
            footer.Children.Add(showScan);
            shortcuts.Add("Alt+B", "顯示或隱藏支票底圖", () => showScan.IsChecked = showScan.IsChecked != true,
                showScan, letter: 'B');
        }
        if (saveDefaults is not null)
        {
            AutomationProperties.SetName(save, "設為預設");
            AutomationProperties.SetHelpText(save, "儲存這個版型的印表機、色彩、紙張尺寸、紙張種類、紙匣及直接列印設定。");
            save.Click += (_, _) => SaveDefaults();
            save.Margin = new Thickness(0, 0, 12, 0);
            DockPanel.SetDock(save, Dock.Left);
            footer.Children.Add(save);
            shortcuts.Add("Alt+V", "儲存列印預設值", SaveDefaults, save, () => save.IsEnabled, letter: 'V');
        }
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
            var twoRows = change.NewSize.Width < 620;
            if (twoToolbarRows != twoRows)
            {
                twoToolbarRows = twoRows;
                ArrangeToolbar();
            }
            var wrapSettings = change.NewSize.Width < 900;
            if (twoSettingsRows != wrapSettings)
            {
                twoSettingsRows = wrapSettings;
                ArrangePrintSettings();
            }
            var narrow = change.NewSize.Width < 780;
            if (compact == narrow) return;
            compact = narrow;
            details.IsChecked = !compact;
            ArrangeDetails();
        };
        Opened += async (_, _) =>
        {
            if (Screens.ScreenFromWindow(this) is { } screen)
            {
                Width = Math.Clamp(screen.WorkingArea.Width / screen.Scaling - 24, MinWidth, Width);
                Height = Math.Clamp(screen.WorkingArea.Height / screen.Scaling - 52, MinHeight, Height);
            }
            zoom.Focus();
            ResizePage();
            await ReadPrinterOptions();
        };
        Closing += (_, args) => args.Cancel = printing;
        Deactivated += (_, _) => EndPan();
        Closed += (_, _) =>
        {
            optionsRequest++;
            handCursor.Dispose();
        };
        shortcuts.Add("Ctrl+P", "列印", () => _ = Print(), print, () => print.IsEnabled, letter: 'P');
        shortcuts.Add("Escape", "關閉預覽", Close, close,
            () => !zoom.IsDropDownOpen && !printer.IsDropDownOpen && !color.IsDropDownOpen
                && !paperSize.IsDropDownOpen && !media.IsDropDownOpen && !tray.IsDropDownOpen,
            display: "Esc", letter: 'C');
        shortcuts.Add("Alt+I", "切換印表機", () =>
        {
            printer.Focus();
            printer.IsDropDownOpen = true;
        }, printer, () => printer.IsEnabled, letter: 'I');
        shortcuts.Add("Alt+D", "切換直接列印", () => direct.IsChecked = direct.IsChecked != true,
            direct, () => direct.IsEnabled, letter: 'D');
        shortcuts.Add("Alt+W", "列印後自動關閉", () => autoClose.IsChecked = autoClose.IsChecked != true,
            autoClose, () => autoClose.IsEnabled, letter: 'W');
        shortcuts.Add("Alt+O", "選擇紙張尺寸", () =>
        {
            paperSize.Focus();
            paperSize.IsDropDownOpen = true;
        }, paperSize, () => paperSize.IsEnabled, letter: 'O');
        SetPrinterTip();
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
    }

    private static void DockTop(DockPanel panel, Control child)
    {
        DockPanel.SetDock(child, Dock.Top);
        panel.Children.Add(child);
    }

    private Control CreateHeader(string bank, PrinterCatalog? catalog, string? selectedPrinter)
    {
        var bankName = new TextBlock
        {
            Text = bank, FontSize = 16, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(bankName, bank);
        var label = new TextBlock { Text = "印表機", VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(printer, "印表機");
        AutomationProperties.SetLabeledBy(printer, label);
        AutomationProperties.SetHelpText(printer, "選擇要使用的印表機。");
        printer.ItemTemplate = new FuncDataTemplate<string>((name, _) => new TextBlock
        {
            Text = name, TextTrimming = TextTrimming.CharacterEllipsis
        });
        printer.ItemsSource = printers.ToArray();
        printer.PlaceholderText = catalog is null ? "無法讀取印表機" : "未找到印表機";
        printer.IsEnabled = printers.Count != 0;
        printer.SelectionChanged += async (_, _) =>
        {
            SetPrinterTip();
            if (IsVisible) await ReadPrinterOptions();
        };
        printer.SelectedItem = selectedPrinter is not null && printers.Contains(selectedPrinter)
            ? selectedPrinter : catalog?.DefaultPrinter;

        var printerField = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10 };
        printerField.Children.Add(label);
        Grid.SetColumn(printer, 1);
        printerField.Children.Add(printer);
        UpdatePaperDimensions();
        var report = new StackPanel { Spacing = 2, Children = { bankName, paperDimensions }, VerticalAlignment = VerticalAlignment.Center };
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,2*"), ColumnSpacing = 16 };
        heading.ColumnDefinitions[1].MaxWidth = 440;
        heading.Children.Add(report);
        Grid.SetColumn(printerField, 1);
        heading.Children.Add(printerField);
        return new Border { Child = heading, Classes = { "paper" }, Padding = new Thickness(24, 14, 24, 0) };
    }

    private void SetPrinterTip()
    {
        KeyboardShortcuts.SetHint(printer, "Alt+I", SelectedPrinter, 'I');
        print.IsEnabled = canPrint && !printing && !loadingOptions;
        direct.IsEnabled = !printing && !loadingOptions && SelectedPrinter is not null;
        save.IsEnabled = !printing && optionsAvailable;
        if (SelectedPrinter is null) direct.IsChecked = false;
        SetPrintHint();
    }

    private void SetPrintHint()
    {
        KeyboardShortcuts.SetHint(print, "Ctrl+P", direct.IsChecked == true
            ? $"直接送到 {SelectedPrinter}" : "開啟系統列印設定", 'P');
    }

    private Control CreatePrintSettings()
    {
        foreach (var control in new[] { media, tray })
        {
            control.ItemTemplate = new FuncDataTemplate<PrinterChoice>((choice, _) =>
            {
                var name = new TextBlock { Text = choice?.Label, TextTrimming = TextTrimming.CharacterEllipsis };
                ToolTip.SetTip(name, choice?.Label);
                return name;
            });
            SetChoices(control, [], "請先選擇印表機。");
        }
        paperSize.ItemTemplate = new FuncDataTemplate<PrinterPaper>((choice, _) =>
        {
            var label = new TextBlock { Text = choice?.Label, TextTrimming = TextTrimming.CharacterEllipsis };
            if (choice is not null) ToolTip.SetTip(label, $"{choice.Label} · {choice.Width10 / 10d:0.#} × {choice.Height10 / 10d:0.#} mm");
            return label;
        });
        SetPaperChoices([], "請先選擇印表機。");
        paperSize.SelectionChanged += (_, _) =>
        {
            UpdatePaperDimensions();
            ResizePage();
        };
        foreach (var (control, name) in new[] { (paperSize, "紙張尺寸"), (color, "色彩"), (media, "紙張種類"), (tray, "紙匣") })
        {
            var label = new TextBlock { Text = name };
            control.Height = 44;
            control.MinWidth = 132;
            control.VerticalContentAlignment = VerticalAlignment.Center;
            control.HorizontalAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetName(control, name);
            AutomationProperties.SetLabeledBy(control, label);
            settingsGrid.Children.Add(new StackPanel { Spacing = 4, Children = { label, control } });
        }
        AutomationProperties.SetName(direct, "直接列印");
        AutomationProperties.SetName(autoClose, "列印後自動關閉");
        AutomationProperties.SetHelpText(autoClose, "成功送出列印後，關閉這個預覽視窗。");
        direct.VerticalAlignment = autoClose.VerticalAlignment = VerticalAlignment.Bottom;
        settingsGrid.Children.Add(direct);
        settingsGrid.Children.Add(autoClose);
        ArrangePrintSettings();
        return new Border { Classes = { "paper" }, Padding = new Thickness(24, 12, 24, 0), Child = settingsGrid };
    }

    private void ArrangePrintSettings()
    {
        settingsGrid.ColumnDefinitions = new ColumnDefinitions(twoSettingsRows ? "*,*" : "1.2*,.7*,*,*,Auto,Auto");
        settingsGrid.RowDefinitions = new RowDefinitions(twoSettingsRows ? "Auto,Auto,Auto" : "Auto");
        for (var index = 0; index < settingsGrid.Children.Count; index++)
        {
            Grid.SetColumn(settingsGrid.Children[index], twoSettingsRows ? index % 2 : index);
            Grid.SetRow(settingsGrid.Children[index], twoSettingsRows ? index / 2 : 0);
        }
    }

    private async Task ReadPrinterOptions()
    {
        var request = ++optionsRequest;
        var name = SelectedPrinter;
        var settings = defaults?.Printer == name ? defaults?.Settings : null;
        loadingOptions = name is not null;
        optionsAvailable = false;
        if (defaults is not null)
        {
            direct.IsChecked = false;
            color.SelectedIndex = settings?.Color switch { "mono" => 1, "color" => 2, _ => 0 };
        }
        SetPrinterTip();
        var status = name is null ? "請先選擇印表機。" : "正在讀取印表機的紙張設定…";
        SetChoices(media, [], status);
        SetChoices(tray, [], status);
        SetPaperChoices([], status);
        if (name is null) return;
        try
        {
            var options = await readPrinterOptions(name);
            if (request != optionsRequest) return;
            SetChoices(media, options.Media,
                options.Media.Length == 0 ? "這台印表機未提供可切換的紙張種類。" : "選項由目前的印表機提供。");
            SetChoices(tray, options.Trays,
                options.Trays.Length == 0 ? "這台印表機未提供可切換的紙匣。" : "選擇要從哪個紙匣進紙。");
            var papers = options.Papers ?? [];
            SetPaperChoices(papers, papers.Length == 0 ? "這台印表機未提供其他紙張尺寸。"
                : "切換這次使用的紙張。套印欄位維持原尺寸，超出紙張的內容會裁切。");
            optionsAvailable = true;
            if (settings is not null)
            {
                var mediaAvailable = SelectChoice(media, settings.Media);
                var trayAvailable = SelectChoice(tray, settings.Tray);
                var paperAvailable = string.IsNullOrEmpty(settings.Paper)
                    || SelectPaperSize(settings.Paper);
                direct.IsChecked = settings.Direct && mediaAvailable && trayAvailable && paperAvailable;
                if (!mediaAvailable || !trayAvailable || !paperAvailable)
                    feedback.Text = "先前儲存的紙張尺寸、種類或紙匣已無法使用，請重新選擇。";
            }
        }
        catch (Exception error)
        {
            if (request != optionsRequest) return;
            var failure = $"無法讀取印表機的紙張設定。{error.Message}";
            SetChoices(media, [], failure);
            SetChoices(tray, [], failure);
            SetPaperChoices([], failure);
        }
        finally
        {
            if (request == optionsRequest)
            {
                loadingOptions = false;
                SetPrinterTip();
            }
        }
    }

    private static bool SelectChoice(ComboBox control, string? key)
    {
        if (string.IsNullOrEmpty(key)) return true;
        foreach (var item in control.Items)
        {
            if (item is not PrinterChoice choice || choice.Key != key) continue;
            control.SelectedItem = choice;
            return true;
        }
        return false;
    }

    private PrintSettings CurrentSettings() => new(direct.IsChecked == true,
        color.SelectedIndex switch { 1 => "mono", 2 => "color", _ => "" },
        (media.SelectedItem as PrinterChoice)?.Key ?? "", (tray.SelectedItem as PrinterChoice)?.Key ?? "",
        (paperSize.SelectedItem as PrinterPaper)?.Key ?? "");

    private void SaveDefaults()
    {
        if (!save.IsEnabled || saveDefaults is null || SelectedPrinter is not { } name) return;
        var preferences = new PrintPreferences(name, CurrentSettings());
        try
        {
            saveDefaults(preferences);
            defaults = preferences;
            feedback.Classes.Set("error", false);
            feedback.Text = "已儲存列印預設值。";
        }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException)
        {
            feedback.Classes.Set("error", true);
            feedback.Text = $"無法儲存列印預設值。{error.Message}";
        }
    }

    private void SetChoices(ComboBox control, PrinterChoice[] choices, string help)
    {
        PrinterChoice[] items = [DefaultChoice, .. choices];
        control.ItemsSource = items;
        control.SelectedIndex = 0;
        control.IsEnabled = !printing && choices.Length > 0;
        AutomationProperties.SetHelpText(control, help);
        ToolTip.SetTip(control, help);
    }

    private void SetPaperChoices(PrinterPaper[] choices, string help)
    {
        PrinterPaper[] items = [new("", "依版型尺寸", page.Width10, page.Height10), .. choices];
        paperSize.ItemsSource = items;
        paperSize.SelectedIndex = 0;
        paperSize.IsEnabled = !printing && choices.Length > 0;
        AutomationProperties.SetHelpText(paperSize, help);
        ToolTip.SetTip(paperSize, help);
    }

    private bool SelectPaperSize(string key)
    {
        foreach (var item in paperSize.Items)
        {
            if (item is not PrinterPaper paper || paper.Key != key) continue;
            paperSize.SelectedItem = paper;
            return true;
        }
        return false;
    }

    private void UpdatePaperDimensions()
    {
        var label = page.PaperCode switch { 8 => "A3", 9 or 10 => "A4", 11 => "A5", 1 => "Letter", 5 => "Legal",
            <= 0 or > 118 => "自訂紙張", _ => "報表紙張" };
        var width10 = page.Width10;
        var height10 = page.Height10;
        if (paperSize.SelectedItem is PrinterPaper { Key.Length: > 0 } stock)
        {
            label = "列印紙張";
            width10 = page.Landscape ? stock.Height10 : stock.Width10;
            height10 = page.Landscape ? stock.Width10 : stock.Height10;
        }
        paperDimensions.Text = $"{label} · {width10 / 10d:0.#} × {height10 / 10d:0.#} mm";
        AutomationProperties.SetName(paperDimensions, $"{label}寬 {width10 / 10d:0.#} 毫米，長 {height10 / 10d:0.#} 毫米");
    }

    private Control CreateToolbar()
    {
        SetCommandLabel(details, "套印內容", "≡");
        SetCommandLabel(print, "列印", "⎙", 'P');
        SetCommandLabel(close, "關閉預覽", "×");
        details.Classes.Add("preview-tool");
        foreach (var control in new TemplatedControl[] { zoom, details, print, close })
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

    private static void SetCommandLabel(ContentControl control, string label, string symbol, char? letter = null)
    {
        control.Content = WorkbenchWindow.CommandLabel(letter is { } key ? KeyboardShortcuts.Label(label, key) : label, symbol);
        AutomationProperties.SetName(control, label);
    }

    private void ArrangeToolbar()
    {
        toolbar.ColumnDefinitions = new ColumnDefinitions(twoToolbarRows ? "*,*" : "Auto,Auto,*,Auto,Auto");
        toolbar.RowDefinitions = new RowDefinitions(twoToolbarRows ? "Auto,Auto" : "Auto");
        for (var index = 0; index < toolbar.Children.Count; index++)
        {
            var control = toolbar.Children[index];
            var lowerRow = twoToolbarRows && index >= 2;
            Grid.SetColumn(control, lowerRow ? index - 2 : !twoToolbarRows && index >= 2 ? index + 1 : index);
            Grid.SetRow(control, lowerRow ? 1 : 0);
        }
    }

    private bool CanPan => viewport.Extent.Width > viewport.Viewport.Width || viewport.Extent.Height > viewport.Viewport.Height;

    private void BeginPan(object? sender, PointerPressedEventArgs e)
    {
        if (dragPointer is not null || e.Pointer.Type != PointerType.Mouse
            || !e.GetCurrentPoint(viewport).Properties.IsLeftButtonPressed || !CanPan)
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
        var details = new ScrollViewer { Content = fields, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        AutomationProperties.SetName(details, "套印內容");
        return details;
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
        if (!viewport.IsVisible) EndPan();
        ResizePage();
    }

    private void ResizePage()
    {
        const double pointsToDips = 96d / 72;
        var index = Math.Max(0, zoom.SelectedIndex);
        var reportWidth = page.Width * pointsToDips;
        var reportHeight = page.Height * pointsToDips;
        var width = reportWidth;
        var height = reportHeight;
        if (paperSize.SelectedItem is PrinterPaper { Key.Length: > 0 } stock)
        {
            var width10 = page.Landscape ? stock.Height10 : stock.Width10;
            var height10 = page.Landscape ? stock.Width10 : stock.Height10;
            width = reportWidth * width10 / page.Width10;
            height = reportHeight * height10 / page.Height10;
        }
        if (index == 0 && (viewport.Bounds.Width <= 0 || viewport.Bounds.Height <= 0)) return;
        zoomFactor = index == 0
            ? Math.Clamp(Math.Min((viewport.Bounds.Width - 49) / width, (viewport.Bounds.Height - 49) / height), .1, 1)
            : ZoomFactors[index];
        outputSheet.Width = width * zoomFactor;
        outputSheet.Height = height * zoomFactor;
        sheet.Width = reportWidth * zoomFactor;
        sheet.Height = reportHeight * zoomFactor;
        var centreA4 = page.PaperCode is 9 or 10 && width < reportWidth;
        Canvas.SetLeft(sheet, centreA4 ? (outputSheet.Width - sheet.Width) / 2 : 0);
        scale.Text = $"縮放 {zoomFactor:P0}";
    }

    private async Task Print()
    {
        if (printing || !print.IsEnabled) return;
        var settings = CurrentSettings();
        var closeAfterPrint = false;
        printing = true;
        save.IsEnabled = false;
        print.IsEnabled = close.IsEnabled = printer.IsEnabled = direct.IsEnabled = autoClose.IsEnabled = color.IsEnabled = false;
        paperSize.IsEnabled = media.IsEnabled = tray.IsEnabled = false;
        feedback.Text = settings.Direct ? "正在送出列印…" : "正在開啟列印設定…";
        feedback.Classes.Set("error", false);
        try
        {
            var result = await printPage(TryGetPlatformHandle()?.Handle ?? IntPtr.Zero, SelectedPrinter, settings);
            HasSubmittedPrint |= result.Printed;
            closeAfterPrint = result.Printed && autoClose.IsChecked == true;
            if (result.Printed && result.Printer is { Length: > 0 } actualPrinter)
            {
                if (!printers.Contains(actualPrinter))
                {
                    printers.Add(actualPrinter);
                    printer.ItemsSource = printers.ToArray();
                }
                printer.SelectedItem = actualPrinter;
            }
            feedback.Text = result.Printed ? "已送到列印佇列。" : "已取消列印。";
        }
        catch (Exception error)
        {
            feedback.Classes.Set("error", true);
            feedback.Text = error.Message;
        }
        finally
        {
            printing = false;
            close.IsEnabled = autoClose.IsEnabled = color.IsEnabled = true;
            paperSize.IsEnabled = paperSize.ItemCount > 1;
            media.IsEnabled = media.ItemCount > 1;
            tray.IsEnabled = tray.ItemCount > 1;
            printer.IsEnabled = printers.Count != 0;
            SetPrinterTip();
            if (!closeAfterPrint) print.Focus();
        }
        if (closeAfterPrint) Close();
    }
}
