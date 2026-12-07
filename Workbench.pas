unit Workbench;

{$mode objfpc}{$H+}{$codepage utf8}

interface

uses Classes, SysUtils, Forms, Controls, Graphics, StdCtrls, ExtCtrls, ComCtrls,
  Dialogs, DateTimePicker, Menus, ChequeData, AppUpdate;

type
  TWorkbench = class(TForm)
  private
    Store: TChequeStore;
    TemplatePath: string;
    CurrentID: Int64;
    History: TCheques;
    StubDateEdit, DateEdit: TDateTimePicker;
    StubPayeeEdit, PayeeEdit, AmountEdit, WordsEdit,
      MemoEdit, SearchEdit: TEdit;
    WholeCheck: TCheckBox;
    EntryTitle, Status: TLabel;
    Records: TListView;
    Archive: TPanel;
    SearchButton, OpenButton: TButton;
    UpdateTimer: TTimer;
    UpdateWorker: TUpdateWorker;
    ManualCheck, StartupCheck: Boolean;
    LoadingEntry, Dirty: Boolean;
    function BuildEntry: TCheque;
    function CanDiscard: Boolean;
    procedure LoadEntry(const Entry: TCheque);
    procedure RefreshHistory;
    procedure SetStatus(const S: string; IsError: Boolean = False);
    procedure Changed(Sender: TObject);
    procedure AmountChanged(Sender: TObject);
    procedure ConvertClick(Sender: TObject);
    procedure NewClick(Sender: TObject);
    procedure SaveClick(Sender: TObject);
    procedure PreviewClick(Sender: TObject);
    procedure DesignClick(Sender: TObject);
    procedure SearchClick(Sender: TObject);
    procedure SearchKey(Sender: TObject; var Key: Word; Shift: TShiftState);
    procedure OpenClick(Sender: TObject);
    procedure ResizeArchive(Sender: TObject);
    procedure ConfirmClose(Sender: TObject; var CanClose: Boolean);
    procedure AboutClick(Sender: TObject);
    procedure OpenRepositoryClick(Sender: TObject);
    procedure CheckUpdateClick(Sender: TObject);
    procedure PollUpdate(Sender: TObject);
    procedure StartUpdateTask(Task: TUpdateTask; const AvailableRelease: TReleaseInfo);
  public
    constructor Create(TheOwner: TComponent); override;
    destructor Destroy; override;
  end;

var MainWindow: TWorkbench;

implementation

uses LCLType, LCLIntf, ChequeReport, AppInfo;

const
  Ink = $003A2621;
  Muted = $0064574C;
  Surface = $00F8F6F2;
  Accent = $00745B17;

function AddLabel(Parent: TWinControl; const Text: string; X,Y: Integer;
  Size: Integer = 10): TLabel;
begin
  Result := TLabel.Create(Parent);
  Result.Parent := Parent;
  Result.Caption := Text;
  Result.Font.Size := Size;
  Result.SetBounds(X,Y,0,0);
end;

function AddButton(Parent: TWinControl; const Text: string; X,Y,W: Integer;
  Handler: TNotifyEvent): TButton;
begin
  Result := TButton.Create(Parent);
  Result.Parent := Parent;
  Result.Caption := Text;
  Result.SetBounds(X,Y,W,44);
  Result.OnClick := Handler;
end;

function AddEdit(Parent: TWinControl; const Text: string; X,Y,W: Integer;
  Handler: TNotifyEvent): TEdit;
var LabelControl: TLabel;
begin
  LabelControl := AddLabel(Parent,Text,X,Y);
  Result := TEdit.Create(Parent);
  Result.Parent := Parent;
  Result.AutoSize := False;
  Result.SetBounds(X,Y+23,W,33);
  Result.OnChange := Handler;
  LabelControl.FocusControl := Result;
end;

function AddDatePicker(Parent: TWinControl; const Text: string; X,Y,W: Integer;
  Handler: TNotifyEvent): TDateTimePicker;
var DateLabel: TLabel;
begin
  DateLabel := AddLabel(Parent,Text,X,Y);
  Result := TDateTimePicker.Create(Parent);
  Result.Parent := Parent;
  Result.SetBounds(X,Y+23,W,33);
  Result.DateDisplayOrder := ddoYMD;
  Result.DateSeparator := '-';
  Result.LeadingZeros := True;
  Result.MinDate := EncodeDate(1912,1,1);
  Result.MaxDate := EncodeDate(9999,12,31);
  Result.OnChange := Handler;
  DateLabel.FocusControl := Result;
