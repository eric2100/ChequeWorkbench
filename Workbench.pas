unit Workbench;

{$mode objfpc}{$H+}{$codepage utf8}

interface

uses Classes, SysUtils, Forms, Controls, Graphics, StdCtrls, ExtCtrls, ComCtrls,
  Dialogs, DateTimePicker, Menus, ChequeData, ChequeReport, AppUpdate;

type
  TInputControl = record
    Definition: TReportInput;
    Control: TWinControl;
  end;

  TWorkbench = class(TForm)
  private
    Store: TChequeStore;
    TemplatePath, LibraryPath, CoopTemplate: string;
    CurrentEntry: TCheque;
    TemplateBox: TComboBox;
    FieldsScroll: TScrollBox;
    Inputs: array of TInputControl;
    History: TCheques;
    AmountEdit, WordsEdit, SearchEdit: TEdit;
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
    function SelectTemplate(const ID: string): Boolean;
    function SelectedTemplateID: string;
    procedure FillTemplateList;
    procedure BuildInputs(const Definitions: TReportInputs);
    procedure TemplateChanged(Sender: TObject);
    procedure ImportClick(Sender: TObject);
    procedure CopyTemplateClick(Sender: TObject);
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

uses LCLType, LCLIntf, LazFileUtils, FileUtil, Math, AppInfo;

const
  Ink = $00372A24;
  Muted = $00635B52;
  Surface = $00F5F3EF;
  Accent = $0044331C;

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
  LabelControl.AutoSize := False;
  LabelControl.SetBounds(X,Y,W,22);
  LabelControl.Hint := Text;
  LabelControl.ShowHint := True;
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
  DateLabel.AutoSize := False;
  DateLabel.SetBounds(X,Y,W,22);
  DateLabel.Hint := Text;
  DateLabel.ShowHint := True;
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
  Header, Editor, TemplateBar, Actions: TPanel;
  Title: TLabel;
  DataFolder: string;
  Button: TButton;
  Empty: TCheque;
  Column: TListColumn;
  MainMenu: TMainMenu;
  HelpMenu, AboutItem, UpdateItem, TemplatesMenu, CopyItem: TMenuItem;
  procedure AddColumn(const Text: string; W: Integer);
  begin
    Column := Records.Columns.Add;
    Column.Caption := Text;
    Column.Width := W;
  end;
