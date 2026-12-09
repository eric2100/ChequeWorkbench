unit ChequeReport;

{$mode objfpc}{$H+}{$codepage utf8}

interface

uses ChequeData, ChequePrinter;

type
  TInputKind = (ikChequeDate, ikPayee, ikAmount, ikWords, ikStubDate,
    ikStubPayee, ikMemo, ikText, ikDate);
  TReportInput = record
    Key, LabelText: string;
    Kind: TInputKind;
    OriginalFormat, RecordOnly: Boolean;
  end;
  TReportInputs = array of TReportInput;
  TPreviewField = record
    LabelText, Value: string;
  end;
  TPreviewFields = array of TPreviewField;
  TScanPlacement = record
    WidthMm, HeightMm, CenterMm, TopMm: Double;
  end;
  PScanPlacement = ^TScanPlacement;

function ReadReportInputs(const Template: string): TReportInputs;
procedure CopyChequeTemplate(const Source, Destination: string);
procedure PreviewCheque(const Template: string; const Entry: TCheque);
procedure PreparePrintPreview(const Template, ImageFile: string; const Entry: TCheque;
  out Width, Height: Integer; out Paper: TChequePaper; out PreviewFields: TPreviewFields);
function PrintCheque(const Template: string; const Entry: TCheque; OwnerWindow: PtrUInt;
  const PdfFile: string = ''; const PreferredPrinter: string = '';
  Options: PChequePrintOptions = nil): Boolean;
procedure DesignCheque(const Template: string; const ScanFile: string = ''; Placement: PScanPlacement = nil);
procedure VerifyReport(const Template, PreparedFile: string; const Entry: TCheque);

implementation

uses {$IFDEF WINDOWS}Windows, OSPrinters, WinUtilPrn,{$ENDIF}
  Classes, SysUtils, Math, Graphics, Printers, IntfGraphics, LazFileUtils, LR_Prntr,
  Controls, Forms, StdCtrls, ExtCtrls,
  PrintersDlgs, LR_Class, LR_Desgn, LR_View, ReportDesignerZoom, ReportDesignerComponents;

type
  TChequeField = (StubDateField, StubPayeeField, StubAmountField, StubMemoField,
    ChequeDateField, PayeeField, WordsField, AmountField);
  TFieldPosition = record
    Name, LabelText: string;
    X, Y, W, H: Double;
    LegacyFontHeight: Integer;
  end;
  TFieldInjector = class(TComponent)
  public
    Entry: TCheque;
    procedure ReadMemo(Memo: TStringList; View: TfrView);
  end;
  TPreviewActions = class(TComponent)
  public
    Fields: TReportInputs;
    Entry: TCheque;
    procedure AddControls(var Preview: TfrPreviewForm);
    procedure ShowText(Sender: TObject);
  end;
  TScanGuide = class(TfrPictureView)
  private
    FPaperWidth, FPaperHeight: Integer;
    FPaperLabel: string;
    FShowScan: Boolean;
  public
    constructor Create(Page: TfrPage; Scan: TGraphic; const Paper: TChequePaper; Placement: PScanPlacement); reintroduce;
    procedure SetScanVisible(Shown: Boolean);
    procedure Draw(ACanvas: TCanvas); override;
    function PointInView(AX, AY: Integer): Boolean; override;
    function FindAlignSide(const Vert: Boolean; const Value: Integer; out Found: Integer): Boolean; override;
  end;

const
  // The current gmoney.fr3 uses A4 and stores the field bounds at 96 DPI.
  OriginalFormatTag = 'Checkbook.TCB.FastReportLayout';
  FixedFormatTag = 'Checkbook.TCB.FixedFastReportLayout';
  OldFormatTag = 'ChequeWorkbench.TCB.DebugLayout';
  Fields: array[TChequeField] of TFieldPosition = (
    (Name:'C_DATE1'; LabelText:'存根日期'; X:462.32313; Y:62.14966; W:22.67718; H:105.82684; LegacyFontHeight:13),
    (Name:'C_PEOPLE'; LabelText:'存根抬頭'; X:421.96877; Y:62.14966; W:26.45671; H:124.72449; LegacyFontHeight:13),
    (Name:'C_MONEY'; LabelText:'存根金額'; X:351.49629; Y:62.92919; W:26.45671; H:102.04731; LegacyFontHeight:13),
    (Name:'C_MEMO'; LabelText:'存根備註'; X:279.68522; Y:63.03154; W:26.45671; H:143.62214; LegacyFontHeight:16),
    (Name:'L_DATE'; LabelText:'支票日期'; X:486.00031; Y:601.06339; W:26.45671; H:170.07885; LegacyFontHeight:16),
    (Name:'L_PEOPLE'; LabelText:'支票抬頭'; X:467.10266; Y:360.73253; W:26.45671; H:419.52783; LegacyFontHeight:21),
    (Name:'L_CMONEY_C'; LabelText:'中文金額'; X:432.30736; Y:360.73253; W:26.45671; H:434.64595; LegacyFontHeight:21),
    (Name:'L_CMONEY_E'; LabelText:'數字金額'; X:397.29159; Y:360.73253; W:26.45671; H:309.92146; LegacyFontHeight:21));
  FastReportFontHeight = 16;
  RasterScale = 4;
  FastReportA4Width = 210 / 25.4 * 96;
  FastReportA4Height = 297 / 25.4 * 96;
  FastReportPageWidth = Round(2100 * 93 / (1.022 * 254));
  FastReportPageHeight = Round(2970 * 93 / (1.015 * 254));
  CoopPaperWidth10 = 890;
  CoopPaperHeight10 = 2300;
  CoopOffsetMM = 8;
  InputKinds: array[TChequeField] of TInputKind =
    (ikStubDate,ikStubPayee,ikAmount,ikMemo,ikChequeDate,ikPayee,ikWords,ikAmount);
  CommonKeys: array[ikChequeDate..ikMemo] of string =
    ('DATE','PAYEE','AMOUNT','WORDS','STUB_DATE','STUB_PAYEE','MEMO');
  CommonLabels: array[ikChequeDate..ikMemo] of string =
    ('支票日期','支票抬頭','金額（新臺幣元）','中文金額','存根日期','存根抬頭','存根備註');

