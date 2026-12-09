using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Media;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ChequeWorkbench.Avalonia;

using var finished = new CancellationTokenSource(TimeSpan.FromSeconds(OperatingSystem.IsLinux() ? 90 : 25));
AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions()).SetupWithoutStarting();
var folder = Directory.CreateTempSubdirectory("ChequeUI-");
try
{
    var templates = Directory.CreateDirectory(Path.Combine(folder.FullName, "templates"));
    File.Copy(Path.Combine(AppContext.BaseDirectory, "template-example.lrf"),
        Path.Combine(templates.FullName, "範例銀行.lrf"));
    Exception? failure = null;
    var completed = false;
    Dispatcher.UIThread.Post(async () =>
    {
        try
        {
            await VerifyForm(folder.FullName);
            await VerifyPreview(folder.FullName);
            await VerifyTemplateDeletion(Path.Combine(folder.FullName, "template-deletion"));
            await VerifyRecordPagination(Path.Combine(folder.FullName, "record-pagination"));
            VerifyScanAlignment();
            completed = true;
        }
        catch (Exception ex) { failure = ex; }
        finally { finished.Cancel(); }
    });
    Dispatcher.UIThread.MainLoop(finished.Token);
    if (failure is not null) throw new InvalidOperationException("Form regression test failed.", failure);
    if (!completed) throw new TimeoutException("Form regression test timed out.");
    VerifyDownloadProgress().GetAwaiter().GetResult();
    VerifyPortableData(folder.FullName);
    Console.WriteLine("PASS: cheque form, print actions, preview, portable data, keyboard navigation, release notes and download progress");
}
finally
{
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    folder.Delete(recursive: true);
}