end;

constructor TWorkbench.Create(TheOwner: TComponent);
var
  Header, Editor: TPanel;
  Title: TLabel;
  DataFolder: string;
  Button: TButton;
  Empty: TCheque;
  Column: TListColumn;
  MainMenu: TMainMenu;
  HelpMenu, AboutItem, UpdateItem: TMenuItem;
  procedure AddColumn(const Text: string; W: Integer);
  begin
    Column := Records.Columns.Add;
    Column.Caption := Text;
    Column.Width := W;
  end;
begin
  inherited CreateNew(TheOwner,1);
  Caption := Format('支票套印 · v%s',[AppVersion]);
  Position := poScreenCenter;
  Color := Surface;
  Font.Name := 'Microsoft JhengHei UI';
  Font.Size := 11;
  Font.Color := Ink;
  ClientWidth := 1040;
  ClientHeight := 627;
  Constraints.MinWidth := 1020;
  Constraints.MinHeight := 655;
  OnCloseQuery := @ConfirmClose;
  MainMenu := TMainMenu.Create(Self);
  Menu := MainMenu;
  HelpMenu := TMenuItem.Create(MainMenu);
  HelpMenu.Caption := '說明(&H)';
  MainMenu.Items.Add(HelpMenu);
  UpdateItem := TMenuItem.Create(MainMenu);
  UpdateItem.Caption := '檢查更新…';
  UpdateItem.OnClick := @CheckUpdateClick;
  HelpMenu.Add(UpdateItem);
  AboutItem := TMenuItem.Create(MainMenu);
  AboutItem.Caption := '關於支票套印…';
  AboutItem.OnClick := @AboutClick;
  HelpMenu.Add(AboutItem);

  Header := TPanel.Create(Self);
  Header.Parent := Self;
  Header.Align := alTop;
  Header.Height := 80;
  Header.BevelOuter := bvNone;
  Header.Color := Accent;
  Title := AddLabel(Header,'支票套印',24,18,21);
  Title.Font.Color := clWhite;
  Title.Font.Style := [fsBold];
  Title := AddLabel(Header,'存根與支票 · A4 套印',180,33,10);
  Title.Font.Color := clWhite;

  Editor := TPanel.Create(Self);
  Editor.Parent := Self;
  Editor.Align := alLeft;
  Editor.Width := 510;
  Editor.BevelOuter := bvNone;
  EntryTitle := AddLabel(Editor,'新增支票',24,18,16);
  EntryTitle.Font.Style := [fsBold];
  Button := AddButton(Editor,'新增',400,12,85,@NewClick);

  Title := AddLabel(Editor,'支票',24,64,12);
  Title.Font.Style := [fsBold];
  DateEdit := AddDatePicker(Editor,'支票日期（西元）',24,94,175,@Changed);
  PayeeEdit := AddEdit(Editor,'支票抬頭',216,94,269,@Changed);
  AmountEdit := AddEdit(Editor,'金額（新臺幣元）',24,160,175,@AmountChanged);
  WordsEdit := AddEdit(Editor,'中文金額',24,226,461,@Changed);
  WholeCheck := TCheckBox.Create(Editor);
  WholeCheck.Parent := Editor;
  WholeCheck.Caption := '加上「整」';
  WholeCheck.SetBounds(216,183,116,33);
  WholeCheck.OnChange := @AmountChanged;
  AddButton(Editor,'重新轉換',382,176,103,@ConvertClick);

  Title := AddLabel(Editor,'存根',24,298,12);
  Title.Font.Style := [fsBold];
  StubDateEdit := AddDatePicker(Editor,'存根日期（西元）',24,328,175,@Changed);
  StubPayeeEdit := AddEdit(Editor,'存根抬頭',216,328,269,@Changed);
  MemoEdit := AddEdit(Editor,'存根備註',24,394,461,@Changed);
  AddButton(Editor,'調整版型',24,480,105,@DesignClick);
  AddButton(Editor,'儲存紀錄',245,480,110,@SaveClick);
  Button := AddButton(Editor,'預覽與列印',365,480,120,@PreviewClick);
  Button.Default := True;

  Archive := TPanel.Create(Self);
  Archive.Parent := Self;
  Archive.Align := alClient;
  Archive.BevelOuter := bvNone;
  Archive.Color := clWhite;
  Title := AddLabel(Archive,'歷史紀錄',24,18,16);
  Title.Font.Style := [fsBold];
  SearchEdit := AddEdit(Archive,'搜尋抬頭、備註或日期',24,63,335,nil);
  SearchEdit.OnKeyDown := @SearchKey;
  SearchButton := AddButton(Archive,'搜尋',375,80,106,@SearchClick);
  Records := TListView.Create(Archive);
  Records.Parent := Archive;
  Records.SetBounds(24,136,Archive.ClientWidth-48,323);
  Records.ViewStyle := vsReport;
  Records.ReadOnly := True;
  Records.RowSelect := True;
  Records.HideSelection := False;
  Records.OnDblClick := @OpenClick;
  AddColumn('編號',64);
  AddColumn('支票日期',112);
  AddColumn('支票抬頭',169);
  AddColumn('金額',115);
  OpenButton := AddButton(Archive,'載入選取紀錄',24,478,148,@OpenClick);
  Archive.OnResize := @ResizeArchive;
  ResizeArchive(Archive);

  Status := TLabel.Create(Self);
  Status.Parent := Self;
  Status.Align := alBottom;
  Status.AutoSize := False;
  Status.Height := 34;
  Status.BorderSpacing.Left := 24;
  Status.Layout := tlCenter;

  DataFolder := IncludeTrailingPathDelimiter(SysUtils.GetEnvironmentVariable('LOCALAPPDATA'))+'ChequeWorkbench';
  if not ForceDirectories(DataFolder) then
    raise Exception.Create('無法建立本機支票資料夾。');
  TemplatePath := IncludeTrailingPathDelimiter(DataFolder)+'cheque.lrf';
  Store := TChequeStore.Create(IncludeTrailingPathDelimiter(DataFolder)+'cheques.sqlite3');
  Empty := Default(TCheque);
  Empty.StubDate := Date;
  Empty.ChequeDate := Date;
  LoadEntry(Empty);
  RefreshHistory;
  StartupCheck := True;
  UpdateTimer := TTimer.Create(Self);
  UpdateTimer.Interval := 500;
  UpdateTimer.OnTimer := @PollUpdate;
  UpdateTimer.Enabled := True;