function DesignerFieldName(View: TfrView): string;
var Legacy: TChequeField;
begin
  for Legacy := Low(Legacy) to High(Legacy) do
    if SameText(View.Name,Fields[Legacy].Name) then Exit(Fields[Legacy].LabelText);
  if (View is TfrMemoView) and SameText(Copy(View.Name,1,6),'INPUT_') and (View.Memo.Count > 0) then
    Exit(Trim(View.Memo[0]));
  Result := View.Name;
end;

function UsesFastReportFormat(const Tag: string): Boolean;
begin
  Result := (Tag = OriginalFormatTag) or (Tag = FixedFormatTag);
end;

function ReadInput(View: TfrView; out Field: TReportInput): Boolean;
var Legacy: TChequeField; Kind: TInputKind; Key: string; Ch: Char; Suffix: Integer;
begin
  Field := Default(TReportInput);
  for Legacy := Low(Legacy) to High(Legacy) do
    if SameText(View.Name,Fields[Legacy].Name) then
    begin
      if not ((View is TfrPictureView) or (View is TfrMemoView)) then
        raise Exception.CreateFmt('版型欄位 %s 必須是文字或圖片物件。',[View.Name]);
      Field.Kind := InputKinds[Legacy];
      Field.Key := CommonKeys[Field.Kind];
      Field.LabelText := CommonLabels[Field.Kind];
      Field.OriginalFormat := UsesFastReportFormat(View.Tag) or (View.Tag = OldFormatTag);
      Exit(True);
    end;
  if not SameText(Copy(View.Name,1,6),'INPUT_') then Exit(False);
  if not (View is TfrMemoView) then
    raise Exception.CreateFmt('版型欄位 %s 必須是 LazReport 的文字物件。',[View.Name]);
  Key := UpperCase(Copy(View.Name,7,MaxInt));
  if (Key = '') or (Length(Key) > 48) then
    raise Exception.CreateFmt('版型欄位名稱無效：%s。',[View.Name]);
  for Ch in Key do
    if not (Ch in ['A'..'Z','0'..'9','_']) then
      raise Exception.CreateFmt('版型欄位名稱無效：%s。',[View.Name]);
  Suffix := Pos('__',Key);
  if Suffix > 0 then SetLength(Key,Suffix-1);
  if Key = '' then raise Exception.CreateFmt('版型欄位名稱無效：%s。',[View.Name]);
  Field.Key := Key;
  Field.Kind := ikText;
  if Copy(Key,1,5) = 'DATE_' then Field.Kind := ikDate;
  for Kind := ikChequeDate to ikMemo do
    if CommonKeys[Kind] = Key then
    begin
      Field.Kind := Kind;
      Field.LabelText := CommonLabels[Kind];
      Break;
    end;
  if (View.Memo.Count > 0) and (Trim(View.Memo[0]) <> '') then
    Field.LabelText := Trim(View.Memo[0]);
  if Field.LabelText = '' then Field.LabelText := StringReplace(Key,'_',' ',[rfReplaceAll]);
  Result := True;
end;

function CollectInputs(Report: TfrReport): TReportInputs;
var I, J: Integer; Field: TReportInput; View: TfrView; HasMemo, OriginalFormat: Boolean;
begin
  Result := nil;
  OriginalFormat := False;
  HasMemo := False;
  if Report.Pages.Count <> 1 then
    raise Exception.Create('套印版型只能有一頁。');
  for I := 0 to Report.Pages[0].Objects.Count-1 do
  begin
    View := TfrView(Report.Pages[0].Objects[I]);
    if not View.Visible or not ReadInput(View,Field) then Continue;
    OriginalFormat := OriginalFormat or Field.OriginalFormat;
    HasMemo := HasMemo or (Field.Kind = ikMemo);
    J := 0;
    while (J < Length(Result)) and (Result[J].Key <> Field.Key) do Inc(J);
    if J < Length(Result) then Continue;
    SetLength(Result,J+1);
    Result[J] := Field;
  end;
  if Length(Result) = 0 then
    raise Exception.Create('版型沒有可填寫的欄位。請在設計器加入名稱以 INPUT_ 開頭的文字物件。');
  if OriginalFormat and not HasMemo then
  begin
    // Copies of the older layout can still store a memo without a print object.
    Field := Default(TReportInput);
    Field.Kind := ikMemo;
    Field.RecordOnly := True;
    Field.Key := CommonKeys[ikMemo];
    Field.LabelText := '存根備註（只存紀錄）';
    SetLength(Result,Length(Result)+1);
    Result[High(Result)] := Field;
  end;
end;

procedure DrawTextField(View: TfrPictureView; Page: TfrPage; const Caption: string);
var
  Bitmap: TBitmap;
  Source, Rotated: TLazIntfImage;
  PNG: TPortableNetworkGraphic;
  X, Y, PadX, PadY, FontHeight, FormatWidth, FormatHeight: Integer;
  Field: TChequeField;