static async Task VerifyPreview(string folder)
{
    var png = Path.Combine(folder, "test-preview.png");
    var page = await ReportClient.PreparePreview("", new Cheque
    {
        ChequeDate = "2026-12-07",
        StubDate = "2026-12-07",
        Payee = "預覽測試",
        Amount = 1200,
        AmountWords = "壹仟貳佰元整",
        Memo = "存根備註測試"
    }, png);
    if (page.Width is < 251 or > 253 || page.Height is < 651 or > 653
        || page.PaperCode != 256 || page.Width10 != 890 || page.Height10 != 2300
        || !page.Fields.Any(field => field.Value == "1,200.-")
        || !page.Fields.Any(field => field.Value == "存根備註測試")
        || new FileInfo(png).Length == 0)
        throw new InvalidOperationException("Unexpected 89 × 230 mm preview data.");

    using var bitmap = new Bitmap(png);
    var calls = 0;
    const string defaultPrinter = "系統預設印表機";
    const string otherPrinter = "FX ApeosPort-IV C3375 PCL 6（重新導向 1）";
    string? printedTo = null;
    PrintSettings? submittedSettings = null;
    var a4 = page with { PaperCode = 9, Width = 595, Height = 842, Width10 = 2100, Height10 = 2970 };
    var window = new PrintPreviewWindow("合作金庫", a4, bitmap,
        new PrinterCatalog([defaultPrinter, otherPrinter], defaultPrinter), defaultPrinter, (_, printer, settings) =>
    {
        calls++;
        printedTo = printer;
        submittedSettings = settings;
        return Task.FromResult(calls == 2 ? new PrintResult(true, defaultPrinter) : new PrintResult(false, null));
    }, name => Task.FromResult(name == otherPrinter
        ? new PrinterOptions([new("285", "厚紙1（106–169 g/m²）"), new("280", "厚紙2（170–256 g/m²）")],
            [new("257", "外送紙匣"), new("1", "紙匣 1")],
            [new("197", "支票 (89x230mm)", 890, 2300), new("8", "A3", 2970, 4200)])
        : new PrinterOptions([], [])));
    window.Show();
    await Task.Delay(50);
    var printer = Named<ComboBox>(window, "印表機");
    Require(window, printer.SelectedItem is defaultPrinter && window.SelectedPrinter is defaultPrinter);
    Require(window, AutomationProperties.GetAcceleratorKey(printer) == "Alt+I");
    Press(window, Key.I, KeyModifiers.Alt);
    Require(window, printer.IsDropDownOpen);
    Press(window, Key.Escape);
    Require(window, window.IsVisible);
    printer.IsDropDownOpen = false;
    printer.SelectedItem = otherPrinter;
    var zoom = Named<ComboBox>(window, "預覽縮放");
    zoom.SelectedItem = "150%";
    window.MouseWheel(new Point(300, 300), new Vector(0, 1), RawInputModifiers.Control);
    Require(window, Controls<TextBlock>(window).Any(text => text.Text?.Contains("200%") == true));
    window.MouseWheel(new Point(300, 300), new Vector(0, -1), RawInputModifiers.None);
    Require(window, zoom.SelectedItem is "200%");
    window.MouseWheel(new Point(300, 300), new Vector(0, -1), RawInputModifiers.Control);
    Require(window, zoom.SelectedItem is "150%");
    var print = Named<Button>(window, "列印");
    var close = Named<Button>(window, "關閉預覽");
    var details = Named<global::Avalonia.Controls.Primitives.ToggleButton>(window, "套印內容");
    var direct = Named<CheckBox>(window, "直接列印");
    var autoClose = Named<CheckBox>(window, "列印後自動關閉");
    Require(window, autoClose.IsChecked == true && AutomationProperties.GetAcceleratorKey(autoClose) == "Alt+W"
        && autoClose.Parent is Control settingsGrid && autoClose.Bounds.Right <= settingsGrid.Bounds.Width);
    var color = Named<ComboBox>(window, "色彩");
    var media = Named<ComboBox>(window, "紙張種類");
    var tray = Named<ComboBox>(window, "紙匣");
    var paperSize = Named<ComboBox>(window, "紙張尺寸");
    Require(window, paperSize.IsEnabled && paperSize.SelectedItem is PrinterPaper { Key: "", Width10: 2100 }
        && paperSize.Items.OfType<PrinterPaper>().Any(option => option is { Key: "197", Width10: 890, Height10: 2300 }));
    Require(window, media.IsEnabled && media.Items.OfType<PrinterChoice>().Any(option => option.Key == "280"));
    Require(window, tray.IsEnabled && tray.Items.OfType<PrinterChoice>().Any(option => option.Label == "外送紙匣"));
    Require(window, AutomationProperties.GetAcceleratorKey(zoom) == "Alt+Z"
        && AutomationProperties.GetAcceleratorKey(direct) == "Alt+D"
        && AutomationProperties.GetAcceleratorKey(details) == "Alt+T"
        && AutomationProperties.GetAcceleratorKey(print) == "Ctrl+P"
        && AutomationProperties.GetAccessKey(print) == "Alt+P"
        && AutomationProperties.GetAcceleratorKey(close) == "Esc");
    Require(window, HasText(window, "列印 (&P)") && HasText(window, "關閉預覽")
        && HasText(window, "A4 · 210 × 297 mm") && HasText(window, "套印內容") && !HasText(window, "手掌工具"));
    Require(window, zoom.Bounds.Y == details.Bounds.Y && zoom.Bounds.Y == print.Bounds.Y
        && print.Bounds.Y == close.Bounds.Y && zoom.Bounds.Height == close.Bounds.Height);
    Require(window, HasText(window, "≡") && HasText(window, "⎙") && HasText(window, "×"));

    await Task.Delay(40);
    var viewport = Named<ScrollViewer>(window, "紙張預覽");
    viewport.Offset = default;
    var start = new Point(250, 300);
    var end = new Point(150, 225);
    window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
    window.MouseMove(end, RawInputModifiers.LeftMouseButton);
    window.MouseUp(end, MouseButton.Left, RawInputModifiers.None);
    Require(window, viewport.Offset == new Vector(100, 75));
    window.MouseMove(start, RawInputModifiers.None);
    Require(window, viewport.Offset == new Vector(100, 75));
    window.MouseDown(end, MouseButton.Left, RawInputModifiers.None);
    window.MouseMove(new Point(340, 390), RawInputModifiers.LeftMouseButton);
    window.MouseUp(new Point(340, 390), MouseButton.Left, RawInputModifiers.None);
    Require(window, viewport.Offset == default);

    window.Width = 460;
    await Task.Delay(60);
    Require(window, zoom.Bounds.Y == details.Bounds.Y && print.Bounds.Y == close.Bounds.Y
        && print.Bounds.Y > zoom.Bounds.Y && print.Bounds.X == zoom.Bounds.X
        && details.Bounds.X == close.Bounds.X);
    Press(window, Key.T, KeyModifiers.Alt);
    Require(window, !viewport.IsEffectivelyVisible);
    Press(window, Key.T, KeyModifiers.Alt);
    Require(window, viewport.IsEffectivelyVisible);
    Press(window, Key.D0, KeyModifiers.Control);
    Require(window, zoom.SelectedItem is "符合視窗");
    Press(window, Key.D1, KeyModifiers.Control);
    Require(window, zoom.SelectedItem is "100%");
    Press(window, Key.OemPlus, KeyModifiers.Control);
    Require(window, zoom.SelectedItem is "125%");
    Press(window, Key.Subtract, KeyModifiers.Control);
    Require(window, zoom.SelectedItem is "100%");
    Press(window, Key.Z, KeyModifiers.Alt);
    Require(window, zoom.IsDropDownOpen);
    Press(window, Key.Escape);
    Require(window, window.IsVisible);
    zoom.IsDropDownOpen = false;
    tray.IsDropDownOpen = true;
    Press(window, Key.Escape);
    Require(window, window.IsVisible);
    tray.IsDropDownOpen = false;
    Press(window, Key.O, KeyModifiers.Alt);
    Require(window, paperSize.IsDropDownOpen);
    Press(window, Key.Escape);
    Require(window, window.IsVisible);
    paperSize.IsDropDownOpen = false;
    Press(window, Key.F1);
    await Task.Delay(40);
    var shortcutHelp = window.OwnedWindows.Single(dialog => dialog.Title == "鍵盤操作");
    Require(shortcutHelp, HasText(shortcutHelp, "Ctrl+P / Alt+P") && HasText(shortcutHelp, "切換印表機")
        && Named<TextBox>(shortcutHelp, "輸入按鈕代號").IsFocused);
    Press(shortcutHelp, Key.Escape);
    Press(window, Key.P, KeyModifiers.Control);
    Require(window, calls == 1 && printedTo is otherPrinter && HasText(window, "已取消列印。")
        && submittedSettings == new PrintSettings(false, "", "", "") && window.IsVisible && !window.HasSubmittedPrint);
    Press(window, Key.W, KeyModifiers.Alt);
    Require(window, autoClose.IsChecked == false);
    Press(window, Key.D, KeyModifiers.Alt);
    Require(window, direct.IsChecked == true);
    color.SelectedIndex = 1;
    media.SelectedIndex = 2;
    tray.SelectedIndex = 1;
    var sheet = Named<Image>(window, "套印紙張預覽");
    var originalWidth = sheet.Width;
    paperSize.SelectedItem = paperSize.Items.OfType<PrinterPaper>().Single(option => option.Key == "197");
    if (sheet.Parent is not Canvas { Parent: Border stock })
        throw new InvalidOperationException("找不到套印紙張的裁切範圍。");
    Require(window, sheet.Width == originalWidth && stock.Width < sheet.Width
        && Math.Abs(Canvas.GetLeft(sheet) - (stock.Width - sheet.Width) / 2) < .001);
    paperSize.SelectedItem = paperSize.Items.OfType<PrinterPaper>().Single(option => option.Key == "8");
    Require(window, sheet.Width == originalWidth && stock.Width > sheet.Width && Canvas.GetLeft(sheet) == 0);
    window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.Alt);
    Require(window, calls == 2 && printedTo is otherPrinter && window.SelectedPrinter is defaultPrinter
        && submittedSettings == new PrintSettings(true, "mono", "280", "257", "8")
        && window.IsVisible && window.HasSubmittedPrint);
    Require(window, !tray.IsEnabled && tray.SelectedIndex == 0
        && !paperSize.IsEnabled && paperSize.SelectedItem is PrinterPaper { Key: "" });
    await SelectSingleKey(window, "p");
    Require(window, calls == 3 && printedTo is defaultPrinter && window.OwnedWindows.Count == 0
        && submittedSettings == new PrintSettings(true, "mono", "", ""));
    Press(window, Key.Escape);
    Require(window, !window.IsVisible);

    foreach (var directPrint in new[] { false, true })
    {
        var completed = new TaskCompletionSource<PrintResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        var preview = new PrintPreviewWindow("合作金庫", page, bitmap,
            new PrinterCatalog([defaultPrinter], defaultPrinter), defaultPrinter, (_, _, settings) =>
            {
                if (settings.Direct != directPrint)
                    return Task.FromException<PrintResult>(new InvalidOperationException("列印模式不符"));
                if (++attempts == 1)
                    return Task.FromException<PrintResult>(new InvalidOperationException("無法送出測試列印"));
                return completed.Task;
            }, _ => Task.FromResult(new PrinterOptions([], [])));
        preview.Show();
        await Task.Delay(30);
        var checkbox = Named<CheckBox>(preview, "列印後自動關閉");
        Require(preview, checkbox.IsChecked == true);
        Named<CheckBox>(preview, "直接列印").IsChecked = directPrint;
        Click(preview, "列印");
        Require(preview, preview.IsVisible && checkbox.IsEnabled && !preview.HasSubmittedPrint
            && HasText(preview, "無法送出測試列印"));
        Click(preview, "列印");
        Require(preview, preview.IsVisible && !checkbox.IsEnabled);
        preview.Close();
        Require(preview, preview.IsVisible);
        completed.SetResult(new PrintResult(true, otherPrinter));
        for (var attempt = 0; attempt < 50 && preview.IsVisible; attempt++) await Task.Delay(10);
        Require(preview, !preview.IsVisible && preview.HasSubmittedPrint && preview.SelectedPrinter == otherPrinter);
    }

    var preset = new PrintPreferences(otherPrinter, new PrintSettings(true, "", "514", "4"));
    preset.Save(folder);
    var layout = Path.Combine(folder, "cheque.lrf");
    var layoutPreset = preset with { Settings = preset.Settings with { Paper = "197" } };
    layoutPreset.SaveForLayout(layout);
    var customPage = page with { PaperCode = 256, Width10 = 850, Height10 = 2280 };
    var withDefaults = new PrintPreviewWindow("合作金庫", customPage, bitmap,
        new PrinterCatalog([defaultPrinter, otherPrinter], defaultPrinter), defaultPrinter, (_, printerName, settings) =>
    {
        printedTo = printerName;
        submittedSettings = settings;
        return Task.FromResult(new PrintResult(false, null));
    }, _ => Task.FromResult(new PrinterOptions([new("514", "厚紙1")], [new("4", "紙盤5(手送)")],
        [new("9", "A4", 2100, 2970), new("197", "支票", 890, 2300)])),
        defaults: PrintPreferences.LoadForLayout(layout), saveDefaults: preferences => preferences.SaveForLayout(layout));
    withDefaults.Show();
    await Task.Delay(40);
    Require(withDefaults, withDefaults.SelectedPrinter == otherPrinter
        && Named<CheckBox>(withDefaults, "直接列印").IsChecked == true
        && (Named<ComboBox>(withDefaults, "紙張種類").SelectedItem as PrinterChoice)?.Key == "514"
        && (Named<ComboBox>(withDefaults, "紙匣").SelectedItem as PrinterChoice)?.Key == "4"
        && (Named<ComboBox>(withDefaults, "紙張尺寸").SelectedItem as PrinterPaper)?.Key == "197"
        && HasText(withDefaults, "列印紙張 · 89 × 230 mm"));
    Press(withDefaults, Key.P, KeyModifiers.Control);
    Require(withDefaults, printedTo == otherPrinter && submittedSettings == layoutPreset.Settings);
    Named<CheckBox>(withDefaults, "直接列印").IsChecked = false;
    Named<ComboBox>(withDefaults, "紙張尺寸").SelectedIndex = 1;
    Click(withDefaults, "設為預設");
    Require(withDefaults, PrintPreferences.LoadForLayout(layout) == preset with { Settings = preset.Settings with { Direct = false, Paper = "9" } }
        && PrintPreferences.Load(folder) == preset);
    Named<ComboBox>(withDefaults, "印表機").SelectedItem = defaultPrinter;
    Require(withDefaults, Named<ComboBox>(withDefaults, "紙張種類").SelectedIndex == 0
        && Named<ComboBox>(withDefaults, "紙匣").SelectedIndex == 0
        && Named<CheckBox>(withDefaults, "直接列印").IsChecked == false);
    withDefaults.Close();

    var empty = new PrintPreviewWindow("合作金庫", page, bitmap, new PrinterCatalog([], ""), null,
        (_, _, _) => throw new InvalidOperationException("Print must be disabled without printers."));
    empty.Show();
    await Task.Delay(30);
    Require(empty, !Named<Button>(empty, "列印").IsEnabled && !Named<ComboBox>(empty, "印表機").IsEnabled
        && !Named<CheckBox>(empty, "直接列印").IsEnabled);
    Press(empty, Key.P, KeyModifiers.Control);
    empty.Close();
}