begin
  inherited CreateNew(TheOwner,1);
  Caption := Format('%s · v%s',[AppName,AppVersion]);
  Position := poScreenCenter;
  Color := Surface;
  Font.Name := 'Microsoft JhengHei UI';
  Font.Size := 11;
  Font.Color := Ink;
  ClientWidth := 1040;
  ClientHeight := 690;
  Constraints.MinWidth := 1020;
  Constraints.MinHeight := 655;
  OnCloseQuery := @ConfirmClose;
  MainMenu := TMainMenu.Create(Self);
  Menu := MainMenu;
  TemplatesMenu := TMenuItem.Create(MainMenu);
  TemplatesMenu.Caption := '版型(&T)';
  MainMenu.Items.Add(TemplatesMenu);
  CopyItem := TMenuItem.Create(MainMenu);
  CopyItem.Caption := '複製目前版型…';
  CopyItem.OnClick := @CopyTemplateClick;
  TemplatesMenu.Add(CopyItem);
  HelpMenu := TMenuItem.Create(MainMenu);
  HelpMenu.Caption := '說明(&H)';
  MainMenu.Items.Add(HelpMenu);
  UpdateItem := TMenuItem.Create(MainMenu);
  UpdateItem.Caption := '檢查更新…';
  UpdateItem.OnClick := @CheckUpdateClick;
  HelpMenu.Add(UpdateItem);
  AboutItem := TMenuItem.Create(MainMenu);
  AboutItem.Caption := '關於'+AppName+'…';
  AboutItem.OnClick := @AboutClick;
  HelpMenu.Add(AboutItem);

  Header := TPanel.Create(Self);
  Header.Parent := Self;
  Header.Align := alTop;
  Header.Height := 64;
  Header.BevelOuter := bvNone;
  Header.Color := Accent;
  Title := AddLabel(Header,AppName,24,12,20);
  Title.Font.Color := clWhite;
  Title.Font.Style := [fsBold];

  Editor := TPanel.Create(Self);
  Editor.Parent := Self;
  Editor.Align := alLeft;
  Editor.Width := 510;
  Editor.BevelOuter := bvNone;
  TemplateBar := TPanel.Create(Editor);
  TemplateBar.Parent := Editor;
  TemplateBar.Align := alTop;
  TemplateBar.Height := 110;
  TemplateBar.BevelOuter := bvNone;
  AddLabel(TemplateBar,'銀行版型',24,12);
  TemplateBox := TComboBox.Create(TemplateBar);
  TemplateBox.Parent := TemplateBar;
  TemplateBox.Style := csDropDownList;
  TemplateBox.SetBounds(24,36,339,34);
  TemplateBox.OnChange := @TemplateChanged;
  AddButton(TemplateBar,'匯入版型',375,27,110,@ImportClick);
  EntryTitle := AddLabel(TemplateBar,'新增支票',24,78,14);
  EntryTitle.Font.Style := [fsBold];

  Actions := TPanel.Create(Editor);
  Actions.Parent := Editor;
  Actions.Align := alBottom;
  Actions.Height := 65;
  Actions.BevelOuter := bvNone;
  AddButton(Actions,'調整版型',24,8,105,@DesignClick);
  AddButton(Actions,'新增',139,8,85,@NewClick);
  AddButton(Actions,'儲存紀錄',245,8,110,@SaveClick);
  Button := AddButton(Actions,'預覽與列印',365,8,120,@PreviewClick);
  Button.Default := True;

  FieldsScroll := TScrollBox.Create(Editor);
  FieldsScroll.Parent := Editor;
  FieldsScroll.Align := alClient;
  FieldsScroll.BorderStyle := bsNone;
  FieldsScroll.AutoScroll := True;
  FieldsScroll.HorzScrollBar.Visible := False;

  Archive := TPanel.Create(Self);
  Archive.Parent := Self;
  Archive.Align := alClient;
  Archive.BevelOuter := bvNone;
  Archive.Color := clWhite;
  Title := AddLabel(Archive,'歷史紀錄',24,18,16);
  Title.Font.Style := [fsBold];
  SearchEdit := AddEdit(Archive,'搜尋抬頭、日期、版型或欄位內容',24,63,335,nil);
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
  AddColumn('銀行版型',105);
  AddColumn('支票日期',100);
  AddColumn('抬頭',105);
  AddColumn('金額',95);
  OpenButton := AddButton(Archive,'開啟這筆紀錄',24,478,148,@OpenClick);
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
  CoopTemplate := IncludeTrailingPathDelimiter(DataFolder)+'cheque.lrf';
  LibraryPath := IncludeTrailingPathDelimiter(DataFolder)+'templates'+PathDelim;
  if not ForceDirectoriesUTF8(LibraryPath) then
    raise Exception.Create('無法建立銀行版型資料夾。');
  Store := TChequeStore.Create(IncludeTrailingPathDelimiter(DataFolder)+'cheques.sqlite3');
  FillTemplateList;
  try
    SelectTemplate('');
  except
    // A damaged custom layout must not prevent the database and other layouts opening.
    on E: Exception do
    begin
      ShowMessage(Format('合作金庫自訂版型無法讀取，目前使用內建合庫座標。%s%s',
        [LineEnding,E.Message]));
      TemplatePath := '';
      TemplateBox.ItemIndex := 0;
      BuildInputs(ReadReportInputs(''));
    end;
  end;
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
  Records.Columns[3].Width := Max(80,Records.Width-380);