begin
  if (View.Width < 1) or (View.Height < 1) or
     (View.Width > 1200) or (View.Height > 1200) then
    raise Exception.CreateFmt('報表欄位 %s 的尺寸不正確。',[View.Name]);
  Bitmap := TBitmap.Create;
  Source := nil;
  Rotated := nil;
  PNG := TPortableNetworkGraphic.Create;
  try
    Bitmap.SetSize(Round(View.Height*RasterScale), Round(View.Width*RasterScale));
    Bitmap.Canvas.Brush.Color := clWhite;
    Bitmap.Canvas.FillRect(0,0,Bitmap.Width,Bitmap.Height);
    {$IFDEF LINUX}
    Bitmap.Canvas.Font.Name := 'Noto Sans CJK TC';
    {$ELSE}
    Bitmap.Canvas.Font.Name := 'Microsoft JhengHei';
    {$ENDIF}
    FontHeight := 16*RasterScale;
    PadX := 2*RasterScale;
    PadY := 0;
    if UsesFastReportFormat(View.Tag) or (View.Tag = OldFormatTag) then
    begin
      {$IFNDEF LINUX}
      Bitmap.Canvas.Font.Name := 'Arial';
      {$ENDIF}
      if UsesFastReportFormat(View.Tag) then
      begin
        FormatWidth := Page.PrnInfo.PgW;
        FormatHeight := Page.PrnInfo.PgH;
        if View.Tag = FixedFormatTag then
        begin
          // Keep the approved A4 font and padding after cropping to the real sheet.
          FormatWidth := FastReportPageWidth;
          FormatHeight := FastReportPageHeight;
        end;
        FontHeight := Round(FastReportFontHeight * RasterScale * FormatWidth / FastReportA4Width);
        PadX := Round(2 * RasterScale * FormatHeight / FastReportA4Height);
        PadY := Round(RasterScale * FormatWidth / FastReportA4Width);
      end
      else
      begin
        for Field := Low(Field) to High(Field) do
          if SameText(View.Name,Fields[Field].Name) then
          begin
            FontHeight := Round(Fields[Field].LegacyFontHeight*RasterScale*72/96);
            Break;
          end;
        PadX := Round(2*RasterScale*72/96);
        PadY := Round(RasterScale*72/96);
      end;
    end;
    Bitmap.Canvas.Font.Height := -FontHeight;
    Bitmap.Canvas.Font.Color := clBlack;
    if Bitmap.Canvas.TextWidth(Caption) > Bitmap.Width-2*PadX then
      raise Exception.CreateFmt('「%s」超過套印欄位寬度，請縮短內容或調整版型。',[Caption]);
    Bitmap.Canvas.TextOut(PadX,PadY,Caption);
    Source := Bitmap.CreateIntfImage;
    Rotated := TLazIntfImage.Create(0,0);
    Rotated.DataDescription := Source.DataDescription;
    Rotated.SetSize(Source.Height,Source.Width);
    for Y := 0 to Source.Height-1 do
      for X := 0 to Source.Width-1 do
        Rotated.Colors[Source.Height-1-Y,X] := Source.Colors[X,Y];
    PNG.LoadFromIntfImage(Rotated);
    View.Picture.Assign(PNG);
  finally
    PNG.Free;
    Rotated.Free;
    Source.Free;
    Bitmap.Free;
  end;
end;

procedure LoadLayout(Report: TfrReport; const Template: string; DesignMode: Boolean);
var
  Page: TfrPage;
  Field: TChequeField;
  View: TfrPictureView;
  OffsetX, OffsetY: Integer;
  ScaleX, ScaleY: Double;
begin
  if Template <> '' then
  begin
    if not FileExistsUTF8(Template) then
      raise Exception.Create('找不到這個銀行版型。請重新匯入。');
    Report.LoadFromFile(Template);
    Exit;
  end;
  Page := Report.Pages.Add;
  Page.ChangePaper(256,Round(CoopPaperWidth10*72/254),Round(CoopPaperHeight10*72/254),poPortrait);
  Report.KeyWords := SysUtils.Format('CheckbookPaperSize=%dx%d',[CoopPaperWidth10,CoopPaperHeight10]);
  // Draw from the physical sheet origin, including on printers with hardware margins.
  Page.UseMargins := True;
  ScaleX := FastReportPageWidth / FastReportA4Width;
  ScaleY := FastReportPageHeight / FastReportA4Height;
  // The original A4 layout cropped symmetrically around the centred feed path.
  OffsetX := Round((2100-CoopPaperWidth10) * Round(CoopPaperWidth10*93/(1.022*254)) / (2*CoopPaperWidth10));
  // The cheque is fed in portrait, so right on the readable cheque is down the page.
  OffsetY := Round(CoopOffsetMM * FastReportPageHeight / 297);
  for Field := Low(Field) to High(Field) do
  begin
    View := TfrPictureView.Create(Page);
    with Fields[Field] do
    begin
      View.Name := Name;
      View.Tag := FixedFormatTag;
      View.SetBounds(Round(X*ScaleX)-OffsetX,Round(Y*ScaleY)+OffsetY,Round((X+W)*ScaleX)-Round(X*ScaleX),
        Round((Y+H)*ScaleY)-Round(Y*ScaleY));
      if DesignMode then DrawTextField(View,Page,LabelText);
    end;
  end;
end;

function ReadReportInputs(const Template: string): TReportInputs;
var Report: TfrReport;
begin
  Report := TfrReport.Create(nil);
  try
    LoadLayout(Report,Template,False);
    Result := CollectInputs(Report);
  finally Report.Free; end;
end;

procedure CopyChequeTemplate(const Source, Destination: string);
var Report: TfrReport;
begin
  Report := TfrReport.Create(nil);
  try
    LoadLayout(Report,Source,True);
    CollectInputs(Report);
    Report.SaveToFile(Destination);
  finally Report.Free; end;
end;

function InputText(const Field: TReportInput; const Entry: TCheque; Legacy: Boolean;
  OriginalFormat: Boolean = False): string;
var DateValue: TDateTime; Y, M, D: Word; NumberFormat: TFormatSettings;
begin
  if OriginalFormat and (Field.Kind in [ikStubDate,ikChequeDate]) then
  begin
    if Field.Kind = ikStubDate then DateValue := Entry.StubDate
    else DateValue := Entry.ChequeDate;
    if DateValue = 0 then Exit('');
    DecodeDate(DateValue,Y,M,D);
    if Field.Kind = ikStubDate then Exit(Format('%.3d/%d/%d',[Y-1911,M,D]));
    Exit(Format('%.3d    %.2d    %d',[Y-1911,M,D]));
  end;
  case Field.Kind of
    ikStubDate: Result := PrintDate(Entry.StubDate,False);
    ikStubPayee: Result := Entry.StubPayee;
    ikAmount:
      begin
        if OriginalFormat then
        begin
          NumberFormat := DefaultFormatSettings;
          NumberFormat.ThousandSeparator := ',';
          NumberFormat.DecimalSeparator := '.';
          Result := FormatFloat('#,##0',Entry.Amount,NumberFormat);
        end
        else Result := IntToStr(Entry.Amount);
        if Legacy then Result := Result+'.-';
      end;
    ikMemo: Result := Entry.Memo;
    ikChequeDate: Result := PrintDate(Entry.ChequeDate,Legacy);
    ikPayee: Result := Entry.Payee;
    ikWords: Result := Entry.AmountWords;
    ikText, ikDate: Result := ExtraValue(Entry,Field.Key);
  end;