static void VerifyScanAlignment()
{
    const int width = 210, height = 297;
    var pixels = new byte[width * height * 4];
    for (var y = 40; y < 235; y++)
        for (var x = 28; x < 113; x++)
            pixels[(y * width + x) * 4] = 180;
    var edges = ScanAlignmentWindow.FindEdges(pixels, width * 4, width, height);
    if (edges is not { } found || Math.Abs(found.Left * width - 28) > .01 || Math.Abs(found.Right * width - 113) > .01)
        throw new InvalidOperationException("The cheque edges were not detected within the A4 scan.");
    var full = ScanPlacement.FullPage(210, 297, found.Left * width, found.Right * width);
    var cropped = ScanPlacement.Cropped(85, 195, 40);
    if (Math.Abs(full.CenterMm - 70.5) > .01 || full.TopMm != 0
        || cropped.CenterMm != 42.5 || cropped.TopMm != 40 || cropped.WidthMm != 85)
        throw new InvalidOperationException("The scan placement did not preserve the cheque dimensions.");
}

static void VerifyPortableData(string folder)
{
    var legacy = Directory.CreateDirectory(Path.Combine(folder, "legacy")).FullName;
    var data = Path.Combine(folder, "data");
    var oldStore = new ChequeStore(Path.Combine(legacy, "cheques.sqlite3"));
    oldStore.Save(new Cheque { Payee = "遷移測試" });
    var oldTemplates = Directory.CreateDirectory(Path.Combine(legacy, "templates")).FullName;
    var template = Path.Combine(AppContext.BaseDirectory, "template-example.lrf");
    File.Copy(template, Path.Combine(legacy, "cheque.lrf"));
    File.Copy(template, Path.Combine(oldTemplates, "自訂銀行.lrf"));
    var oldArchive = Directory.CreateDirectory(Path.Combine(oldTemplates, PortableData.ArchivedTemplates)).FullName;
    File.Copy(template, Path.Combine(oldArchive, "退出版型.lrf"));

    PortableData.Prepare(data, legacy);
    var newStore = new ChequeStore(Path.Combine(data, "cheques.sqlite3"));
    if (newStore.Search("").Single().Payee != "遷移測試"
        || !File.ReadAllBytes(Path.Combine(data, "cheque.lrf")).SequenceEqual(File.ReadAllBytes(template))
        || !File.Exists(Path.Combine(data, "templates", "自訂銀行.lrf"))
        || !File.Exists(Path.Combine(data, "templates", PortableData.ArchivedTemplates, "退出版型.lrf")))
        throw new InvalidOperationException("The portable data import was incomplete.");

    newStore.Save(new Cheque { Payee = "新版紀錄" });
    oldStore.Save(new Cheque { Payee = "舊版新增" });
    PortableData.Prepare(data, legacy);
    if (newStore.Search("新版紀錄").Count != 1 || newStore.Search("舊版新增").Count != 0
        || oldStore.Search("遷移測試").Count != 1)
        throw new InvalidOperationException("An existing database was overwritten during import.");
}

