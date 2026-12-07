using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ChequeWorkbench.Avalonia;

using var finished = new CancellationTokenSource(TimeSpan.FromSeconds(25));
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
            completed = true;
        }
        catch (Exception ex) { failure = ex; }
        finally { finished.Cancel(); }
    });
    Dispatcher.UIThread.MainLoop(finished.Token);
    if (failure is not null) throw new InvalidOperationException("Form regression test failed.", failure);
    if (!completed) throw new TimeoutException("Form regression test timed out.");
    VerifyDownloadProgress().GetAwaiter().GetResult();
    Console.WriteLine("PASS: cheque form, keyboard navigation and download progress");
}
finally
{
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    folder.Delete(recursive: true);
}

static async Task VerifyForm(string folder)
{
    var window = new WorkbenchWindow(folder);
    window.Show();
    await Ready(window);
    Require(window, HasText(window, "尚無支票紀錄") && !HasText(window, "尚未儲存"));

    Click(window, "新增支票");
    Require(window, HasText(window, "新增支票。"));

    Amount(window).Text = "10001";
    Require(window, HasText(window, "尚未儲存"));
    Whole(window).IsChecked = true;
    Require(window, Words(window).Text == "壹萬零壹元整");
    Click(window, "儲存紀錄");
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

    var bank = Named<ComboBox>(window, "銀行版型");
    bank.SelectedItem = "範例銀行";
    await Ready(window);
    Require(window, bank.SelectedItem is "範例銀行" && !Controls<CheckBox>(window).Any());
    bank.SelectedItem = "合作金庫";
    await Ready(window);
    Require(window, bank.SelectedItem is "合作金庫" && Whole(window).IsChecked == false);

    Amount(window).Text = "0";
    Click(window, "儲存紀錄");
    Require(window, HasText(window, "金額須為 1 至 9,999,999,999 的整數，請輸入半形數字。") && history.ItemCount == 1);
    Amount(window).Text = "";

    window.Width = 440;
    await Task.Delay(80);
    var archiveTab = Controls<RadioButton>(window).Single(t => t.Content is "支票紀錄");
    Require(window, archiveTab.IsEffectivelyVisible && !history.IsEffectivelyVisible);
    Press(window, Key.F6);
    Require(window, history.IsEffectivelyVisible && !Amount(window).IsEffectivelyVisible);
    var search = Named<TextBox>(window, "搜尋支票紀錄");
    Require(window, search.IsFocused);
    Press(window, Key.F6);
    Require(window, !history.IsEffectivelyVisible);
    Press(window, Key.F, KeyModifiers.Control);
    Require(window, search.IsFocused);
    search.Text = "找不到的測試關鍵字";
    Click(window, "搜尋");
    Require(window, HasText(window, "找不到符合的紀錄") && !Named<Button>(window, "開啟這筆紀錄").IsEffectivelyEnabled);
    search.Text = "";
    Click(window, "搜尋");
    history.SelectedIndex = 0;
    Click(window, "開啟這筆紀錄");
    await Ready(window);
    Require(window, Amount(window).IsEffectivelyVisible && !history.IsEffectivelyVisible);
    Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
    await Task.Delay(40);
    Require(window, window.ActualThemeVariant == ThemeVariant.Dark && HasText(window, "編輯支票 #1"));
    window.Close();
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
static TextBox Words(Window window) => Named<TextBox>(window, "中文金額");
static CheckBox Whole(Window window) => Controls<CheckBox>(window).Single();
static bool HasText(Window window, string text) => Controls<TextBlock>(window).Any(t => t.IsEffectivelyVisible && t.Text == text);

static Button Action(Window window, string label) =>
    Named<Button>(window, label);

static void Click(Window window, string label) =>
    Action(window, label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

static async Task Ready(Window window)
{
    for (var attempt = 0; attempt < 200 && !Action(window, "新增支票").IsEffectivelyEnabled; attempt++)
        await Task.Delay(20);
}

static void Require(Window window, bool condition)
{
    if (!condition)
        throw new InvalidOperationException(string.Join(" | ", Controls<TextBlock>(window).Select(t => t.Text)));
}