end;

destructor TWorkbench.Destroy;
begin
  if Archive <> nil then Archive.OnResize := nil;
  if UpdateTimer <> nil then UpdateTimer.Enabled := False;
  if UpdateWorker <> nil then
  begin
    UpdateWorker.Terminate;
    UpdateWorker.WaitFor;
    if UpdateWorker.StagedFile <> '' then SysUtils.DeleteFile(UpdateWorker.StagedFile);
    FreeAndNil(UpdateWorker);
  end;
  Store.Free;
  inherited Destroy;
end;

procedure TWorkbench.ResizeArchive(Sender: TObject);
begin
  SearchButton.Left := Archive.ClientWidth-130;
  SearchEdit.Width := SearchButton.Left-36;
  OpenButton.Top := Archive.ClientHeight-67;
  Records.SetBounds(24,136,Archive.ClientWidth-48,OpenButton.Top-150);
  Records.Columns[2].Width := Records.Width-311;
end;

procedure TWorkbench.SetStatus(const S: string; IsError: Boolean);
begin
  if IsError then Status.Font.Color := $002621A0 else Status.Font.Color := Muted;
  Status.Caption := S;
end;

procedure TWorkbench.LoadEntry(const Entry: TCheque);
begin
  LoadingEntry := True;
  try
    CurrentID := Entry.ID;
    if CurrentID = 0 then EntryTitle.Caption := '新增支票'
    else EntryTitle.Caption := Format('編輯紀錄 #%d',[CurrentID]);
    StubDateEdit.Date := Entry.StubDate;
    DateEdit.Date := Entry.ChequeDate;
    StubPayeeEdit.Text := Entry.StubPayee;
    PayeeEdit.Text := Entry.Payee;
    MemoEdit.Text := Entry.Memo;
    if Entry.Amount > 0 then AmountEdit.Text := IntToStr(Entry.Amount) else AmountEdit.Clear;
    WholeCheck.Checked := Entry.Whole;
    WordsEdit.Text := Entry.AmountWords;
    Dirty := False;
  finally
    LoadingEntry := False;
  end;
end;