static async Task VerifyTemplateDeletion(string folder)
{
    var templates = Directory.CreateDirectory(Path.Combine(folder, "templates")).FullName;
    const string template = "舊銀行";
    var active = Path.Combine(templates, template + ".lrf");
    var archived = Path.Combine(templates, PortableData.ArchivedTemplates, template + ".lrf");
    File.Copy(Path.Combine(AppContext.BaseDirectory, "template-example.lrf"), active);
    var original = File.ReadAllBytes(active);
    var store = new ChequeStore(Path.Combine(folder, "cheques.sqlite3"));
    var entry = store.Save(new Cheque { TemplateId = template, Amount = 4567, ChequeDate = "2026-12-07",
        Extra = new Dictionary<string, string> { ["REFERENCE"] = "舊紀錄", ["DATE_DUE"] = "2026-12-09" } });
    var window = new WorkbenchWindow(folder);
    window.Show();
    await Ready(window);
    var bank = Named<ComboBox>(window, "銀行版型");
    var manage = Named<Button>(window, "管理版型");
    var menu = (MenuFlyout)manage.Flyout!;
    var remove = MenuCommand(menu, "版型檔案", "移除目前版型…");
    Require(window, remove.IsEnabled);
    bank.SelectedItem = template;
    await Ready(window);
    Require(window, remove.IsEnabled);

    Press(window, Key.K, KeyModifiers.Control | KeyModifiers.Shift);
    await Ready(window);
    Require(window, PortableData.ReadDefaultTemplate(folder) == template);
    window.Close();

    window = new WorkbenchWindow(folder);
    window.Show();
    await Ready(window);
    bank = Named<ComboBox>(window, "銀行版型");
    manage = Named<Button>(window, "管理版型");
    menu = (MenuFlyout)manage.Flyout!;
    remove = MenuCommand(menu, "版型檔案", "移除目前版型…");
    Require(window, bank.SelectedItem is template && remove.IsEnabled);

    Press(window, Key.Delete, KeyModifiers.Control | KeyModifiers.Shift);
    var confirmation = window.OwnedWindows.Single(dialog => dialog.Title == "移除銀行版型");
    Click(confirmation, "取消");
    await Ready(window);
    Require(window, File.Exists(active) && !File.Exists(archived) && bank.SelectedItem is template);

    Press(window, Key.Delete, KeyModifiers.Control | KeyModifiers.Shift);
    confirmation = window.OwnedWindows.Single(dialog => dialog.Title == "移除銀行版型");
    Click(confirmation, "移除");
    await Ready(window);
    Require(window, !File.Exists(active) && File.ReadAllBytes(archived).SequenceEqual(original)
        && !bank.Items.Contains(template) && bank.SelectedItem is "合作金庫" && remove.IsEnabled);
    window.Close();

    var reopened = new WorkbenchWindow(folder);
    reopened.Show();
    await Ready(reopened);
    Require(reopened, Named<ComboBox>(reopened, "銀行版型").SelectedItem is "合作金庫");
    var history = Named<ListBox>(reopened, "支票紀錄");
    history.SelectedIndex = 0;
    Press(reopened, Key.O, KeyModifiers.Control);
    await Ready(reopened);
    bank = Named<ComboBox>(reopened, "銀行版型");
    Require(reopened, HasText(reopened, $"已載入紀錄 #{entry.Id}") && Named<TextBox>(reopened, "參考編號").Text == "舊紀錄"
        && bank.SelectedItem == null && bank.PlaceholderText == "舊銀行（已刪除）" && !bank.Items.Contains(template));
    Press(reopened, Key.P, KeyModifiers.Control);
    for (var attempt = 0; attempt < 300 && reopened.OwnedWindows.Count == 0; attempt++)
        await Task.Delay(20);
    var preview = reopened.OwnedWindows.Single(dialog => dialog.Title == "列印預覽");
    Require(preview, HasText(preview, "舊紀錄"));
    Press(preview, Key.Escape);
    await Ready(reopened);
    Press(reopened, Key.N, KeyModifiers.Control);
    await Ready(reopened);
    Require(reopened, bank.SelectedItem is "合作金庫" && string.IsNullOrEmpty(Amount(reopened).Text));
    var legacy = store.Save(new Cheque { Payee = "預設版型舊紀錄", Amount = 100, ChequeDate = "2026-12-09" });
    Press(reopened, Key.F, KeyModifiers.Control | KeyModifiers.Shift);
    Press(reopened, Key.Delete, KeyModifiers.Control | KeyModifiers.Shift);
    confirmation = reopened.OwnedWindows.Single(dialog => dialog.Title == "移除銀行版型");
    Click(confirmation, "移除");
    await Ready(reopened);
    Require(reopened, bank.ItemCount == 0 && bank.SelectedItem is null &&
        File.Exists(Path.Combine(folder, "templates", PortableData.ArchivedTemplates, "合作金庫.lrf"))
        && !Action(reopened, "儲存紀錄").IsEffectivelyEnabled);
    reopened.Close();

    var empty = new WorkbenchWindow(folder);
    empty.Show();
    await Ready(empty);
    bank = Named<ComboBox>(empty, "銀行版型");
    Require(empty, bank.ItemCount == 0 && !Action(empty, "儲存紀錄").IsEffectivelyEnabled);
    var archive = Named<ListBox>(empty, "支票紀錄");
    archive.SelectedItem = archive.Items.OfType<Cheque>().Single(record => record.Id == legacy.Id);
    Click(empty, "開啟這筆紀錄");
    await Ready(empty);
    Require(empty, bank.PlaceholderText == "合作金庫（已刪除）"
        && Named<TextBox>(empty, "支票抬頭").Text == "預設版型舊紀錄");
    Press(empty, Key.P, KeyModifiers.Control);
    for (var attempt = 0; attempt < 300 && empty.OwnedWindows.Count == 0; attempt++)
        await Task.Delay(20);
    var legacyPreview = empty.OwnedWindows.OfType<PrintPreviewWindow>().Single();
    Require(legacyPreview, HasText(legacyPreview, "預設版型舊紀錄"));
    Press(legacyPreview, Key.Escape);
    await Ready(empty);
    empty.Close();
}

