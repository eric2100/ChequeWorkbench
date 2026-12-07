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
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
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
    if (page.Width is < 594 or > 596 || page.Height is < 841 or > 843
        || !page.Fields.Any(field => field.Value == "1,200.-")
        || !page.Fields.Any(field => field.Value == "存根備註測試")
        || new FileInfo(png).Length == 0)
        throw new InvalidOperationException("Unexpected A4 preview data.");

    using var bitmap = new Bitmap(png);
    var calls = 0;
    const string defaultPrinter = "系統預設印表機";
    const string otherPrinter = "FX ApeosPort-IV C3375 PCL 6（重新導向 1）";
    string? printedTo = null;
    var window = new PrintPreviewWindow("合作金庫", page, bitmap,
        new PrinterCatalog([defaultPrinter, otherPrinter], defaultPrinter), defaultPrinter, (_, printer) =>
    {
        calls++;
        printedTo = printer;
        return Task.FromResult(calls == 2 ? new PrintResult(true, defaultPrinter) : new PrintResult(false, null));
    });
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
    var hand = Named<global::Avalonia.Controls.Primitives.ToggleButton>(window, "手掌工具");
    Require(window, AutomationProperties.GetAcceleratorKey(zoom) == "Alt+Z"
        && AutomationProperties.GetAcceleratorKey(hand) == "Alt+H"
        && AutomationProperties.GetAcceleratorKey(details) == "Alt+T"
        && AutomationProperties.GetAcceleratorKey(print) == "Ctrl+P"
        && AutomationProperties.GetAccessKey(print) == "Alt+P"
        && AutomationProperties.GetAcceleratorKey(close) == "Esc");
    Require(window, HasText(window, "列印 (&P)") && HasText(window, "關閉預覽")
        && HasText(window, "手掌工具") && HasText(window, "套印內容"));
    Require(window, zoom.Bounds.Y == details.Bounds.Y && zoom.Bounds.Y == print.Bounds.Y && zoom.Bounds.Y == hand.Bounds.Y
        && print.Bounds.Y == close.Bounds.Y && zoom.Bounds.Height == close.Bounds.Height);
    Require(window, HasText(window, "✋︎") && HasText(window, "≡") && HasText(window, "⎙") && HasText(window, "×"));

    await Task.Delay(40);
    var viewport = Named<ScrollViewer>(window, "紙張預覽");
    viewport.Offset = default;
    var start = new Point(250, 300);
    var end = new Point(150, 225);
    window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
    window.MouseMove(end, RawInputModifiers.LeftMouseButton);
    window.MouseUp(end, MouseButton.Left, RawInputModifiers.None);
    Require(window, viewport.Offset == default);
    Press(window, Key.H, KeyModifiers.Alt);
    Require(window, hand.IsChecked == true);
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
    Require(window, zoom.Bounds.Y == details.Bounds.Y && zoom.Bounds.Y == hand.Bounds.Y && print.Bounds.Y == close.Bounds.Y
        && print.Bounds.Y > zoom.Bounds.Y && print.Bounds.X == zoom.Bounds.X
        && details.Bounds.X == close.Bounds.X);
    Press(window, Key.T, KeyModifiers.Alt);
    Require(window, !viewport.IsEffectivelyVisible && hand.IsChecked == false);
    Press(window, Key.H, KeyModifiers.Alt);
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
    Press(window, Key.F1);
    await Task.Delay(40);
    var shortcutHelp = window.OwnedWindows.Single(dialog => dialog.Title == "鍵盤操作");
    Require(shortcutHelp, HasText(shortcutHelp, "Ctrl+P / Alt+P") && HasText(shortcutHelp, "切換印表機")
        && Named<TextBox>(shortcutHelp, "輸入按鈕代號").IsFocused);
    Press(shortcutHelp, Key.Escape);
    Press(window, Key.P, KeyModifiers.Control);
    Require(window, calls == 1 && printedTo is otherPrinter && HasText(window, "已取消列印。"));
    window.KeyPressQwerty(PhysicalKey.P, RawInputModifiers.Alt);
    Require(window, calls == 2 && printedTo is otherPrinter && window.SelectedPrinter is defaultPrinter);
    await SelectSingleKey(window, "p");
    Require(window, calls == 3 && printedTo is defaultPrinter && window.OwnedWindows.Count == 0);
    Press(window, Key.Escape);
    Require(window, !window.IsVisible);

    var empty = new PrintPreviewWindow("合作金庫", page, bitmap, new PrinterCatalog([], ""), null,
        (_, _) => throw new InvalidOperationException("Print must be disabled without printers."));
    empty.Show();
    await Task.Delay(30);
    Require(empty, !Named<Button>(empty, "列印").IsEnabled && !Named<ComboBox>(empty, "印表機").IsEnabled);
    Press(empty, Key.P, KeyModifiers.Control);
    empty.Close();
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

    PortableData.Prepare(data, legacy);
    var newStore = new ChequeStore(Path.Combine(data, "cheques.sqlite3"));
    if (newStore.Search("").Single().Payee != "遷移測試"
        || !File.ReadAllBytes(Path.Combine(data, "cheque.lrf")).SequenceEqual(File.ReadAllBytes(template))
        || !File.Exists(Path.Combine(data, "templates", "自訂銀行.lrf")))
        throw new InvalidOperationException("The portable data import was incomplete.");

    newStore.Save(new Cheque { Payee = "新版紀錄" });
    oldStore.Save(new Cheque { Payee = "舊版新增" });
    PortableData.Prepare(data, legacy);
    if (newStore.Search("新版紀錄").Count != 1 || newStore.Search("舊版新增").Count != 0
        || oldStore.Search("遷移測試").Count != 1)
        throw new InvalidOperationException("An existing database was overwritten during import.");
}