end;

procedure TFieldInjector.ReadMemo(Memo: TStringList; View: TfrView);
var Field: TReportInput;
begin
  if (View is TfrMemoView) and ReadInput(View,Field) then
    Memo.Text := InputText(Field,Entry,not SameText(Copy(View.Name,1,6),'INPUT_'),
      Field.OriginalFormat);
end;

function PrepareLoadedCheque(Report: TfrReport; const Entry: TCheque): TReportInputs;
var I: Integer; Field: TReportInput; View: TfrView; Injector: TFieldInjector;
begin
  Result := CollectInputs(Report);
  for I := 0 to Report.Pages[0].Objects.Count-1 do
  begin
    View := TfrView(Report.Pages[0].Objects[I]);
    if not View.Visible or not ReadInput(View,Field) then Continue;
    if View is TfrPictureView then
      DrawTextField(TfrPictureView(View),Report.Pages[0],InputText(Field,Entry,True,Field.OriginalFormat))
    else
      View.Memo.Clear;
  end;
  Injector := TFieldInjector.Create(Report);
  Injector.Entry := Entry;
  Report.OnEnterRect := @Injector.ReadMemo;
  Report.ShowProgress := False;
  if not Report.PrepareReport or (Report.EMFPages.Count <> 1) then
    raise Exception.Create('無法產生單頁支票預覽。請檢查版型設定。');
end;

function PrepareCheque(Report: TfrReport; const Template: string; const Entry: TCheque): TReportInputs;
begin
  LoadLayout(Report,Template,False);
  Result := PrepareLoadedCheque(Report,Entry);
end;

procedure TPreviewActions.ShowText(Sender: TObject);
const FieldSeparator: string = '：';
var Dialog: TForm; Memo: TMemo; CloseButton: TButton; Field: TReportInput;
begin
  Dialog := TForm.CreateNew(nil);
  try
    Dialog.Caption := '套印內容';
    Dialog.Position := poOwnerFormCenter;
    Dialog.ClientWidth := 520;
    Dialog.ClientHeight := 350;
    Memo := TMemo.Create(Dialog);
    Memo.Parent := Dialog;
    Memo.Align := alClient;
    Memo.ReadOnly := True;
    Memo.ScrollBars := ssAutoVertical;
    Memo.AccessibleName := '套印欄位與內容';
    for Field in Fields do
      if not Field.RecordOnly then
        Memo.Lines.Add(Field.LabelText+FieldSeparator+InputText(Field,Entry,Field.OriginalFormat,Field.OriginalFormat));
    CloseButton := TButton.Create(Dialog);
    CloseButton.Parent := Dialog;
    CloseButton.Align := alBottom;
    CloseButton.Caption := '關閉';
    CloseButton.ModalResult := mrCancel;
    CloseButton.Cancel := True;
    Dialog.ActiveControl := Memo;
    Dialog.ShowModal;
  finally Dialog.Free; end;
end;

procedure TPreviewActions.AddControls(var Preview: TfrPreviewForm);
var Bar: TPanel; TextButton, PrintButton, CloseButton: TButton;
begin
  Bar := TPanel.Create(Preview);
  Bar.Parent := Preview;
  Bar.Align := alTop;
  Bar.Top := Preview.PanTop.BoundsRect.Bottom;
  Bar.Height := Preview.Scale96ToForm(45);
  Bar.BevelOuter := bvNone;
  Bar.BorderWidth := Preview.Scale96ToForm(4);
  PrintButton := TButton.Create(Bar);
  PrintButton.Parent := Bar;
  PrintButton.Align := alLeft;
  PrintButton.Width := Preview.Scale96ToForm(205);
  PrintButton.Caption := '選擇印表機並列印(&P)…';
  PrintButton.AccessibleName := '選擇印表機並列印';
  PrintButton.Enabled := Printer.Printers.Count > 0;
  PrintButton.OnClick := @Preview.PrintBtnClick;
  TextButton := TButton.Create(Bar);
  TextButton.Parent := Bar;
  TextButton.Left := PrintButton.BoundsRect.Right;
  TextButton.Align := alLeft;
  TextButton.Width := Preview.Scale96ToForm(150);
  TextButton.Caption := '查看套印內容(&T)';
  TextButton.AccessibleName := '查看套印內容';
  TextButton.OnClick := @ShowText;
  CloseButton := TButton.Create(Bar);
  CloseButton.Parent := Bar;
  CloseButton.Left := TextButton.BoundsRect.Right;
  CloseButton.Align := alLeft;
  CloseButton.Width := Preview.Scale96ToForm(110);
  CloseButton.Caption := '關閉預覽';
  CloseButton.AccessibleName := '關閉預覽';
  CloseButton.Cancel := True;
  CloseButton.OnClick := @Preview.ExitBtnClick;
end;

procedure PreviewCheque(const Template: string; const Entry: TCheque);
var Report: TfrReport; Actions: TPreviewActions;
begin
  Report := TfrReport.Create(nil);
  try
    Actions := TPreviewActions.Create(Report);
    Actions.Fields := PrepareCheque(Report,Template,Entry);
    Report.ModifyPrepared := False;
    Report.PreviewButtons := [pbZoom,pbPrint,pbExit];
    Actions.Entry := Entry;
    Report.OnBeforePreview := @Actions.AddControls;
    Report.ShowPreparedReport;
  finally
    Report.Free;
  end;
end;

procedure PreparePrintPreview(const Template, ImageFile: string; const Entry: TCheque;
  out Width, Height: Integer; out Paper: TChequePaper; out PreviewFields: TPreviewFields);
var Report: TfrReport; Fields: TReportInputs; Field: TReportInput;
    Bitmap: TBitmap; Image: TPortableNetworkGraphic; Index: Integer;
    Page: PfrPageInfo; Info: TfrPrnInfo; Area: TRect; MatchingPaper: Boolean;