end;

procedure TWorkbench.SetStatus(const S: string; IsError: Boolean);
begin
  if IsError then Status.Font.Color := $002621A0 else Status.Font.Color := Muted;
  Status.Caption := S;
end;

procedure TWorkbench.FillTemplateList;
var Search: TSearchRec; Code: LongInt; ID: string;
begin
  TemplateBox.Items.BeginUpdate;
  try
    TemplateBox.Items.Clear;
    TemplateBox.Items.Add(DefaultTemplateName);
    Code := FindFirstUTF8(LibraryPath+'*',faAnyFile,Search);
    if Code = 0 then
    try
      repeat
        if (Search.Attr and faDirectory = 0) and SameText(ExtractFileExt(Search.Name),'.lrf') then
        begin
          ID := ChangeFileExt(Search.Name,'');
          if not SameText(ID,DefaultTemplateName) then TemplateBox.Items.Add(ID);
        end;
      until FindNextUTF8(Search) <> 0;
    finally FindCloseUTF8(Search); end;
  finally TemplateBox.Items.EndUpdate; end;
end;

function TWorkbench.SelectedTemplateID: string;
begin
  Result := '';
  if TemplateBox.ItemIndex > 0 then Result := TemplateBox.Items[TemplateBox.ItemIndex];
end;

function TWorkbench.SelectTemplate(const ID: string): Boolean;
var Index: Integer; NextPath: string; Definitions: TReportInputs; PreviousLoading: Boolean;
begin
  if ID = '' then
  begin
    Index := 0;
    if FileExistsUTF8(CoopTemplate) then NextPath := CoopTemplate else NextPath := '';
  end
  else
  begin
    Index := TemplateBox.Items.IndexOf(ID);
    NextPath := LibraryPath+ID+'.lrf';
    if (Index < 1) or not FileExistsUTF8(NextPath) then
    begin
      SetStatus(Format('找不到版型「%s」。請重新匯入同名的 .lrf 檔案。',[ID]),True);
      Exit(False);
    end;
  end;
  Definitions := ReadReportInputs(NextPath);
  BuildInputs(Definitions);
  TemplatePath := NextPath;
  PreviousLoading := LoadingEntry;
  LoadingEntry := True;
  try TemplateBox.ItemIndex := Index;
  finally LoadingEntry := PreviousLoading; end;
  Result := True;
end;

procedure TWorkbench.BuildInputs(const Definitions: TReportInputs);
var
  I, Y, Column: Integer;
  PreviousLoading, HasWords: Boolean;
  Section: TLabel;
  procedure NextRow;
  begin
    if Column = 0 then Exit;
    Column := 0;
    Inc(Y,66);
  end;
  procedure AddSection(const Title: string; First, Last: TInputKind);
  var Kind: TInputKind; HasSection: Boolean; Field: TReportInput; Index, X, W: Integer;
  begin
    HasSection := False;
    for Field in Definitions do
      if Field.Kind in [First..Last] then HasSection := True;
    if not HasSection then Exit;
    Section := AddLabel(FieldsScroll,Title,24,Y,12);
    Section.Font.Style := [fsBold];
    Inc(Y,31);
    for Kind := First to Last do
      for Index := 0 to High(Definitions) do
      begin
        Field := Definitions[Index];
        if Field.Kind <> Kind then Continue;
        if Kind in [ikWords,ikMemo] then NextRow;
        if Column = 0 then begin X := 24; W := 177; end
        else begin X := 216; W := 246; end;
        if Kind in [ikWords,ikMemo] then W := 438;
        if Kind in [ikDate,ikChequeDate,ikStubDate] then
          Inputs[Index].Control := AddDatePicker(FieldsScroll,Field.LabelText,X,Y,W,@Changed)
        else if Kind = ikAmount then
        begin
          AmountEdit := AddEdit(FieldsScroll,Field.LabelText,X,Y,W,@AmountChanged);
          Inputs[Index].Control := AmountEdit;
        end
        else
        begin
          Inputs[Index].Control := AddEdit(FieldsScroll,Field.LabelText,X,Y,W,@Changed);
          if Kind = ikWords then WordsEdit := TEdit(Inputs[Index].Control);
        end;
        Inc(Column);
        if (Kind = ikAmount) and HasWords then
        begin
          WholeCheck := TCheckBox.Create(FieldsScroll);
          WholeCheck.Parent := FieldsScroll;
          WholeCheck.Caption := '加上「整」';
          WholeCheck.SetBounds(216,Y+23,126,33);
          WholeCheck.OnChange := @AmountChanged;
          AddButton(FieldsScroll,'重新轉換',352,Y+16,110,@ConvertClick);
          NextRow;
        end
        else if (Column = 2) or (Kind in [ikWords,ikMemo]) then NextRow;
      end;
    NextRow;
    Inc(Y,10);
  end;
