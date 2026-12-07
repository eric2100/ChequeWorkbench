using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Microsoft.Data.Sqlite;

namespace ChequeWorkbench.Avalonia;

internal sealed partial class WorkbenchWindow
{
    private readonly Grid workspace = new() { ColumnDefinitions = new ColumnDefinitions("5*,1,6*") };
    private readonly Border editorPane = new() { Classes = { "paper" } };
    private readonly Border archivePane = new();
    private readonly Border paneDivider = new() { Classes = { "divider" } };
    private readonly Border compactNavigation = new() { IsVisible = false, Classes = { "paper", "rule" } };
    private readonly Border toolbar = new() { Classes = { "paper", "rule", "toolbar" } };
    private readonly RadioButton editorTab = new() { Content = "填寫支票", IsChecked = true, GroupName = "Workspace" };
    private readonly RadioButton archiveTab = new() { Content = "支票紀錄", GroupName = "Workspace" };
    private readonly TextBlock recordCount = new() { Classes = { "secondary" }, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock emptyTitle = Heading("尚無支票紀錄", 17);
    private readonly TextBlock emptyHint = new() { Classes = { "secondary" }, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel emptyArchive = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 8, MaxWidth = 265 };
    private readonly TextBlock unsaved = new() { Text = "尚未儲存", Classes = { "state" }, IsVisible = false };
    private readonly StackPanel downloadProgress = new() { IsVisible = false, Spacing = 6 };
    private readonly ProgressBar downloadBar = new() { Minimum = 0, Maximum = 100, Height = 7 };
    private readonly TextBlock downloadPercent = new() { Classes = { "secondary" } };
    private Button openRecord = null!;
    private Button errorDetails = null!;
    private string? diagnostic;

    private void ComposeWorkspace()
    {
        var productTitle = Heading("支票套印", 24, 1);
        productTitle.Foreground = Brushes.White;
        var masthead = new Border
        {
            Classes = { "masthead" },
            Child = productTitle
        };
        DockPanel.SetDock(masthead, Dock.Top);
        shell.Children.Add(masthead);

        toolbar.BorderThickness = new Thickness(0, 0, 0, 1);
        toolbar.Child = CreateToolbar();
        DockPanel.SetDock(toolbar, Dock.Top);
        shell.Children.Add(toolbar);

        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24 };
        editorTab.MinHeight = archiveTab.MinHeight = 44;
        tabs.Children.Add(editorTab);
        tabs.Children.Add(archiveTab);
        compactNavigation.Padding = new Thickness(24, 0);
        compactNavigation.BorderThickness = new Thickness(0, 0, 0, 1);
        compactNavigation.Child = tabs;
        editorTab.IsCheckedChanged += (_, _) => ArrangeWorkspace(Bounds.Width);
        archiveTab.IsCheckedChanged += (_, _) => ArrangeWorkspace(Bounds.Width);
        DockPanel.SetDock(compactNavigation, Dock.Top);
        shell.Children.Add(compactNavigation);

        var footer = CreateStatusBar();
        DockPanel.SetDock(footer, Dock.Bottom);
        shell.Children.Add(footer);

        editorPane.Child = CreateEditor();
        archivePane.Child = CreateArchive();
        workspace.Children.Add(editorPane);
        workspace.Children.Add(paneDivider);
        workspace.Children.Add(archivePane);
        shell.Children.Add(workspace);
        Content = shell;

        SizeChanged += (_, e) => ArrangeWorkspace(e.NewSize.Width);
        AddHandler(KeyDownEvent, HandleShortcuts, RoutingStrategies.Tunnel);
        ArrangeWorkspace(Width);
    }

