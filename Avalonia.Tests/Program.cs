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
using Avalonia.Interactivity;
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
    Console.WriteLine("PASS: new, save, edit, reload and switch templates");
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

    Click(window, "新增");
    Require(window, HasText(window, "新增支票。"));

    Amount(window).Text = "10001";
    Whole(window).IsChecked = true;
    Require(window, Words(window).Text == "壹萬零壹元整");
    Click(window, "儲存紀錄");
    Require(window, HasText(window, "已儲存紀錄 #1") && Whole(window).IsChecked == true);

    Amount(window).Text = "10002";
    Click(window, "儲存紀錄");
    var history = Named<ListBox>(window, "支票紀錄");
    Require(window, HasText(window, "已儲存紀錄 #1") && history.ItemCount == 1);
    Click(window, "新增");
    Require(window, HasText(window, "新增支票。") && Whole(window).IsChecked == false
        && string.IsNullOrEmpty(Amount(window).Text));

    history.SelectedIndex = 0;
    Click(window, "載入選取紀錄");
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
    window.Close();
}

static IEnumerable<T> Controls<T>(Window window) where T : Control =>
    window.GetVisualDescendants().OfType<T>();

static T Named<T>(Window window, string name) where T : Control =>
    Controls<T>(window).Single(t => AutomationProperties.GetName(t) == name);

static TextBox Amount(Window window) => Named<TextBox>(window, "金額（新臺幣元）");
static TextBox Words(Window window) => Named<TextBox>(window, "中文金額");
static CheckBox Whole(Window window) => Controls<CheckBox>(window).Single();
static bool HasText(Window window, string text) => Controls<TextBlock>(window).Any(t => t.Text == text);

static Button Action(Window window, string label) =>
    Controls<Button>(window).Single(b => b.Content is string text && text == label);

static void Click(Window window, string label) =>
    Action(window, label).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

static async Task Ready(Window window)
{
    for (var attempt = 0; attempt < 200 && !Action(window, "新增").IsEffectivelyEnabled; attempt++)
        await Task.Delay(20);
}

static void Require(Window window, bool condition)
{
    if (!condition)
        throw new InvalidOperationException(string.Join(" | ", Controls<TextBlock>(window).Select(t => t.Text)));
}