begin
  PreviousLoading := LoadingEntry;
  LoadingEntry := True;
  FieldsScroll.DisableAlign;
  try
    FieldsScroll.VertScrollBar.Position := 0;
    while FieldsScroll.ControlCount > 0 do FieldsScroll.Controls[0].Free;
    AmountEdit := nil;
    WordsEdit := nil;
    WholeCheck := nil;
    SetLength(Inputs,Length(Definitions));
    HasWords := False;
    for I := 0 to High(Definitions) do
    begin
      Inputs[I].Definition := Definitions[I];
      HasWords := HasWords or (Definitions[I].Kind = ikWords);
    end;
    Y := 8;
    Column := 0;
    AddSection('支票',ikChequeDate,ikWords);
    AddSection('存根',ikStubDate,ikMemo);
    AddSection('其他欄位',ikText,ikDate);
  finally
    FieldsScroll.EnableAlign;
    LoadingEntry := PreviousLoading;
  end;
end;

procedure TWorkbench.TemplateChanged(Sender: TObject);
var ID: string; Blank: TCheque; Prior: Integer;
begin
  if LoadingEntry or (TemplateBox.ItemIndex < 0) then Exit;
  ID := SelectedTemplateID;
  if ID = CurrentEntry.TemplateID then Exit;
  Prior := 0;
  if CurrentEntry.TemplateID <> '' then Prior := TemplateBox.Items.IndexOf(CurrentEntry.TemplateID);
  try
    if CanDiscard and SelectTemplate(ID) then
    begin
      Blank := Default(TCheque);
      Blank.TemplateID := ID;
      LoadEntry(Blank);
      Exit;
    end;
  except on E: Exception do MessageDlg(E.Message,mtError,[mbOK],0); end;
  TemplateBox.ItemIndex := Prior;
end;

procedure TWorkbench.ImportClick(Sender: TObject);
var Dialog: TOpenDialog; ID, Destination: string; Blank: TCheque;
begin
  if not CanDiscard then Exit;
  Dialog := TOpenDialog.Create(Self);
  try
    Dialog.Title := '匯入 LazReport 支票版型';
    Dialog.Filter := 'LazReport 版型 (*.lrf)|*.lrf';
    Dialog.Options := Dialog.Options+[ofFileMustExist];
    if not Dialog.Execute then Exit;
    try
      if not SameText(ExtractFileExt(Dialog.FileName),'.lrf') then
        raise Exception.Create('請選擇 LazReport 的 .lrf 檔案。');
      ID := ChangeFileExt(ExtractFileName(Dialog.FileName),'');
      Destination := LibraryPath+ID+'.lrf';
      if SameText(ID,DefaultTemplateName) or FileExistsUTF8(Destination) then
        raise Exception.Create('已有同名版型。請將要匯入的檔案改名後再試。');
      ReadReportInputs(Dialog.FileName);
      if not CopyFile(Dialog.FileName,Destination,[]) then
        raise Exception.Create('無法將版型複製到本機。');
      FillTemplateList;
      if SelectTemplate(ID) then
      begin
        Blank := Default(TCheque);
        Blank.TemplateID := ID;
        LoadEntry(Blank);
        SetStatus(Format('已匯入版型「%s」。',[ID]));
      end;
    except on E: Exception do MessageDlg(E.Message,mtError,[mbOK],0); end;
  finally Dialog.Free; end;