static async Task VerifyForm(string folder)
{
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
    Require(window, manage.Flyout!.IsOpen);
    manage.Flyout!.Hide();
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
        [AppUpdate.Distribution.Windows] = "ChequeWorkbench-Avalonia-win-x64.exe",
        [AppUpdate.Distribution.UbuntuPortable] = "ChequeWorkbench-Avalonia-ubuntu-x64.tar.gz",
        [AppUpdate.Distribution.UbuntuDeb] = "chequeworkbench_99.2.0_amd64.deb"
    };
    var assets = assetNames.Values.Select(name => new { name, size = 3, digest }).ToList();
    assets.Insert(0, new { name = "chequeworkbench_99.1.0_amd64.deb", size = 3, digest });
    var json = JsonSerializer.Serialize(new { tag_name = "v99.2.0", body, assets });
    foreach (var (distribution, name) in assetNames)
    {
        var selected = AppUpdate.ReadRelease(json, distribution);
        Require(window, selected?.Asset == name && selected.PackageVersion == "99.2.0");
    }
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

static TextBox Amount(Window window) => Named<TextBox>(window, "金額（新臺幣元）");
static bool AmountErrorFrameVisible(Window window) =>
    Controls<Border>(window).Single(border => border.Classes.Contains("amount-error-frame")) is
        { IsEffectivelyVisible: true, BorderBrush: not null, BorderThickness.Left: 2 };
static TextBox Words(Window window) => Named<TextBox>(window, "中文金額");
static CheckBox Whole(Window window) => Controls<CheckBox>(window).Single();
static bool HasText(Window window, string text) => Controls<TextBlock>(window).Any(t => t.IsEffectivelyVisible && t.Text == text);

static Button Action(Window window, string label) =>
    Named<Button>(window, label);

static void Click(Window window, string label) =>
    Action(window, label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

static async Task Ready(Window window)
{
    var attempts = OperatingSystem.IsLinux() ? 600 : 200;
    for (var attempt = 0; attempt < attempts && !Action(window, "新增支票").IsEffectivelyEnabled; attempt++)
        await Task.Delay(20);
}

static void Require(Window window, bool condition)
{
    if (!condition)
        throw new InvalidOperationException(string.Join(" | ", Controls<TextBlock>(window).Select(t => t.Text)));
}