function TWorkbench.BuildEntry: TCheque;
begin
  Result := Default(TCheque);
  Result.ID := CurrentID;
  Result.ChequeDate := DateEdit.Date;
  Result.StubDate := StubDateEdit.Date;
  if not ReadAmount(AmountEdit.Text,Result.Amount) then
  begin
    AmountEdit.SetFocus;
    raise Exception.Create('金額須為 1 至 9,999,999,999 的整數，請輸入半形數字。');
  end;
  Result.StubPayee := Trim(StubPayeeEdit.Text);
  Result.Payee := Trim(PayeeEdit.Text);
  Result.Memo := Trim(MemoEdit.Text);
  Result.Whole := WholeCheck.Checked;
  Result.AmountWords := Trim(WordsEdit.Text);
  if Result.AmountWords = '' then Result.AmountWords := AmountInWords(Result.Amount,Result.Whole);
end;

procedure TWorkbench.RefreshHistory;
var Entry: TCheque; Item: TListItem;
begin
  History := Store.Search(Trim(SearchEdit.Text));
  Records.Items.BeginUpdate;
  try
    Records.Items.Clear;
    for Entry in History do
    begin
      Item := Records.Items.Add;
      Item.Caption := IntToStr(Entry.ID);
      Item.SubItems.Add(ISODate(Entry.ChequeDate));
      Item.SubItems.Add(Entry.Payee);
      Item.SubItems.Add(IntToStr(Entry.Amount));
    end;
  finally
    Records.Items.EndUpdate;
  end;
  if Length(History) = 0 then SetStatus('沒有符合條件的支票紀錄。')
  else SetStatus(Format('共 %d 筆紀錄',[Length(History)]));
end;

function TWorkbench.CanDiscard: Boolean;
begin
  Result := not Dirty or
    (MessageDlg('捨棄目前尚未儲存的變更？',mtConfirmation,[mbYes,mbNo],0) = mrYes);
end;

procedure TWorkbench.Changed(Sender: TObject);
begin
  if not LoadingEntry then Dirty := True;
end;

procedure TWorkbench.AmountChanged(Sender: TObject);
var Amount: Int64;
begin
  if LoadingEntry then Exit;
  Changed(Sender);
  if ReadAmount(AmountEdit.Text,Amount) then
    WordsEdit.Text := AmountInWords(Amount,WholeCheck.Checked)
  else WordsEdit.Clear;
end;

procedure TWorkbench.ConvertClick(Sender: TObject);
begin
  AmountChanged(Sender);
  if WordsEdit.Text = '' then SetStatus('請先輸入有效金額。',True)
  else SetStatus('已更新中文金額。');
end;

procedure TWorkbench.NewClick(Sender: TObject);
var Entry: TCheque;
begin
  if not CanDiscard then Exit;
  Entry := Default(TCheque);
  Entry.StubDate := Date;
  Entry.ChequeDate := Date;
  LoadEntry(Entry);
  PayeeEdit.SetFocus;
  SetStatus('新增支票。');
end;

procedure TWorkbench.SaveClick(Sender: TObject);
var Entry: TCheque;
begin
  try
    Entry := BuildEntry;
    Store.Save(Entry);
    LoadEntry(Entry);
    RefreshHistory;
    SetStatus(Format('已儲存紀錄 #%d',[Entry.ID]));
  except on E: Exception do SetStatus(E.Message,True); end;
end;

procedure TWorkbench.PreviewClick(Sender: TObject);
begin
  try
    PreviewCheque(TemplatePath,BuildEntry);
  except on E: Exception do MessageDlg(E.Message,mtError,[mbOK],0); end;
end;

procedure TWorkbench.DesignClick(Sender: TObject);
begin
  try
    DesignCheque(TemplatePath);
  except on E: Exception do MessageDlg(E.Message,mtError,[mbOK],0); end;
end;

procedure TWorkbench.SearchClick(Sender: TObject);
begin
  try RefreshHistory;
  except on E: Exception do SetStatus(E.Message,True); end;
end;

procedure TWorkbench.SearchKey(Sender: TObject; var Key: Word; Shift: TShiftState);
begin
  if Key <> VK_RETURN then Exit;
  Key := 0;
  SearchClick(Sender);
end;

procedure TWorkbench.OpenClick(Sender: TObject);
begin
  if Records.Selected = nil then
  begin
    SetStatus('請先選取一筆紀錄。',True);
    Exit;
  end;
  if not CanDiscard then Exit;
  LoadEntry(History[Records.Selected.Index]);
  SetStatus(Format('已載入紀錄 #%d',[CurrentID]));