end;

procedure TWorkbench.CopyTemplateClick(Sender: TObject);
var ID, Destination: string; Ch: Char; Blank: TCheque;
begin
  if not CanDiscard then Exit;
  ID := '';
  if not InputQuery('複製版型','輸入新銀行或版型名稱',ID) then Exit;
  ID := Trim(ID);
  try
    if (ID = '') or (Length(ID) > 150) or (ID[Length(ID)] = '.') then
      raise Exception.Create('請輸入有效的版型名稱。');
    for Ch in ID do
      if (Ch < #32) or (Ch in ['\','/',':','*','?','"','<','>','|']) then
        raise Exception.Create('版型名稱不能包含 Windows 檔名的保留字元。');
    Destination := LibraryPath+ID+'.lrf';
    if SameText(ID,DefaultTemplateName) or FileExistsUTF8(Destination) then
      raise Exception.Create('已有同名版型，請使用其他名稱。');
    CopyChequeTemplate(TemplatePath,Destination);
    FillTemplateList;
    if SelectTemplate(ID) then
    begin
      Blank := Default(TCheque);
      Blank.TemplateID := ID;
      LoadEntry(Blank);
      SetStatus(Format('已複製版型「%s」。',[ID]));
    end;
  except on E: Exception do MessageDlg(E.Message,mtError,[mbOK],0); end;
end;

procedure TWorkbench.LoadEntry(const Entry: TCheque);
var Field: TInputControl; Value: string; DayValue: TDateTime;
begin
  LoadingEntry := True;
  try
    CurrentEntry := Entry;
    if Entry.ID = 0 then EntryTitle.Caption := '新增支票'
    else EntryTitle.Caption := Format('編輯紀錄 #%d',[Entry.ID]);
    for Field in Inputs do
    begin
      case Field.Definition.Kind of
        ikChequeDate: Value := ISODate(Entry.ChequeDate);
        ikStubDate: Value := ISODate(Entry.StubDate);
        ikPayee: Value := Entry.Payee;
        ikStubPayee: Value := Entry.StubPayee;
        ikMemo: Value := Entry.Memo;
        ikAmount: if Entry.Amount > 0 then Value := IntToStr(Entry.Amount) else Value := '';
        ikWords: Value := Entry.AmountWords;
        ikText, ikDate: Value := ExtraValue(Entry,Field.Definition.Key);
      end;
      if Field.Control is TDateTimePicker then
      begin
        if not ReadDate(Value,DayValue) then DayValue := Date;
        TDateTimePicker(Field.Control).Date := DayValue;
      end
      else TEdit(Field.Control).Text := Value;
    end;
    if WholeCheck <> nil then WholeCheck.Checked := Entry.Whole;
    Dirty := False;
  finally
    LoadingEntry := False;
  end;
end;

function TWorkbench.BuildEntry: TCheque;
var Field: TInputControl; Value: string; DayValue: TDateTime;
begin
  Result := CurrentEntry;
  Result.Extra := Copy(CurrentEntry.Extra);
  for Field in Inputs do
  begin
    if Field.Control is TDateTimePicker then
    begin
      DayValue := TDateTimePicker(Field.Control).Date;
      Value := ISODate(DayValue);
    end
    else
    begin
      DayValue := 0;
      Value := Trim(TEdit(Field.Control).Text);
    end;
    case Field.Definition.Kind of
      ikChequeDate: Result.ChequeDate := DayValue;
      ikStubDate: Result.StubDate := DayValue;
      ikPayee: Result.Payee := Value;
      ikStubPayee: Result.StubPayee := Value;
      ikMemo: Result.Memo := Value;
      ikWords: Result.AmountWords := Value;
      ikText, ikDate: SetExtraValue(Result,Field.Definition.Key,Value);
      ikAmount:
        if not ReadAmount(Value,Result.Amount) then
        begin
          Field.Control.SetFocus;
          raise Exception.Create('金額須為 1 至 9,999,999,999 的整數，請輸入半形數字。');
        end;
    end;
  end;
  if WholeCheck <> nil then Result.Whole := WholeCheck.Checked;
  if (Result.AmountWords = '') and (Result.Amount > 0) then
    Result.AmountWords := AmountInWords(Result.Amount,Result.Whole);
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
      if Entry.TemplateID = '' then Item.SubItems.Add(DefaultTemplateName)
      else Item.SubItems.Add(Entry.TemplateID);
      Item.SubItems.Add(ISODate(Entry.ChequeDate));
      Item.SubItems.Add(Entry.Payee);
      if Entry.Amount > 0 then Item.SubItems.Add(IntToStr(Entry.Amount))
      else Item.SubItems.Add('');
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
  if (AmountEdit = nil) or (WordsEdit = nil) or (WholeCheck = nil) then Exit;
  if ReadAmount(AmountEdit.Text,Amount) then
    WordsEdit.Text := AmountInWords(Amount,WholeCheck.Checked)
  else WordsEdit.Clear;
end;

procedure TWorkbench.ConvertClick(Sender: TObject);
begin
  AmountChanged(Sender);
  if WordsEdit.Text = '' then SetStatus('請先輸入 1 元以上的整數。',True)
  else SetStatus('已更新中文金額。');
end;

procedure TWorkbench.NewClick(Sender: TObject);
var Entry: TCheque;
begin
  if not CanDiscard then Exit;
  Entry := Default(TCheque);
  Entry.TemplateID := SelectedTemplateID;
  LoadEntry(Entry);
  if (Length(Inputs) > 0) and Inputs[0].Control.CanFocus then Inputs[0].Control.SetFocus;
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
var CurrentID: string; SavedEntry: TCheque;
begin
  if not CanDiscard then Exit;
  CurrentID := SelectedTemplateID;
  SavedEntry := CurrentEntry;
  try
    if (CurrentID = '') and (TemplatePath = '') and FileExistsUTF8(CoopTemplate) then
      raise Exception.Create('請先修復合作金庫的自訂版型 cheque.lrf，再調整版型。');
    if not FileExistsUTF8(TemplatePath) and (CurrentID <> '') then
      raise Exception.Create('找不到目前的版型檔案，請重新匯入。');
    if CurrentID = '' then DesignCheque(CoopTemplate) else DesignCheque(TemplatePath);
    if SelectTemplate(CurrentID) then LoadEntry(SavedEntry);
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
var Entry: TCheque;
begin
  if Records.Selected = nil then
  begin
    SetStatus('請先選一筆紀錄。',True);
    Exit;
  end;
  if not CanDiscard then Exit;
  Entry := History[Records.Selected.Index];
  try
    if not SelectTemplate(Entry.TemplateID) then Exit;
    LoadEntry(Entry);
    SetStatus(Format('已載入紀錄 #%d',[Entry.ID]));
  except on E: Exception do MessageDlg(E.Message,mtError,[mbOK],0); end;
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
    AboutForm.Caption := '關於'+AppName;
    AboutForm.BorderStyle := bsDialog;
    AboutForm.Position := poOwnerFormCenter;
    AboutForm.Font.Assign(Font);
    AboutForm.ClientWidth := 435;
    AboutForm.ClientHeight := 174;
    Title := AddLabel(AboutForm,AppName,24,18,18);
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
