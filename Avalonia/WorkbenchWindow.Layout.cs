using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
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
    private Button deleteRecord = null!;
    private Button previousPage = null!;
    private Button nextPage = null!;
    private Control historyPagination = null!;
    private Control editorCommands = null!;
    private readonly TextBlock pageNumber = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly List<MenuItem> activeTemplateActions = new();
    private MenuItem deleteTemplate = null!;
    private MenuItem copyTemplate = null!;
    private Button errorDetails = null!;
    private string? diagnostic;

    private void ComposeWorkspace()
    {
        toolbar.BorderThickness = new Thickness(0, 0, 0, 1);
        toolbar.Child = CreateToolbar();
        shell.Children.Add(toolbar);

        var tabs = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 24 };
        editorTab.MinHeight = archiveTab.MinHeight = 44;
        AutomationProperties.SetName(editorTab, "填寫支票");
        AutomationProperties.SetName(archiveTab, "支票紀錄");
        shortcuts.Add("Alt+D1", "填寫支票", FocusEditor, editorTab, display: "Alt+1", letter: '1');
        shortcuts.Add("Alt+D2", "支票紀錄", FocusSearch, archiveTab, display: "Alt+2", letter: '2');
        shortcuts.Add("F6", "在填寫與查詢之間切換", () =>
        {
            if (archivePane.IsKeyboardFocusWithin || archiveTab.IsFocused) FocusEditor();
            else FocusSearch();
        });
        shortcuts.Add(AmountShortcut, "重算中文金額", () => _ = Run(RecalculateAmount),
            available: () => whole is not null, letter: 'R');
        shortcuts.Add(WholeShortcut, "切換加上「整」", () => whole!.IsChecked = whole.IsChecked != true,
            available: () => whole is not null, letter: 'W');
        tabs.Children.Add(editorTab);
        tabs.Children.Add(archiveTab);
        compactNavigation.Padding = new Thickness(24, 0);
        compactNavigation.BorderThickness = new Thickness(0, 0, 0, 1);
        compactNavigation.Child = tabs;
        editorTab.IsCheckedChanged += (_, _) => ArrangeWorkspace(Bounds.Width);
        archiveTab.IsCheckedChanged += (_, _) => ArrangeWorkspace(Bounds.Width);
        Grid.SetRow(compactNavigation, 1);
        shell.Children.Add(compactNavigation);

        editorPane.Child = CreateEditor();
        archivePane.Child = CreateArchive();
        workspace.Children.Add(editorPane);
        workspace.Children.Add(paneDivider);
        workspace.Children.Add(archivePane);
        Grid.SetRow(workspace, 2);
        shell.Children.Add(workspace);
        var footer = CreateStatusBar();
        Grid.SetRow(footer, 3);
        shell.Children.Add(footer);
        Content = shell;

        SizeChanged += (_, e) => ArrangeWorkspace(e.NewSize.Width);
        ArrangeWorkspace(Width);
    }

    private Control CreateToolbar()
    {
        templates.MinWidth = 138;
        templates.MaxWidth = 230;
        templates.MinHeight = 44;
        AutomationProperties.SetName(templates, "銀行版型");
        shortcuts.Add("Alt+B", "選擇銀行版型", () =>
        {
            templates.Focus();
            templates.IsDropDownOpen = true;
        }, templates, () => templates.IsEnabled, letter: 'B');

        var templateMenu = new MenuFlyout();
        var design = MenuAction("編輯套印位置…", "Ctrl+Shift+E", 'L', Design,
            () => CanManageTemplate, flyout: templateMenu, help: "開啟設計器，可移動欄位或修改版型紙張。");
        var attachScan = MenuAction("儲存支票底圖…", "Ctrl+Shift+G", 'G', SetChequeScan,
            () => CanManageTemplate, flyout: templateMenu, help: "把掃描圖存到這個版型，供設計和列印預覽對位。");
        var alignScan = MenuAction("用 A4 底圖置中…", "Ctrl+Shift+J", 'J', DesignWithScan,
            () => CanManageTemplate, flyout: templateMenu, help: "把支票對齊 A4 中線，底圖只在本次設計顯示。");
        var setDefault = MenuAction("設為預設版型", "Ctrl+Shift+K", 'K', SetDefaultTemplate,
            () => CanManageTemplate, flyout: templateMenu, help: "下次開啟程式時選用這個版型。");
        activeTemplateActions.AddRange([design, attachScan, alignScan, setDefault]);
        templateMenu.Items.Add(design);
        templateMenu.Items.Add(MenuGroup("掃描底圖", attachScan, alignScan));
        templateMenu.Items.Add(setDefault);

        deleteTemplate = MenuAction("移除目前版型…", "Ctrl+Shift+Delete", 'V', DeleteTemplate,
            () => CanManageTemplate, flyout: templateMenu, help: "從選單移除，舊支票紀錄仍可補印。");
        deleteTemplate.IsEnabled = false;
        templateMenu.Items.Add(new Separator());
        copyTemplate = MenuAction("複製目前版型…", "Ctrl+Shift+D", 'C', Copy, () => entryAvailable, flyout: templateMenu);
        templateMenu.Items.Add(MenuGroup("版型檔案",
            MenuAction("匯入版型…", "Ctrl+I", 'I', Import, flyout: templateMenu),
            copyTemplate, new Separator(), deleteTemplate));
        var manage = FlyoutCommand("管理版型", "Alt+M", 'M', templateMenu);

        var helpMenu = new MenuFlyout();
        helpMenu.Items.Add(MenuAction("檢查更新", "Ctrl+Shift+U", 'U', () => CheckUpdate(true)));
        helpMenu.Items.Add(MenuAction($"關於{App.DisplayName}", "Alt+A", 'A', async () =>
        {
            var platform = OperatingSystem.IsLinux() ? "Ubuntu x64" : "Windows x64";
            await Ask($"關於{App.DisplayName}", $"{App.EnglishName} · v{AppUpdate.Version}\n{platform}", "關閉",
                details: DialogLink("GitHub 專案", App.RepositoryUrl));
        }));
        var help = FlyoutCommand("說明", "Alt+H", 'H', helpMenu);

        var toolbar = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(help, Dock.Right);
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
        toolbar.Children.Add(help);
        return toolbar;
    }

    private Control CreateEditor()
    {
        var editor = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto") };
        editTitle.Classes.Add("editor-title");
        editor.Children.Add(editTitle);

        var actions = new WrapPanel
        {
            Orientation = Orientation.Horizontal, ItemSpacing = 8, LineSpacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        actions.Children.Add(Command("新增支票", "＋", "Ctrl+N", 'N', New, () => entryAvailable));
        actions.Children.Add(Command("儲存紀錄", "✓", "Ctrl+S", 'S', Save, () => entryAvailable));
        var direct = Command("直接列印", null, "Ctrl+Shift+P", 'D', DirectPrint, () => entryAvailable);
        var preview = Command("預覽與列印", "⎙", "Ctrl+P", 'P', ShowPrintPreview, () => entryAvailable, showKey: true);
        preview.Classes.Add("primary");
        actions.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, Children = { direct, preview }
        });
        var editorFooter = new Border
        {
            Classes = { "rule", "command-footer" },
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = actions
        };
        fields.Margin = new Thickness(24, 0, 24, 16);
        fields.Classes.Add("form-fields");
        var form = new ScrollViewer
        {
            Content = fields,
            HorizontalScrollBarVisibility = global::Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
        };
        Grid.SetRow(form, 1);
        editor.Children.Add(form);
        Grid.SetRow(editorFooter, 2);
        editorCommands = editorFooter;
        editorCommands.IsEnabled = false;
        editor.Children.Add(editorFooter);
        return editor;
    }

    private Control CreateArchive()
    {
        var archive = new Grid
        {
            Margin = new Thickness(20, 20, 20, 12),
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto,Auto")
        };
        var titleRow = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(recordCount, Dock.Right);
        titleRow.Children.Add(recordCount);
        titleRow.Children.Add(Heading("支票紀錄", 24));
        archive.Children.Add(titleRow);

        search.MinHeight = 44;
        search.VerticalContentAlignment = VerticalAlignment.Center;
        search.PlaceholderText = "輸入抬頭、備註、日期或銀行版型";
        AutomationProperties.SetName(search, "搜尋支票紀錄");
        shortcuts.Add("Ctrl+F", "跳到搜尋欄", FocusSearch, search, letter: 'F');
        var searchBar = new Grid
        {
            Margin = new Thickness(0, 0, 0, 14), ColumnDefinitions = new ColumnDefinitions("*,Auto")
        };
        var searchButton = Command("搜尋", "⌕", "Ctrl+Shift+F", 'Q', Find);
        searchButton.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(searchButton, 1);
        searchBar.Children.Add(search);
        searchBar.Children.Add(searchButton);
        Grid.SetRow(searchBar, 1);
        archive.Children.Add(searchBar);

        var headings = HistoryRow(true, "編號", "銀行版型", "支票日期", "支票抬頭", "金額");
        Grid.SetRow(headings, 2);
        archive.Children.Add(headings);

        history.Classes.Add("ledger");
        KeyboardNavigation.SetTabNavigation(history, KeyboardNavigationMode.Once);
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
        Grid.SetRow(listArea, 3);
        archive.Children.Add(listArea);

        previousPage = Command("上一頁", null, "Alt+PageUp", 'T', () => ChangeHistoryPage(-1),
            () => archivePane.IsVisible && previousPage.IsEffectivelyVisible && previousPage.IsEnabled);
        nextPage = Command("下一頁", null, "Alt+PageDown", 'Z', () => ChangeHistoryPage(1),
            () => archivePane.IsVisible && nextPage.IsEffectivelyVisible && nextPage.IsEnabled);
        AutomationProperties.SetLiveSetting(pageNumber, AutomationLiveSetting.Polite);
        historyPagination = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 8, 0, 0), Spacing = 10, IsVisible = false,
            Children = { previousPage, pageNumber, nextPage }
        };
        Grid.SetRow(historyPagination, 4);
        archive.Children.Add(historyPagination);

        deleteRecord = Command("刪除紀錄…", null, "Alt+Delete", 'X', DeleteRecord,
            () => archivePane.IsVisible && history.SelectedItem is Cheque);
        openRecord = Command("開啟這筆紀錄", "↗", "Ctrl+O", 'O', Open, () => history.SelectedItem is Cheque);
        openRecord.HorizontalAlignment = HorizontalAlignment.Right;
        var recordActions = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 8, 0, 0),
            Children = { deleteRecord, openRecord }
        };
        Grid.SetColumn(openRecord, 2);
        Grid.SetRow(recordActions, 5);
        archive.Children.Add(recordActions);
        history.SelectionChanged += (_, _) => UpdateRecordActions();
        UpdateRecordActions();
        return archive;
    }

    private Control CreateStatusBar()
    {
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto") };
        var keyboard = shortcuts.CreateKeyboardButton();
        errorDetails = Command("錯誤詳細資料", null, "Alt+E", 'E', ShowErrorDetails, () => diagnostic is not null);
        errorDetails.IsVisible = false;
        errorDetails.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(unsaved, 1);
        Grid.SetColumn(errorDetails, 2);
        Grid.SetColumn(keyboard, 3);
        unsaved.VerticalAlignment = VerticalAlignment.Center;
        status.Classes.Add("secondary");
        status.VerticalAlignment = VerticalAlignment.Center;
        status.Margin = new Thickness(0, 0, 12, 0);
        status.Text = "正在讀取銀行版型…";
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        bar.Children.Add(status);
        bar.Children.Add(unsaved);
        bar.Children.Add(errorDetails);
        bar.Children.Add(keyboard);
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
        templates.MinWidth = width < 560 ? 96 : 138;
        templates.MaxWidth = width < 560 ? 122 : 230;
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

    private void UpdateRecordActions() =>
        deleteRecord.IsEnabled = openRecord.IsEnabled = history.SelectedItem is Cheque;

    private void UpdateArchive(IReadOnlyList<Cheque> records, int count)
    {
        history.ItemsSource = records;
        history.IsVisible = count > 0;
        if (records.Count > 0) history.ScrollIntoView(0);
        UpdateRecordActions();
        recordCount.Text = $"共 {count} 筆";
        var pages = count == 0 ? 1 : (count - 1) / HistoryPageSize + 1;
        historyPagination.IsVisible = pages > 1;
        pageNumber.Text = $"第 {historyPage + 1}／{pages} 頁";
        previousPage.IsEnabled = historyPage > 0;
        nextPage.IsEnabled = historyPage + 1 < pages;
        emptyArchive.IsVisible = count == 0;
        var filtered = historyFilter.Length > 0;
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

    private Button Command(string label, string? symbol, Func<Task> action, char? visibleKey = null)
    {
        var text = visibleKey is { } letter ? KeyboardShortcuts.Label(label, letter) : label;
        var button = new Button { Content = symbol is null ? text : CommandLabel(text, symbol), Classes = { "command" } };
        AutomationProperties.SetName(button, label);
        button.Click += async (_, _) => await Run(action);
        return button;
    }

    private Button Command(string label, string? symbol, string keys, char letter, Func<Task> action,
        Func<bool>? available = null, bool showKey = false)
    {
        var button = Command(label, symbol, action, showKey ? letter : null);
        shortcuts.Add(keys, label, () => _ = Run(action), button, available, letter: letter);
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

    private Button FlyoutCommand(string label, string keys, char letter, MenuFlyout flyout)
    {
        var button = new Button { Content = label + "  ▾", Classes = { "command", "quiet" }, Flyout = flyout };
        AutomationProperties.SetName(button, label);
        shortcuts.Add(keys, label, () =>
        {
            if (flyout.IsOpen) flyout.Hide();
            else flyout.ShowAt(button);
        }, button, letter: letter);
        return button;
    }

    private static MenuItem MenuGroup(string label, params Control[] commands)
    {
        var group = new MenuItem { Header = label };
        AutomationProperties.SetName(group, label);
        foreach (var command in commands) group.Items.Add(command);
        return group;
    }

    private MenuItem MenuAction(string label, string keys, char letter, Func<Task> action,
        Func<bool>? available = null, MenuFlyout? flyout = null, string? help = null)
    {
        var gesture = KeyGesture.Parse(keys);
        var item = new MenuItem { Header = label, InputGesture = gesture, HotKey = gesture };
        AutomationProperties.SetName(item, label);

        async Task Activate()
        {
            if (available?.Invoke() == false) return;
            if (flyout is { IsOpen: true }) flyout.Hide();
            else if (item.Parent is MenuFlyoutPresenter menu) menu.Close();
            await Run(action);
        }

        shortcuts.Add(keys, label, () => _ = Activate(), item, available, letter: letter);
        if (help is not null)
        {
            KeyboardShortcuts.SetHint(item, keys, help, letter);
            AutomationProperties.SetHelpText(item, help);
        }
        item.Click += async (_, _) => await Activate();
        return item;
    }
}