end;

procedure TWorkbench.ConfirmClose(Sender: TObject; var CanClose: Boolean);
begin
  CanClose := CanDiscard;
end;

procedure TWorkbench.OpenRepositoryClick(Sender: TObject);
begin
  if not OpenURL(RepositoryURL) then
    MessageDlg('無法開啟瀏覽器。'+LineEnding+RepositoryURL,mtError,[mbOK],0);
end;

procedure TWorkbench.AboutClick(Sender: TObject);
var AboutForm: TForm; Title: TLabel; CloseButton: TButton;
begin
  AboutForm := TForm.CreateNew(Self);
  try
    AboutForm.Caption := '關於支票套印';
    AboutForm.BorderStyle := bsDialog;
    AboutForm.Position := poOwnerFormCenter;
    AboutForm.Font.Assign(Font);
    AboutForm.ClientWidth := 435;
    AboutForm.ClientHeight := 174;
    Title := AddLabel(AboutForm,'支票套印',24,18,18);
    Title.Font.Style := [fsBold];
    AddLabel(AboutForm,Format('版本 %s · Windows x64',[AppVersion]),24,55);
    AddLabel(AboutForm,'Lazarus · LazReport · SQLite',24,80);
    AddButton(AboutForm,'GitHub 專案',24,112,132,@OpenRepositoryClick);
    CloseButton := AddButton(AboutForm,'關閉',308,112,103,nil);
    CloseButton.ModalResult := mrOK;
    CloseButton.Cancel := True;
    AboutForm.ShowModal;
  finally
    AboutForm.Free;
  end;
end;

procedure TWorkbench.StartUpdateTask(Task: TUpdateTask; const AvailableRelease: TReleaseInfo);
begin
  UpdateWorker := TUpdateWorker.Create(Task,AvailableRelease);
  UpdateWorker.Start;
  UpdateTimer.Enabled := True;
end;

procedure TWorkbench.CheckUpdateClick(Sender: TObject);
begin
  ManualCheck := True;
  if UpdateWorker <> nil then
  begin
    SetStatus('正在處理軟體更新。');
    Exit;
  end;
  StartupCheck := False;
  SetStatus('正在檢查更新…');
  StartUpdateTask(utCheck,Default(TReleaseInfo));
end;

procedure TWorkbench.PollUpdate(Sender: TObject);
var
  AvailableRelease: TReleaseInfo;
  Task: TUpdateTask;
  Problem, StagedFile: string;
begin
  if StartupCheck then
  begin
    StartupCheck := False;
    StartUpdateTask(utCheck,Default(TReleaseInfo));
    Exit;
  end;
  if (UpdateWorker = nil) or not UpdateWorker.Finished or (Screen.ActiveForm <> Self) then Exit;
  UpdateTimer.Enabled := False;
  Task := UpdateWorker.Task;
  Problem := UpdateWorker.ErrorText;
  AvailableRelease := UpdateWorker.Release;
  StagedFile := UpdateWorker.StagedFile;
  FreeAndNil(UpdateWorker);
  if Problem <> '' then
  begin
    if ManualCheck or (Task = utDownload) then SetStatus(Problem,True);
    Exit;
  end;
  if Task = utCheck then
  begin
    if AvailableRelease.Tag = '' then
    begin
      if ManualCheck then SetStatus('目前已是最新版本。');
      Exit;
    end;
    if Dirty then
    begin
      SetStatus('有新版可下載。請先儲存，再從「說明」檢查更新。');
      Exit;
    end;
    if MessageDlg(Format('找到新版 %s。要下載並重新啟動程式嗎？',[AvailableRelease.Tag]),
      mtConfirmation,[mbYes,mbNo],0) <> mrYes then
    begin
      SetStatus('已略過這次更新。');
      Exit;
    end;
    SetStatus('正在下載並驗證新版…');
    StartUpdateTask(utDownload,AvailableRelease);
    Exit;
  end;
  if Dirty then
  begin
    SysUtils.DeleteFile(StagedFile);
    SetStatus('有尚未儲存的變更。請儲存後再檢查更新。');
    Exit;
  end;
  try
    StartUpdateInstaller(StagedFile,AvailableRelease.Digest);
    Close;
  except
    on E: Exception do
    begin
      SysUtils.DeleteFile(StagedFile);
      SetStatus(E.Message,True);
    end;
  end;
end;

end.