begin
  Report := TfrReport.Create(nil);
  Bitmap := TBitmap.Create;
  Image := TPortableNetworkGraphic.Create;
  try
    LoadLayout(Report,Template,False);
    Fields := PrepareLoadedCheque(Report,Entry);
    Paper := ReportPaper(Report.Pages[0],Template,Report.KeyWords);
    Page := Report.EMFPages[0];
    Info := Page^.PrnInfo;
    MatchingPaper := (Info.PPgw > 0) and (Info.PPgh > 0) and (Info.ResX > 0) and (Info.ResY > 0)
      and (Abs(Info.PPgw * 254 / Info.ResX - Paper.Width10) <= 5)
      and (Abs(Info.PPgh * 254 / Info.ResY - Paper.Height10) <= 5);
    if not MatchingPaper then
    begin
      Width := Round(Paper.Width10 * 72 / 254);
      Height := Round(Paper.Height10 * 72 / 254);
      Page^.PrnInfo.Pgw := Round(Paper.Width10 * 93 / (1.022 * 254));
      Page^.PrnInfo.Pgh := Round(Paper.Height10 * 93 / (1.015 * 254));
    end
    else
    begin
      Width := Round(Info.PPgw * 72 / Info.ResX);
      Height := Round(Info.PPgh * 72 / Info.ResY);
    end;
    if (Width < 1) or (Height < 1) or (Width > 2000) or (Height > 2000) then
      raise Exception.Create('紙張尺寸超出預覽可顯示的範圍。');
    Bitmap.SetSize(Width*3,Height*3);
    Bitmap.Canvas.Brush.Color := clWhite;
    Bitmap.Canvas.FillRect(0,0,Bitmap.Width,Bitmap.Height);
    Area := Rect(0,0,Bitmap.Width,Bitmap.Height);
    if not Page^.pgMargins and MatchingPaper then
    begin
      // Match the default printer's printable-area origin on the full sheet.
      Area := Rect(Round(Bitmap.Width * Info.POfx / Info.PPgw),
        Round(Bitmap.Height * Info.POfy / Info.PPgh),
        Round(Bitmap.Width * (Info.POfx + Info.PPw) / Info.PPgw),
        Round(Bitmap.Height * (Info.POfy + Info.PPh) / Info.PPgh));
    end;
    Page^.Visible := True;
    Report.EMFPages.Draw(0,Bitmap.Canvas,Area);
    Image.Assign(Bitmap);
    Image.SaveToFile(ImageFile);
    PreviewFields := nil;
    for Field in Fields do
      if not Field.RecordOnly then
      begin
        Index := Length(PreviewFields);
        SetLength(PreviewFields,Index+1);
        PreviewFields[Index].LabelText := Field.LabelText;
        PreviewFields[Index].Value := InputText(Field,Entry,Field.OriginalFormat,Field.OriginalFormat);
      end;
  finally
    Image.Free;
    Bitmap.Free;
    Report.Free;
  end;
end;

{$IFDEF WINDOWS}
function PrinterNamesHandle(Device: TPrinterDevice): HGLOBAL;
const Driver: UnicodeString = 'WINSPOOL';
var Names: PDevNames; Name, Port: UnicodeString; Data: PWideChar;
begin
  Name := UTF8Decode(Device.Name);
  Port := UTF8Decode(Device.Port);
  Result := GlobalAlloc(GHND,SizeOf(TDevNames) +
    (Length(Driver)+Length(Name)+Length(Port)+3)*SizeOf(WideChar));
  Names := PDevNames(GlobalLock(Result));
  if Names = nil then
  begin
    if Result <> 0 then GlobalFree(Result);
    RaiseLastOSError;
  end;
  try
    Data := PWideChar(Names);
    Names^.wDriverOffset := SizeOf(TDevNames) div SizeOf(WideChar);
    Names^.wDeviceOffset := Names^.wDriverOffset + Length(Driver)+1;
    Names^.wOutputOffset := Names^.wDeviceOffset + Length(Name)+1;
    Move(PWideChar(Driver)^,Data[Names^.wDriverOffset],Length(Driver)*SizeOf(WideChar));
    Move(PWideChar(Name)^,Data[Names^.wDeviceOffset],Length(Name)*SizeOf(WideChar));
    if Port <> '' then
      Move(PWideChar(Port)^,Data[Names^.wOutputOffset],Length(Port)*SizeOf(WideChar));
  finally GlobalUnlock(Result); end;
end;

function SelectWindowsPrinter(OwnerWindow: PtrUInt; out Copies: Integer): Boolean;
var Dialog: tagPD; Device: TPrinterDevice; Names: PDevNames;
    Mode: PDeviceModeW; Selected: string; Error: DWORD; Index: Integer;