    private Control CreateToolbar()
    {
        templates.MinWidth = 138;
        templates.MaxWidth = 230;
        templates.MinHeight = 44;
        AutomationProperties.SetName(templates, "銀行版型");

        var templateMenu = new MenuFlyout();
        templateMenu.Items.Add(MenuAction("匯入版型…", Import));
        templateMenu.Items.Add(MenuAction("複製目前的版型…", Copy));
        templateMenu.Items.Add(MenuAction("調整套印版型…", Design));
        var manage = FlyoutCommand("管理版型", templateMenu);

        var helpMenu = new MenuFlyout();
        helpMenu.Items.Add(MenuAction("檢查更新", () => CheckUpdate(true)));
        helpMenu.Items.Add(MenuAction("鍵盤快捷鍵", async () =>
        {
            await Ask("鍵盤快捷鍵", "Ctrl+N　新增支票\nCtrl+S　儲存紀錄\nCtrl+F　搜尋紀錄\nF6　在填寫與查詢之間切換\nTab　移到下一個欄位或按鈕\nShift+Tab　移到上一個欄位或按鈕", "關閉");
        }));
        helpMenu.Items.Add(MenuAction("開啟專案網站", () => { LaunchRepository(); return Task.CompletedTask; }));
        helpMenu.Items.Add(MenuAction("關於支票套印", async () =>
        {
            var platform = OperatingSystem.IsLinux() ? "Ubuntu x64" : "Windows x64";
            await Ask("關於支票套印", $"版本 {AppUpdate.Version}　•　{platform}", "關閉", details: new HyperlinkButton
            {
                Content = "GitHub 專案", NavigateUri = new Uri(Repository),
                MinHeight = 44, HorizontalAlignment = HorizontalAlignment.Left
            });
        }));
        var help = FlyoutCommand("說明", helpMenu);

        var toolbar = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(help, Dock.Right);
        toolbar.Children.Add(help);
        toolbar.Children.Add(new TextBlock
        {
            Text = "銀行版型",
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0)
        });
        toolbar.Children.Add(templates);
        manage.Margin = new Thickness(8, 0, 0, 0);
        toolbar.Children.Add(manage);
        return toolbar;
    }

    private Control CreateEditor()
    {
        var editor = new DockPanel();
        editTitle.Classes.Add("editor-title");
        DockPanel.SetDock(editTitle, Dock.Top);
        editor.Children.Add(editTitle);

        var actions = new WrapPanel { Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 8 };
        actions.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { Command("新增支票", "＋", New), Command("儲存紀錄", "✓", Save) }
        });
        var direct = Command("直接列印", null, DirectPrint);
        var preview = Command("預覽與列印", "⎙", ShowPrintPreview);
        preview.Classes.Add("primary");
        actions.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8,
            Children = { direct, preview }
        });
        var editorFooter = new Border
        {
            Classes = { "rule", "command-footer" },
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = actions
        };
        DockPanel.SetDock(editorFooter, Dock.Bottom);
        editor.Children.Add(editorFooter);
        fields.Margin = new Thickness(24, 0, 24, 16);
        fields.Classes.Add("form-fields");
        editor.Children.Add(new ScrollViewer
        {
            Content = fields,
            HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
        });
        return editor;
    }

    private Control CreateArchive()
    {
        var archive = new DockPanel { Margin = new Thickness(20, 20, 20, 12) };
        var titleRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(recordCount, Dock.Right);
        titleRow.Children.Add(recordCount);
        titleRow.Children.Add(Heading("支票紀錄", 24));
        DockPanel.SetDock(titleRow, Dock.Top);
        archive.Children.Add(titleRow);

        search.MinHeight = 44;
        search.VerticalContentAlignment = VerticalAlignment.Center;
        search.PlaceholderText = "輸入抬頭、備註、日期或銀行版型";
        AutomationProperties.SetName(search, "搜尋支票紀錄");
        var searchBar = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
        var searchButton = Command("搜尋", "⌕", Find);
        searchButton.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(searchButton, Dock.Right);
        searchBar.Children.Add(searchButton);
        searchBar.Children.Add(search);
        DockPanel.SetDock(searchBar, Dock.Top);
        archive.Children.Add(searchBar);

        openRecord = Command("開啟這筆紀錄", "↗", Open);
        openRecord.IsEnabled = false;
        openRecord.HorizontalAlignment = HorizontalAlignment.Right;
        openRecord.Margin = new Thickness(0, 12, 0, 0);
        history.SelectionChanged += (_, _) => openRecord.IsEnabled = history.SelectedItem is Cheque;
        DockPanel.SetDock(openRecord, Dock.Bottom);
        archive.Children.Add(openRecord);

        var headings = HistoryRow(true, "編號", "銀行版型", "支票日期", "支票抬頭", "金額");
        DockPanel.SetDock(headings, Dock.Top);
        archive.Children.Add(headings);

        history.Classes.Add("ledger");
        history.ItemTemplate = new FuncDataTemplate<Cheque>((entry, _) => entry is null ? null :
            HistoryRow(false, $"#{entry.Id}", DisplayName(entry.TemplateId), entry.ChequeDate,
                entry.Payee, entry.Amount == 0 ? "" : entry.Amount.ToString("N0")));
        AutomationProperties.SetName(history, "支票紀錄");
        history.ContainerPrepared += (_, e) =>
        {
            if (history.Items[e.Index] is Cheque entry)
                AutomationProperties.SetName(e.Container,
                    $"紀錄 {entry.Id}，{DisplayName(entry.TemplateId)}，{entry.ChequeDate}，{entry.Payee}，{entry.Amount:N0} 元");
        };
        emptyTitle.TextAlignment = TextAlignment.Center;
        emptyHint.TextAlignment = TextAlignment.Center;
        emptyArchive.Children.Add(emptyTitle);
        emptyArchive.Children.Add(emptyHint);
        emptyArchive.IsVisible = false;
        var listArea = new Grid();
        listArea.Children.Add(history);
        listArea.Children.Add(emptyArchive);
        archive.Children.Add(listArea);
        return archive;
    }

    private Control CreateStatusBar()
    {
        var bar = new DockPanel();
        errorDetails = Command("錯誤詳細資料", null, ShowErrorDetails);
        errorDetails.IsVisible = false;
        errorDetails.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(errorDetails, Dock.Right);
        bar.Children.Add(errorDetails);
        unsaved.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(unsaved, Dock.Right);
        bar.Children.Add(unsaved);
        status.Classes.Add("secondary");
        status.VerticalAlignment = VerticalAlignment.Center;
        status.Margin = new Thickness(0, 0, 12, 0);
        status.Text = "正在讀取銀行版型…";
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        bar.Children.Add(status);
        AutomationProperties.SetName(downloadBar, "更新下載進度");
        downloadProgress.Children.Add(downloadBar);
        downloadProgress.Children.Add(downloadPercent);
        var content = new StackPanel { Spacing = 5 };
        content.Children.Add(bar);
        content.Children.Add(downloadProgress);
        return new Border
        {
            Classes = { "rule", "status-bar" },
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(24, 5),
            Child = content
        };
    }

    private void SetBusy(bool value)
    {
        toolbar.IsEnabled = !value;
        workspace.IsEnabled = !value;
        compactNavigation.IsEnabled = !value;
    }

    private void ShowDownloadProgress(int percent)
    {
        downloadProgress.IsVisible = true;
        downloadBar.Value = percent;
        downloadPercent.Text = $"已下載 {percent}%";
        if (percent == 100) Status("下載完成，正在檢查檔案…");
    }

    private async void HandleShortcuts(object? sender, KeyEventArgs e)
    {
        if (e.Handled || busy) return;
        if (e.Key == Key.F6 && e.KeyModifiers == KeyModifiers.None)
        {
            e.Handled = true;
            if (archivePane.IsKeyboardFocusWithin || archiveTab.IsFocused) FocusEditor();
            else FocusSearch();
            return;
        }
        if (e.KeyModifiers != KeyModifiers.Control) return;
        switch (e.Key)
        {
            case Key.N:
                e.Handled = true;
                await Run(New);
                break;
            case Key.S:
                e.Handled = true;
                await Run(Save);
                break;
            case Key.F:
                e.Handled = true;
                FocusSearch();
                break;
        }
    }

    private void FocusEditor()
    {
        editorTab.IsChecked = true;
        inputs.Values.FirstOrDefault().Control?.Focus();
    }

    private void FocusSearch()
    {
        archiveTab.IsChecked = true;
        search.Focus();
        search.SelectAll();
    }

    private void ArrangeWorkspace(double width)
    {
        var compact = width < 940;
        Classes.Set("compact", compact);
        Classes.Set("small-window", width < 560);
        templates.MaxWidth = width < 560 ? 150 : 230;
        compactNavigation.IsVisible = compact;
        paneDivider.IsVisible = !compact;
        workspace.ColumnDefinitions[1].Width = new GridLength(compact ? 0 : 1);
        workspace.ColumnDefinitions[2].Width = new GridLength(compact ? 0 : 6, GridUnitType.Star);
        Grid.SetColumn(paneDivider, 1);
        Grid.SetColumn(archivePane, compact ? 0 : 2);
        editorPane.IsVisible = !compact || archiveTab.IsChecked != true;
        archivePane.IsVisible = !compact || archiveTab.IsChecked == true;
    }

    private void FitInitialWindow()
    {
        if (Screens.ScreenFromWindow(this) is not { } screen) return;
        Width = Math.Clamp(screen.WorkingArea.Width / screen.Scaling - 24, MinWidth, Width);
        Height = Math.Clamp(screen.WorkingArea.Height / screen.Scaling - 52, MinHeight, Height);
    }

    private void UpdateArchive(IReadOnlyList<Cheque> records, bool filtered)
    {
        history.ItemsSource = records;
        openRecord.IsEnabled = history.SelectedItem is Cheque;
        recordCount.Text = $"共 {records.Count} 筆";
        emptyArchive.IsVisible = records.Count == 0;
        emptyTitle.Text = filtered ? "找不到符合的紀錄" : "尚無支票紀錄";
        emptyHint.Text = filtered ? "試試其他抬頭、備註、日期或版型名稱。" : "儲存後，支票會出現在這裡。";
    }

    private void SetDirty(bool value)
    {
        dirty = value;
        unsaved.IsVisible = value;
    }

    private void Status(string message, bool error = false, string? details = null)
    {
        status.Text = message;
        status.Classes.Set("error", error);
        diagnostic = details;
        errorDetails.IsVisible = details is not null;
    }

    private void ReportError(Exception error)
    {
        switch (error)
        {
            case SqliteException:
                Status("目前無法讀寫支票紀錄。若另一個版本正在使用，請關閉後再試。", true, error.Message);
                break;
            case UnauthorizedAccessException:
                Status("無法開啟檔案或資料夾。請確認你的帳號有使用權限。", true, error.Message);
                break;
            case InvalidDataException:
                Status(error.Message, true);
                break;
            case IOException:
                Status("無法讀寫檔案。請確認檔案位置和使用權限。", true, error.Message);
                break;
            case HttpRequestException or TaskCanceledException:
                Status("連不上更新伺服器。請確認網路連線後再試。", true, error.Message);
                break;
            default:
                var message = error.Message.TrimStart('「', '『', '【');
                if (message.Length > 0 && message[0] is >= '一' and <= '龯')
                    Status(error.Message, true);
                else
                    Status("操作未完成。可查看錯誤詳細資料。", true, error.Message);
                break;
        }
    }

    private async Task ShowErrorDetails()
    {
        if (diagnostic is null) return;
        var details = new TextBox
        {
            Text = diagnostic,
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 180
        };
        AutomationProperties.SetName(details, "錯誤訊息");
        await Ask("錯誤詳細資料", "可以複製下面的訊息，方便查出問題。", "關閉", input: details);
    }

    private static TextBlock Heading(string text, double size, int level = 2)
    {
        var heading = new TextBlock { Text = text, FontSize = size, FontWeight = FontWeight.SemiBold };
        AutomationProperties.SetHeadingLevel(heading, level);
        return heading;
    }

    private static Border HistoryRow(bool header, params string[] values)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("48,1.2*,96,1.8*,92") };
        for (var i = 0; i < values.Length; i++)
        {
            var cell = new TextBlock
            {
                Text = values[i],
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = i == 4 ? TextAlignment.Right : TextAlignment.Left,
                FontWeight = header || i == 4 ? FontWeight.SemiBold : FontWeight.Normal
            };
            if (header || i == 0) cell.Classes.Add("secondary");
            if (!header && values[i].Length > 0) ToolTip.SetTip(cell, values[i]);
            Grid.SetColumn(cell, i);
            row.Children.Add(cell);
        }
        return new Border
        {
            Classes = { "rule" },
            BorderThickness = new Thickness(0, 0, 0, 1),
            MinHeight = header ? 32 : 43,
            Padding = new Thickness(9, 0),
            Child = row
        };
    }

    private Button Command(string label, string? symbol, Func<Task> action)
    {
        var button = new Button { Content = symbol is null ? label : CommandLabel(label, symbol), Classes = { "command" } };
        AutomationProperties.SetName(button, label);
        button.Click += async (_, _) => await Run(action);
        return button;
    }

    internal static StackPanel CommandLabel(string label, string symbol)
    {
        var icon = new TextBlock
        {
            Text = symbol, FontFamily = new FontFamily("Segoe UI Symbol, Segoe UI Emoji, Noto Sans Symbols 2"),
            FontSize = 16, VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
        return new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 7,
            Children = { icon, new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center } }
        };
    }

    private static Button FlyoutCommand(string label, MenuFlyout flyout)
    {
        var button = new Button { Content = label + "  ▾", Classes = { "command" }, Flyout = flyout };
        AutomationProperties.SetName(button, label);
        return button;
    }

    private MenuItem MenuAction(string label, Func<Task> action)
    {
        var item = new MenuItem { Header = label };
        item.Click += async (_, _) => await Run(action);
        return item;
    }
}