static async Task VerifyRecordPagination(string folder)
{
    Directory.CreateDirectory(folder);
    var store = new ChequeStore(Path.Combine(folder, "cheques.sqlite3"));
    for (var index = 1; index <= 21; index++)
        store.Save(new Cheque { Payee = $"測試紀錄 {index:00}", Amount = index, ChequeDate = "2026-12-09" });
    var window = new WorkbenchWindow(folder);
    window.Show();
    await Ready(window);
    var archive = Named<ListBox>(window, "支票紀錄");
    var previous = Action(window, "上一頁");
    var next = Action(window, "下一頁");
    Require(window, archive.ItemCount == 20 && ((Cheque)archive.Items[0]!).Id == 21
        && HasText(window, "共 21 筆") && HasText(window, "第 1／2 頁") && !previous.IsEnabled && next.IsEnabled);
    Click(window, "下一頁");
    Require(window, archive.ItemCount == 1 && ((Cheque)archive.Items[0]!).Id == 1
        && HasText(window, "第 2／2 頁") && previous.IsEnabled && !next.IsEnabled);
    Click(window, "上一頁");
    Require(window, archive.ItemCount == 20 && HasText(window, "第 1／2 頁"));
    Click(window, "下一頁");
    archive.SelectedIndex = 0;
    Click(window, "刪除紀錄…");
    var confirm = window.OwnedWindows.Single(dialog => dialog.Title == "刪除支票紀錄");
    Click(confirm, "取消");
    await Ready(window);
    Require(window, store.Search("").Count == 21 && archive.ItemCount == 1);
    Click(window, "刪除紀錄…");
    confirm = window.OwnedWindows.Single(dialog => dialog.Title == "刪除支票紀錄");
    Click(confirm, "刪除");
    await Ready(window);
    Require(window, store.Search("").Count == 20 && store.Search("測試紀錄 01").Count == 0
        && archive.ItemCount == 20 && !next.IsEffectivelyVisible && !previous.IsEffectivelyVisible);
    Named<TextBox>(window, "搜尋支票紀錄").Text = "測試紀錄 21";
    Click(window, "搜尋");
    Require(window, archive.ItemCount == 1 && ((Cheque)archive.Items[0]!).Id == 21 && HasText(window, "共 1 筆"));
    window.Close();
}