begin
  FillChar(Dialog,SizeOf(Dialog),0);
  Dialog.lStructSize := SizeOf(Dialog);
  Dialog.hwndOwner := OwnerWindow;
  Dialog.Flags := PD_RETURNDC or PD_HIDEPRINTTOFILE or PD_NOSELECTION or PD_NOPAGENUMS;
  Dialog.nMinPage := 1;
  Dialog.nMaxPage := 1;
  Dialog.nFromPage := 1;
  Dialog.nToPage := 1;
  Dialog.nCopies := 1;
  Device := TPrinterDevice(Printer.Printers.Objects[Printer.PrinterIndex]);
  // DEVMODE truncates long queue names, including redirected printers. Pass DEVNAMES too.
  Dialog.hDevNames := PrinterNamesHandle(Device);
  try
    if Device.DevModeW <> nil then
    begin
      Dialog.hDevMode := GlobalAlloc(GHND,Device.DevModeSize);
      Mode := PDeviceModeW(GlobalLock(Dialog.hDevMode));
      if Mode = nil then RaiseLastOSError;
      try
        Move(Device.DevModeW^,Mode^,Device.DevModeSize);
        Mode^.dmCopies := 1;
      finally GlobalUnlock(Dialog.hDevMode); end;
    end;
    Result := WinUtilPrn.PrintDlgW(@Dialog);
    if not Result then
    begin
      Error := WinUtilPrn.CommDlgExtendedError;
      if Error <> 0 then
        raise Exception.CreateFmt('無法開啟 Windows 列印對話框（錯誤 %x）。',[Error]);
      Exit;
    end;
    Names := PDevNames(GlobalLock(Dialog.hDevNames));
    if Names = nil then RaiseLastOSError;
    try
      Selected := UTF8Encode(UnicodeString(PWideChar(Names)+Names^.wDeviceOffset));
    finally GlobalUnlock(Dialog.hDevNames); end;
    Index := Printer.Printers.IndexOf(Selected);
    if Index < 0 then raise Exception.Create('目前選用的印表機已不在清單中。請重新選擇。');
    Printer.PrinterIndex := Index;
    Device := TPrinterDevice(Printer.Printers.Objects[Printer.PrinterIndex]);
    Copies := Dialog.nCopies;
    if Dialog.hDevMode <> 0 then
    begin
      Mode := PDeviceModeW(GlobalLock(Dialog.hDevMode));
      if Mode = nil then RaiseLastOSError;
      try
        if (Device.DevModeW <> nil) and (Device.DevModeSize = Mode^.dmSize+Mode^.dmDriverExtra) then
          Move(Mode^,Device.DevModeW^,Device.DevModeSize);
        if Copies <= 1 then Copies := Mode^.dmCopies;
      finally GlobalUnlock(Dialog.hDevMode); end;
    end;
    if Copies < 1 then Copies := 1;
    Printer.Copies := Copies;
    TWinPrinter(Printer).Handle := Dialog.hDC;
    Dialog.hDC := 0;
  finally
    if Dialog.hDevNames <> 0 then GlobalFree(Dialog.hDevNames);
    if Dialog.hDevMode <> 0 then GlobalFree(Dialog.hDevMode);
    if Dialog.hDC <> 0 then WinUtilPrn.DeleteDC(Dialog.hDC);
  end;
end;
{$ENDIF}

procedure FitReportOnOutputPaper(Report: TfrReport; const Entry: TCheque;
  const LayoutPaper, Paper: TChequePaper; const Info: TfrPrnInfo; const Area: TRect);
var
  Page: PfrPageInfo;
  View: TfrView;
  Field: TReportInput;
  Index, OffsetX: Integer;
  ScaleX, ScaleY: Double;
  Printable, FieldRect: TRect;
  OutsideField: string;
  HasPrintableField, PaperChanged: Boolean;
begin
  PaperChanged := (LayoutPaper.Width10 <> Paper.Width10) or (LayoutPaper.Height10 <> Paper.Height10);
  HasPrintableField := False;
  OutsideField := '';

  // A narrow sheet fed at the centre uses the middle strip of the A4 layout.
  OffsetX := 0;
  if (LayoutPaper.Code in [9,10]) and (Paper.Width10 < LayoutPaper.Width10) then
    OffsetX := Round((LayoutPaper.Width10 - Paper.Width10) * Info.PgW / (2.0 * Paper.Width10));

  Page := Report.EMFPages[0];
  if Page^.Page = nil then Report.EMFPages.ObjectsToPage(0);
  ScaleX := (Area.Right - Area.Left) / Info.PgW;
  ScaleY := (Area.Bottom - Area.Top) / Info.PgH;
  Printable := Rect(0,0,Info.PPw,Info.PPh);
  for Index := 0 to Page^.Page.Objects.Count-1 do
  begin
    View := TfrView(Page^.Page.Objects[Index]);
    if not View.Visible or not ReadInput(View,Field) or
      (Trim(InputText(Field,Entry,not SameText(Copy(View.Name,1,6),'INPUT_'),Field.OriginalFormat)) = '') then
        Continue;
    FieldRect := Rect(Area.Left + Round((View.x - OffsetX) * ScaleX),
      Area.Top + Round(View.y * ScaleY),
      Area.Left + Round((View.x + View.dx - OffsetX) * ScaleX),
      Area.Top + Round((View.y + View.dy) * ScaleY));
    if (FieldRect.Right > Printable.Left) and (FieldRect.Left < Printable.Right) and
      (FieldRect.Bottom > Printable.Top) and (FieldRect.Top < Printable.Bottom) then
      HasPrintableField := True
    else if OutsideField = '' then OutsideField := Field.LabelText;
  end;
  if OutsideField <> '' then
  begin
    if not HasPrintableField then
      raise Exception.Create('已填的支票欄位都在紙張可印的範圍外。請檢查紙張尺寸或調整版型。');
    if PaperChanged then
      raise Exception.CreateFmt('「%s」超出這張紙可印的範圍。請改選合適的紙張，或調整版型位置。',[OutsideField]);
  end;

  if OffsetX <> 0 then
    for Index := 0 to Page^.Page.Objects.Count-1 do
      Dec(TfrView(Page^.Page.Objects[Index]).x,OffsetX);
end;

procedure PrintConfiguredReport(Report: TfrReport; Copies: Integer; const Entry: TCheque;
  const LayoutPaper, Paper: TChequePaper; const Options: TChequePrintOptions);
var Info: TfrPrnInfo; Page: PfrPageInfo; Area: TRect; CopyIndex: Integer;
begin
  ConfigureChequePrinter(Paper,Options);
  Info := Default(TfrPrnInfo);
  Prn.FillPrnInfo(Info);
  CheckPhysicalPaper(Paper,Info);
  Page := Report.EMFPages[0];
  Page^.PrnInfo := Info;
  Page^.Visible := True;
  if Page^.pgMargins then
    Area := Rect(-Info.POfx,-Info.POfy,Info.PPgw-Info.POfx,Info.PPgh-Info.POfy)
  else
    Area := Rect(0,0,Info.PPw,Info.PPh);
  FitReportOnOutputPaper(Report,Entry,LayoutPaper,Paper,Info,Area);
  // LazReport's PrintPreparedReport reapplies its saved printer settings before drawing.
  Printer.Title := '印支票';
  try
    Printer.BeginDoc;
    for CopyIndex := 1 to Copies do
    begin
      if CopyIndex > 1 then Printer.NewPage;
      Report.EMFPages.Draw(0,Printer.Canvas,Area);
    end;
    Printer.EndDoc;
  except
    if Printer.Printing then Printer.Abort;
    raise;
  end;