static async Task VerifyForm(string folder)
{
    Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
    var window = new WorkbenchWindow(folder);
    window.Show();
    await Ready(window);
    Require(window, HasText(window, "尚無支票紀錄") && !HasText(window, "尚未儲存"));
    Require(window, Controls<Button>(window).Where(button => button.TemplatedParent is null)
        .All(button => !string.IsNullOrWhiteSpace(AutomationProperties.GetAcceleratorKey(button))));
    Require(window, HasText(window, "銀行版型") && !HasText(window, "銀行版型 (&B)")
        && HasText(window, "儲存紀錄") && HasText(window, "預覽與列印 (&P)"));

    Press(window, Key.N, KeyModifiers.Control);
    Require(window, HasText(window, "新增支票。"));
    await Task.Delay(40);

    VerifyTabOrder(window);
    var payee = Named<TextBox>(window, "支票抬頭");
    var stub = Named<TextBox>(window, "存根抬頭");
    payee.Focus();
    window.KeyTextInput("p");
    Require(window, payee.Text == "p" && window.OwnedWindows.Count == 0);
    payee.Text = "測試抬頭";
    Require(window, stub.Text == payee.Text);
    stub.Text = "不同存根";
    payee.Text = "支票新抬頭";
    Require(window, stub.Text == "不同存根");

    Press(window, Key.P, KeyModifiers.Control);
    Require(window, HasText(window, "請輸入金額。") && Amount(window).IsFocused
        && AmountErrorFrameVisible(window)
        && AutomationProperties.GetHelpText(Amount(window)) == "請輸入金額。");
    var direct = Action(window, "直接列印");
    var preview = Action(window, "預覽與列印");
    Require(window, direct.Parent == preview.Parent && direct.Bounds.X < preview.Bounds.X);
    Press(window, Key.P, KeyModifiers.Control | KeyModifiers.Shift);
    Require(window, HasText(window, "請輸入金額。") && Amount(window).IsFocused && AmountErrorFrameVisible(window));
    Amount(window).Text = "10001";
    Require(window, HasText(window, "尚未儲存") && !HasText(window, "請輸入金額。")
        && !AmountErrorFrameVisible(window));
    Press(window, Key.W, KeyModifiers.Alt);
    Require(window, Words(window).Text == "壹萬零壹元整");
    Words(window).Text = "手動輸入";
    Press(window, Key.R, KeyModifiers.Control);
    Require(window, Words(window).Text == "壹萬零壹元整");
    await SelectSingleKey(window, "P");
    var started = DateTime.UtcNow;
    while (!window.OwnedWindows.OfType<PrintPreviewWindow>().Any() && DateTime.UtcNow - started < TimeSpan.FromSeconds(12))
        await Task.Delay(30);
    var printPreview = window.OwnedWindows.OfType<PrintPreviewWindow>().Single();
    Press(printPreview, Key.Escape);
    await Ready(window);
    Press(window, Key.S, KeyModifiers.Control);
    Require(window, HasText(window, "已儲存紀錄 #1") && Whole(window).IsChecked == true
        && !HasText(window, "尚未儲存"));

    Amount(window).Text = "10002";
    Click(window, "儲存紀錄");
    var history = Named<ListBox>(window, "支票紀錄");
    Require(window, HasText(window, "已儲存紀錄 #1") && history.ItemCount == 1);
    Click(window, "新增支票");
    Require(window, HasText(window, "新增支票。") && Whole(window).IsChecked == false
        && string.IsNullOrEmpty(Amount(window).Text));

    history.SelectedIndex = 0;
    Click(window, "開啟這筆紀錄");
    await Ready(window);
    Require(window, HasText(window, "已載入紀錄 #1") && Amount(window).Text == "10002"
        && Words(window).Text == "壹萬零貳元整" && Whole(window).IsChecked == true);
    VerifySelectedWords(window);
    Require(window, Named<TextBox>(window, "支票抬頭").Text == "支票新抬頭"
        && Named<TextBox>(window, "存根抬頭").Text == "不同存根");

    var bank = Named<ComboBox>(window, "銀行版型");
    Press(window, Key.B, KeyModifiers.Alt);
    Require(window, bank.IsDropDownOpen);
    bank.IsDropDownOpen = false;
    bank.SelectedItem = "範例銀行";
    await Ready(window);
    Require(window, bank.SelectedItem is "範例銀行" && !Controls<CheckBox>(window).Any());
    bank.SelectedItem = "合作金庫";
    await Ready(window);
    Require(window, bank.SelectedItem is "合作金庫" && Whole(window).IsChecked == false);

    Amount(window).Text = "0";
    Click(window, "儲存紀錄");
    Require(window, HasText(window, "金額須為 1 至 9,999,999,999 的整數，請輸入半形數字。")
        && Amount(window).IsFocused && AmountErrorFrameVisible(window) && history.ItemCount == 1);
    Amount(window).Text = "";

    window.Width = 440;
    await Task.Delay(80);
    var archiveTab = Named<RadioButton>(window, "支票紀錄");
    Require(window, archiveTab.IsEffectivelyVisible && !history.IsEffectivelyVisible);
    Press(window, Key.D2, KeyModifiers.Alt);
    Require(window, history.IsEffectivelyVisible && !Amount(window).IsEffectivelyVisible);
    var search = Named<TextBox>(window, "搜尋支票紀錄");
    Require(window, search.IsFocused);
    Press(window, Key.F6);
    Require(window, !history.IsEffectivelyVisible);
    Press(window, Key.F, KeyModifiers.Control);
    Require(window, search.IsFocused);
    search.Text = "找不到的測試關鍵字";
    Press(window, Key.F, KeyModifiers.Control | KeyModifiers.Shift);
    Require(window, HasText(window, "找不到符合的紀錄") && !Named<Button>(window, "開啟這筆紀錄").IsEffectivelyEnabled);
    search.Text = "";
    Click(window, "搜尋");
    history.SelectedIndex = 0;
    Press(window, Key.O, KeyModifiers.Control);
    await Ready(window);
    Require(window, Amount(window).IsEffectivelyVisible && !history.IsEffectivelyVisible);
    Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
    await Task.Delay(40);
    Require(window, window.ActualThemeVariant == ThemeVariant.Dark && HasText(window, "編輯支票 #1"));
    VerifySelectedWords(window);
    await VerifyHelpAndUpdate(window);
    window.Close();
}

static async Task VerifyHelpAndUpdate(WorkbenchWindow window)
{
    var help = Named<Button>(window, "說明");
    var items = ((MenuFlyout)help.Flyout!).Items.OfType<MenuItem>();
    Require(window, items.All(item => item.InputGesture is not null));
    Press(window, Key.H, KeyModifiers.Alt);
    Require(window, help.Flyout!.IsOpen);
    help.Flyout!.Hide();
    var manage = Named<Button>(window, "管理版型");
    Press(window, Key.M, KeyModifiers.Alt);
    var menu = (MenuFlyout)manage.Flyout!;
    Require(window, menu.IsOpen
        && menu.Items.OfType<MenuItem>().Select(item => item.Header).SequenceEqual(
            new[] { "編輯套印位置…", "掃描底圖", "設為預設版型", "版型檔案" }));
    Require(window, AutomationProperties.GetAcceleratorKey(MenuCommand(menu, "掃描底圖", "儲存支票底圖…")) == "Ctrl+Shift+G"
        && AutomationProperties.GetAcceleratorKey(MenuCommand(menu, "掃描底圖", "用 A4 底圖置中…")) == "Ctrl+Shift+J"
        && AutomationProperties.GetAcceleratorKey(MenuCommand(menu, "版型檔案", "匯入版型…")) == "Ctrl+I");
    menu.Hide();
    Press(window, Key.F1);
    await Task.Delay(40);
    var keyboard = window.OwnedWindows.Single(dialog => dialog.Title == "鍵盤操作");
    Require(keyboard, HasText(keyboard, "Ctrl+P / Alt+P") && HasText(keyboard, "預覽與列印"));
    Press(keyboard, Key.Escape);
    await Ready(window);
    Press(window, Key.A, KeyModifiers.Alt);
    await Task.Delay(40);
    Require(window, window.Title == $"印支票 · v{AppUpdate.Version}");
    var about = window.OwnedWindows.Single(dialog => dialog.Title == "關於印支票");
    Require(about, Controls<HyperlinkButton>(about).Any(link => AutomationProperties.GetName(link) == "GitHub 專案"
        && link.NavigateUri?.AbsoluteUri == "https://github.com/eric2100/checkbook"
        && AutomationProperties.GetAcceleratorKey(link) == "Alt+G"));
    Press(about, Key.Escape);
    await Ready(window);

    const string digest = "sha256:ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad";
    var body = "## 調整項目\n" + string.Join('\n', Enumerable.Repeat("- 保留原有版型", 32));
    var assetNames = new Dictionary<AppUpdate.Distribution, string>
    {
        [AppUpdate.Distribution.Windows] = "checkbook.exe",
        [AppUpdate.Distribution.UbuntuPortable] = "ChequeWorkbench-Avalonia-ubuntu-x64.tar.gz",
        [AppUpdate.Distribution.UbuntuDeb] = "chequeworkbench_99.2.0_amd64.deb"
    };
    var assets = assetNames.Values.Select(name => new { name, size = 3, digest }).ToList();
    assets.Insert(0, new { name = "chequeworkbench_99.1.0_amd64.deb", size = 3, digest });
    const string previousWindows = "Checkbook-Avalonia-win-x64.exe";
    const string legacyWindows = "ChequeWorkbench-Avalonia-win-x64.exe";
    assets.Insert(0, new { name = previousWindows, size = 3, digest });
    assets.Insert(0, new { name = legacyWindows, size = 3, digest });
    var json = JsonSerializer.Serialize(new { tag_name = "v99.2.0", body, assets });
    foreach (var (distribution, name) in assetNames)
    {
        var selected = AppUpdate.ReadRelease(json, distribution);
        Require(window, selected?.Asset == name && selected.PackageVersion == "99.2.0");
    }
    var windows = AppUpdate.Distribution.Windows;
    var windowsName = assetNames[windows];
    var previousRelease = json.Replace(windowsName, "unused.exe");
    Require(window, AppUpdate.ReadRelease(previousRelease, windows)?.Asset == previousWindows);
    Require(window, AppUpdate.ReadRelease(previousRelease.Replace(previousWindows, "unused.exe"), windows)?.Asset == legacyWindows);
    Require(window, AppUpdate.IsWindowsUpdateTarget(windowsName)
        && AppUpdate.IsWindowsUpdateTarget(previousWindows)
        && AppUpdate.IsWindowsUpdateTarget(legacyWindows.ToUpperInvariant())
        && !AppUpdate.IsWindowsUpdateTarget("unused.exe"));
    var deb = AppUpdate.Distribution.UbuntuDeb;
    var debName = assetNames[deb];
    Require(window, AppUpdate.ReadRelease(json.Replace(debName, "chequeworkbench_99.2.0_arm64.deb"), deb) is null);
    Require(window, AppUpdate.ReadRelease(json.Replace(digest, "invalid"), deb) is null);
    var release = AppUpdate.ReadRelease(json, deb);
    var empty = AppUpdate.ReadRelease(JsonSerializer.Serialize(new { tag_name = "v99.2.0", assets }),
        AppUpdate.Distribution.UbuntuPortable);
    Require(window, release?.Notes == body && release.CanInstall && empty is { CanInstall: false, Notes: "" });
    foreach (var (update, expected) in new[] { (release!, "• 保留原有版型"), (empty!, "這個版本沒有提供更新說明。") })
    {
        var result = window.ConfirmUpdate(update);
        await Task.Delay(40);
        var prompt = window.OwnedWindows.Single(dialog => dialog.Title == "有新版本");
        var notes = Named<ScrollViewer>(prompt, "更新說明");
        Require(prompt, HasText(prompt, "更新說明")
            && notes.Content is SelectableTextBlock text && text.Text!.Contains(expected, StringComparison.Ordinal)
            && notes.Bounds.Height <= 224);
        if (update.Notes.Length > 0)
            Require(prompt, notes.Extent.Height > notes.Viewport.Height);
        Require(prompt, update.CanInstall
            ? Controls<Button>(prompt).Any(button => AutomationProperties.GetName(button) == "下載並安裝")
                && HasText(prompt, "要下載並安裝 v99.2.0 嗎？安裝時請依 Ubuntu 的提示授權。")
                && Controls<HyperlinkButton>(prompt).Any(link => link.NavigateUri?.AbsoluteUri
                    == "https://github.com/eric2100/checkbook/releases/tag/v99.2.0")
            : Controls<Button>(prompt).Any(button => AutomationProperties.GetName(button) == "開啟下載頁面"));
        Press(prompt, Key.Escape);
        Require(window, !await result);
    }
    var acceptUpdate = window.ConfirmUpdate(release!);
    await Task.Delay(40);
    var confirm = window.OwnedWindows.Single(dialog => dialog.Title == "有新版本");
    Press(confirm, Key.Y, KeyModifiers.Alt);
    Require(window, await acceptUpdate);
}