end;

function PrintCheque(const Template: string; const Entry: TCheque; OwnerWindow: PtrUInt;
  const PdfFile, PreferredPrinter: string; Options: PChequePrintOptions): Boolean;
var Report: TfrReport; Copies, InitialPrinter, SelectedIndex: Integer;
    Paper: TChequePaper; {$IFDEF WINDOWS}DialogPaper: TChequePaper;{$ENDIF} DefaultOptions: TChequePrintOptions;
    {$IFNDEF WINDOWS}Dialog: TPrintDialog;{$ENDIF}
begin
  Result := False;
  if Printer.Printers.Count = 0 then
    raise Exception.Create('這台電腦還沒有可用的印表機。');
  Report := TfrReport.Create(nil);
  try
    if Options = nil then
    begin
      DefaultOptions := Default(TChequePrintOptions);
      Options := @DefaultOptions;
    end;
    if Options^.Direct and (PreferredPrinter = '') and (PdfFile = '') then
      raise Exception.Create('請先選擇要直接列印的印表機。');
    if Template <> '' then
    begin
      // Loading a saved layout can select the printer stored in the template.
      InitialPrinter := Printer.PrinterIndex;
      LoadLayout(Report,Template,False);
      if Report.Pages.Count = 1 then Paper := ReportPaper(Report.Pages[0],Template);
      if Printer.PrinterIndex <> InitialPrinter then Printer.PrinterIndex := InitialPrinter;
    end;

    Copies := 1;
    if PdfFile = '' then
    begin
      if PreferredPrinter <> '' then
      begin
        SelectedIndex := Printer.Printers.IndexOf(PreferredPrinter);
        if SelectedIndex < 0 then raise Exception.Create('目前選用的印表機已不在清單中。請重新選擇。');
        if Printer.PrinterIndex <> SelectedIndex then Printer.PrinterIndex := SelectedIndex;
      end;
      if not Options^.Direct then
      begin
        {$IFDEF WINDOWS}
        if (Options^.Paper <> '') and ((Template = '') or (Report.Pages.Count = 1)) then
        begin
          if Template = '' then
          begin
            DialogPaper := Default(TChequePaper);
            DialogPaper.Orientation := poPortrait;
          end
          else DialogPaper := Paper;
          ConfigureChequePrinter(OutputPaper(DialogPaper,Options^.Paper),Options^);
        end;
        if not SelectWindowsPrinter(OwnerWindow,Copies) then Exit;
        {$ELSE}
        Dialog := TPrintDialog.Create(nil);
        try
          Dialog.MinPage := 1;
          Dialog.MaxPage := 1;
          Dialog.FromPage := 1;
          Dialog.ToPage := 1;
          Dialog.Copies := 1;
          {$IFDEF LINUX}Dialog.Title := '列印';{$ENDIF}
          if not Dialog.Execute then Exit;
          Copies := Dialog.Copies;
        finally Dialog.Free; end;
        {$ENDIF}
      end;
    end
    else
    begin
      SelectedIndex := Printer.Printers.IndexOf('Microsoft Print to PDF');
      if SelectedIndex < 0 then raise Exception.Create('找不到 Microsoft Print to PDF。');
      Printer.PrinterIndex := SelectedIndex;
    end;

    if ((Options^.Media <> '') or (Options^.Tray <> '') or (Options^.Paper <> ''))
      and (PdfFile = '') and (PreferredPrinter <> Printer.PrinterName) then
      raise Exception.Create('請先在預覽切換印表機，再選擇這台印表機的紙張設定。');
    Prn.Printer := Printer;
    if Template = '' then LoadLayout(Report,Template,False);
    PrepareLoadedCheque(Report,Entry);
    if PdfFile <> '' then Printer.FileName := PdfFile;
    try
      if Template = '' then Paper := ReportPaper(Report.Pages[0],Template,Report.KeyWords);
      PrintConfiguredReport(Report,Copies,Entry,Paper,OutputPaper(Paper,Options^.Paper),Options^);
      Result := True;
    finally
      if PdfFile <> '' then Printer.FileName := '';
    end;
  finally Report.Free; end;
end;

function FitScan(Page: TfrPage; const Paper: TChequePaper; ScanWidth, ScanHeight: Integer; Placement: PScanPlacement): TRect;
var Scale, ScaleX, ScaleY, PaperWidth, PaperHeight: Double; Width, Height: Integer;
begin
  if not Assigned(Placement) and (Page.pgSize <> 9) then
    raise Exception.Create('請先在版型設計器將紙張設為 A4，再載入掃描圖。');
  PaperWidth := Paper.Width10 / 10;
  PaperHeight := Paper.Height10 / 10;
  if (PaperWidth <= 0) or (PaperHeight <= 0) then
    raise Exception.Create('版型紙張尺寸無效。');
  ScaleX := Page.PrnInfo.PgW / PaperWidth;
  ScaleY := Page.PrnInfo.PgH / PaperHeight;
  if Assigned(Placement) then
  begin
    with Placement^ do
    begin
      if (WidthMm <= 0) or (HeightMm <= 0) or (CenterMm < 0) or (CenterMm > WidthMm) or (TopMm < 0) then
        raise Exception.Create('掃描圖的定位數值無效，請重新輸入票邊或支票尺寸。');
      if (WidthMm > PaperWidth + 0.01) or (TopMm + HeightMm > PaperHeight + 0.01) then
        raise Exception.Create('掃描圖超過版型紙張。請確認掃描圖方向和支票尺寸。');
      // Move the cheque center to the paper center while preserving its measured size and top offset.
      Exit(Bounds(Round((PaperWidth / 2 - CenterMm) * ScaleX),Round(TopMm * ScaleY),
        Max(1,Round(WidthMm * ScaleX)),Max(1,Round(HeightMm * ScaleY))));
    end;
  end;

  Scale := Min(PaperWidth / ScanWidth, PaperHeight / ScanHeight);
  Width := Max(1,Round(ScanWidth * Scale * ScaleX));
  Height := Max(1,Round(ScanHeight * Scale * ScaleY));
  Result := Bounds((Page.PrnInfo.PgW - Width) div 2,(Page.PrnInfo.PgH - Height) div 2,Width,Height);