static async Task SelectSingleKey(Window window, string letter)
{
    Click(window, "鍵盤操作");
    await Task.Delay(40);
    var dialog = window.OwnedWindows.Single(owned => owned.Title == "鍵盤操作");
    Require(dialog, Named<TextBox>(dialog, "輸入按鈕代號").IsFocused);
    dialog.KeyTextInput(letter);
    await Task.Delay(40);
    Require(window, !dialog.IsVisible);
}

static async Task VerifyDownloadProgress()
{
    const int size = 321_000;
    using var source = new MemoryStream(new byte[size]);
    using var target = new MemoryStream();
    var progress = new List<int>();
    await AppUpdate.CopyUpdate(source, target, size, progress.Add);
    if (target.Length != size || progress.First() != 0 || progress.Last() != 100
        || progress.Count < 4 || !progress.SequenceEqual(progress.Distinct().Order()))
        throw new InvalidOperationException("Download percentages did not rise from 0 to 100.");

    foreach (var length in new[] { size - 1, size + 1 })
    {
        source.Position = 0;
        target.SetLength(0);
        progress.Clear();
        try
        {
            await AppUpdate.CopyUpdate(source, target, length, progress.Add);
            throw new InvalidOperationException("The download accepted a file of the wrong size.");
        }
        catch (InvalidDataException) when (!progress.Contains(100)) { }
    }
}

static void VerifyTabOrder(Window window)
{
    string[] expected = ["銀行版型", "管理版型", "說明", "支票日期", "支票抬頭", "金額（新臺幣元）",
        "加上「整」", "重算中文金額", "中文金額", "存根日期", "存根抬頭", "存根備註",
        "新增支票", "儲存紀錄", "直接列印", "預覽與列印", "搜尋支票紀錄", "搜尋"];
    var targets = expected.Select(label => Named<Control>(window, label)).ToArray();
    List<string> Traverse(Control start, RawInputModifiers modifiers)
    {
        start.Focus();
        var result = new List<string>();
        for (var step = 0; step < 44; step++)
        {
            if (window.FocusManager?.GetFocusedElement() is Control focused)
            {
                var ancestors = focused.GetVisualAncestors().Append(focused);
                var index = Array.FindIndex(targets, target => ancestors.Contains(target));
                if (index >= 0 && result.LastOrDefault() != expected[index]) result.Add(expected[index]);
                if (result.Count == expected.Length) break;
            }
            window.KeyPressQwerty(PhysicalKey.Tab, modifiers);
        }
        return result;
    }

    var forward = Traverse(targets[0], RawInputModifiers.None);
    var backward = Traverse(targets[^1], RawInputModifiers.Shift);
    if (!forward.SequenceEqual(expected) || !backward.SequenceEqual(expected.Reverse()))
        throw new InvalidOperationException($"Unexpected Tab order: {string.Join(" | ", forward)} / {string.Join(" | ", backward)}");
}

static void Press(Window window, Key key, KeyModifiers modifiers = KeyModifiers.None) =>
    window.RaiseEvent(new KeyEventArgs
    {
        RoutedEvent = InputElement.KeyDownEvent,
        Key = key,
        KeyModifiers = modifiers
    });

static IEnumerable<T> Controls<T>(Window window) where T : Control =>
    window.GetVisualDescendants().OfType<T>();

static T Named<T>(Window window, string name) where T : Control =>
    Controls<T>(window).Single(t => AutomationProperties.GetName(t) == name);

static MenuItem MenuCommand(MenuFlyout menu, string group, string label) =>
    menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, group))
        .Items.OfType<MenuItem>().Single(item => Equals(item.Header, label));

static TextBox Amount(Window window) => Named<TextBox>(window, "金額（新臺幣元）");
static bool AmountErrorFrameVisible(Window window) =>
    Controls<Border>(window).Single(border => border.Classes.Contains("amount-error-frame")) is
        { IsEffectivelyVisible: true, BorderBrush: not null, BorderThickness.Left: 2 };
static TextBox Words(Window window) => Named<TextBox>(window, "中文金額");

static void VerifySelectedWords(Window window)
{
    var words = Words(window);
    words.Focus();
    words.SelectAll();
    if (string.IsNullOrEmpty(words.Text) || words.SelectedText != words.Text)
        throw new InvalidOperationException("The formatted Chinese amount was not selected.");

    var presenter = words.GetVisualDescendants().OfType<TextPresenter>().Single();
    if (presenter.SelectionForegroundBrush is not ISolidColorBrush foreground
        || presenter.SelectionBrush is not ISolidColorBrush background
        || foreground.Color.A != 255 || background.Color.A != 255)
        throw new InvalidOperationException("Selected text does not have an explicit opaque foreground and background.");

    var first = RelativeLuminance(foreground.Color);
    var second = RelativeLuminance(background.Color);
    var contrast = (Math.Max(first, second) + .05) / (Math.Min(first, second) + .05);
    if (contrast < 7)
        throw new InvalidOperationException($"Selection contrast is {contrast:F2}:1 in {window.ActualThemeVariant}.");
}

static double RelativeLuminance(Color color)
{
    static double Linearize(byte component)
    {
        var srgb = component / 255d;
        return srgb <= .04045 ? srgb / 12.92 : Math.Pow((srgb + .055) / 1.055, 2.4);
    }

    return .2126 * Linearize(color.R) + .7152 * Linearize(color.G) + .0722 * Linearize(color.B);
}
static CheckBox Whole(Window window) => Controls<CheckBox>(window).Single();
static bool HasText(Window window, string text) => Controls<TextBlock>(window).Any(t => t.IsEffectivelyVisible && t.Text == text);

static Button Action(Window window, string label) =>
    Named<Button>(window, label);

static void Click(Window window, string label) =>
    Action(window, label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

static async Task Ready(Window window)
{
    var attempts = OperatingSystem.IsLinux() ? 600 : 200;
    for (var attempt = 0; attempt < attempts && !Action(window, "管理版型").IsEffectivelyEnabled; attempt++)
        await Task.Delay(20);
}

static void Require(Window window, bool condition)
{
    if (!condition)
        throw new InvalidOperationException(string.Join(" | ", Controls<TextBlock>(window).Select(t => t.Text)));
}