end;

constructor TScanGuide.Create(Page: TfrPage; Scan: TGraphic; const Paper: TChequePaper; Placement: PScanPlacement);
var Area: TRect;
begin
  if not Assigned(Scan) or ((Scan is TPortableNetworkGraphic) and not Assigned(Placement)) then
    Area := Rect(0,0,Page.PrnInfo.PgW,Page.PrnInfo.PgH)
  else
    Area := FitScan(Page,Paper,Scan.Width,Scan.Height,Placement);
  inherited Create(nil);
  // LazReport skips child objects when saving, copying, or preparing a report.
  FDesignOptions := [doChildComponent,doUndoDisable];
  Name := 'ChequeScanGuide';
  Restrictions := [lrrDontModify,lrrDontMove,lrrDontSize,lrrDontDelete];
  Visible := False;
  Stretched := True;
  FShowScan := Assigned(Scan);
  KeepAspect := not (Scan is TPortableNetworkGraphic);
  if Paper.Code = 256 then
  begin
    FPaperWidth := Page.PrnInfo.PgW;
    FPaperHeight := Page.PrnInfo.PgH;
    FPaperLabel := SysUtils.Format('套印範圍 %g × %g mm',[Paper.Width10/10,Paper.Height10/10]);
  end;
  if Assigned(Scan) then Picture.Assign(Scan);
  SetBounds(Area.Left,Area.Top,Area.Right-Area.Left,Area.Bottom-Area.Top);
  Page.Objects.Insert(0,Self);
end;

procedure TScanGuide.SetScanVisible(Shown: Boolean);
begin
  FShowScan := Shown;
end;

procedure TScanGuide.Draw(ACanvas: TCanvas);
var Border: TRect;
begin
  if DocMode <> dmDesigning then Exit;
  if FShowScan and Assigned(Picture.Graphic) then inherited Draw(ACanvas);
  if FPaperLabel = '' then Exit;
  Border := Bounds(OffsX,OffsY,Round(FPaperWidth*ScaleX),Round(FPaperHeight*ScaleY));
  with ACanvas do
  begin
    Pen.Style := psDash;
    Pen.Width := 1;
    Pen.Color := clNavy;
    Brush.Style := bsClear;
    Rectangle(Border);
    Brush.Style := bsSolid;
    Brush.Color := clWhite;
    Font.Color := clNavy;
    Font.Size := 9;
    Font.Style := [];
    TextOut(Border.Left+4,Border.Top+4,FPaperLabel);
  end;
end;

function TScanGuide.PointInView(AX, AY: Integer): Boolean;
begin
  Result := False;
end;

function TScanGuide.FindAlignSide(const Vert: Boolean; const Value: Integer; out Found: Integer): Boolean;
begin
  Found := 0;
  Result := False;
end;

procedure DesignCheque(const Template, ScanFile: string; Placement: PScanPlacement);
var
  Report: TfrReport;
  Scan: TGraphic;
  Guide: TScanGuide;
  Paper: TChequePaper;
  WheelZoom: TReportDesignerZoom;
  Components: TReportDesignerComponents;
  I: Integer;
begin
  Report := TfrReport.Create(nil);
  Scan := nil;
  Guide := nil;
  WheelZoom := nil;
  Components := nil;
  try
    if ScanFile <> '' then
    begin
      if SameText(ExtractFileExt(ScanFile),'.png') then
        Scan := TPortableNetworkGraphic.Create
      else
        Scan := TJPEGImage.Create;
      try
        Scan.LoadFromFile(ScanFile);
        if (Scan.Width <= 0) or (Scan.Height <= 0) then raise Exception.Create('Empty JPEG');
      except
        raise Exception.Create('無法讀取支票底圖。請重新選擇 JPG 或 PNG 檔案。');
      end;
    end;
    if not FileExistsUTF8(Template) then
    begin
      LoadLayout(Report,'',True);
      Report.SaveToFile(Template);
    end;
    Report.LoadFromFile(Template);
    if Assigned(Scan) and (Report.Pages.Count <> 1) then
      raise Exception.Create('請選擇單頁版型。');
    if Report.Pages.Count = 1 then
    begin
      Paper := ReportPaper(Report.Pages[0],Template,Report.KeyWords);
      if Assigned(Scan) or (Paper.Code = 256) then
        Guide := TScanGuide.Create(Report.Pages[0],Scan,Paper,Placement);
    end;
    if not Assigned(frDesigner) and Assigned(ProcedureInitDesigner) then ProcedureInitDesigner();
    if frDesigner is TfrDesignerForm then
    begin
      WheelZoom := TReportDesignerZoom.Create(TfrDesignerForm(frDesigner));
      if Assigned(Scan) and Assigned(Guide) then
        Components := TReportDesignerComponents.Create(TfrDesignerForm(frDesigner),@DesignerFieldName,@Guide.SetScanVisible)
      else Components := TReportDesignerComponents.Create(TfrDesignerForm(frDesigner),@DesignerFieldName);
    end;
    Report.DesignReport;
  finally
    Components.Free;
    WheelZoom.Free;
    if Assigned(Guide) then
    begin
      for I := 0 to Report.Pages.Count-1 do Report.Pages[I].Objects.Remove(Guide);
      Guide.Free;
    end;
    Scan.Free;
    Report.Free;
  end;
end;

procedure VerifyReport(const Template, PreparedFile: string; const Entry: TCheque);
var Report: TfrReport; PdfPrinter: Integer;
begin
  PdfPrinter := Printer.Printers.IndexOf('Microsoft Print to PDF');
  if PdfPrinter >= 0 then Printer.PrinterIndex := PdfPrinter;
  Report := TfrReport.Create(nil);
  try
    PrepareCheque(Report,Template,Entry);
    Report.SavePreparedReport(PreparedFile);
    if PdfPrinter >= 0 then
    begin
      Printer.FileName := ChangeFileExt(PreparedFile,'.pdf');
      try Report.PrintPreparedReport('1',1);
      finally Printer.FileName := ''; end;
    end;
  finally
    Report.Free;
  end;
end;

end.
