unit ChequeReport;

{$mode objfpc}{$H+}{$codepage utf8}

interface

uses ChequeData;

procedure PreviewCheque(const Template: string; const Entry: TCheque);
procedure DesignCheque(const Template: string);
procedure VerifyReport(const Template, PreparedFile: string; const Entry: TCheque);

implementation

uses SysUtils, Graphics, Printers, IntfGraphics, LR_Class, LR_Desgn, LR_View;

type
  TChequeField = (StubDateField, StubPayeeField, StubAmountField, StubMemoField,
    ChequeDateField, PayeeField, WordsField, AmountField);
  TFieldPosition = record
    Name, LabelText: string;
    X, Y, W, H: Integer;
  end;

const
  // Source positions from gmoney.fr3, rounded to the nearest FastReport unit.
  Fields: array[TChequeField] of TFieldPosition = (
    (Name:'C_DATE1'; LabelText:'存根日期'; X:459; Y:85; W:23; H:106),
    (Name:'C_PEOPLE'; LabelText:'存根抬頭'; X:418; Y:85; W:26; H:106),
    (Name:'C_MONEY'; LabelText:'存根金額'; X:340; Y:85; W:26; H:102),
    (Name:'C_MEMO'; LabelText:'存根備註'; X:265; Y:86; W:26; H:102),
    (Name:'L_DATE'; LabelText:'支票日期'; X:490; Y:624; W:26; H:129),
    (Name:'L_PEOPLE'; LabelText:'支票抬頭'; X:463; Y:384; W:26; H:420),
    (Name:'L_CMONEY_C'; LabelText:'中文金額'; X:432; Y:384; W:26; H:420),
    (Name:'L_CMONEY_E'; LabelText:'數字金額'; X:397; Y:384; W:26; H:340));
  RasterScale = 4;
  FastReportA4Width = 210 / 25.4 * 96;
  FastReportA4Height = 297 / 25.4 * 96;

procedure DrawTextField(View: TfrPictureView; const Caption: string);
var
  Bitmap: TBitmap;
  Source, Rotated: TLazIntfImage;
  PNG: TPortableNetworkGraphic;
  X, Y: Integer;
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
    Bitmap.Canvas.Font.Name := 'Microsoft JhengHei';
    Bitmap.Canvas.Font.Height := -16*RasterScale;
    Bitmap.Canvas.Font.Color := clBlack;
    if Bitmap.Canvas.TextWidth(Caption) > Bitmap.Width-4*RasterScale then
      raise Exception.CreateFmt('「%s」超過套印欄位寬度，請縮短內容或調整版型。',[Caption]);
    Bitmap.Canvas.TextOut(2*RasterScale,0,Caption);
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
  ScaleX, ScaleY: Double;
begin
  if FileExists(Template) then
  begin
    Report.LoadFromFile(Template);
    Exit;
  end;
  Page := Report.Pages.Add;
  Page.ChangePaper(9,2100,2970,poPortrait);
  Page.UseMargins := False;
  ScaleX := Page.PrnInfo.PgW / FastReportA4Width;
  ScaleY := Page.PrnInfo.PgH / FastReportA4Height;
  for Field := Low(Field) to High(Field) do
  begin
    View := TfrPictureView.Create(Page);
    with Fields[Field] do
    begin
      View.Name := Name;
      View.SetBounds(Round(X*ScaleX),Round(Y*ScaleY),Round(W*ScaleX),Round(H*ScaleY));
      if DesignMode then DrawTextField(View,LabelText);
    end;
  end;
end;

function FieldText(Field: TChequeField; const Entry: TCheque): string;
begin
  case Field of
    StubDateField: Result := PrintDate(Entry.StubDate,False);
    StubPayeeField: Result := Entry.StubPayee;
    StubAmountField, AmountField: Result := IntToStr(Entry.Amount)+'.-';
    StubMemoField: Result := Entry.Memo;
    ChequeDateField: Result := PrintDate(Entry.ChequeDate,True);
    PayeeField: Result := Entry.Payee;
    WordsField: Result := Entry.AmountWords;
  end;
end;

procedure PrepareCheque(Report: TfrReport; const Template: string; const Entry: TCheque);
var Field: TChequeField; Obj: TfrObject;
begin
  LoadLayout(Report,Template,False);
  if Report.Pages.Count <> 1 then
    raise Exception.Create('支票套印版型須包含一頁。');
  for Field := Low(Field) to High(Field) do
  begin
    Obj := Report.Pages[0].FindObject(Fields[Field].Name);
    if not (Obj is TfrPictureView) then
      raise Exception.CreateFmt('版型缺少欄位 %s。',[Fields[Field].Name]);
    DrawTextField(TfrPictureView(Obj),FieldText(Field,Entry));
  end;
  Report.ShowProgress := False;
  if not Report.PrepareReport or (Report.EMFPages.Count <> 1) then
    raise Exception.Create('無法產生單頁支票報表。');
end;

procedure PreviewCheque(const Template: string; const Entry: TCheque);
var Report: TfrReport;
begin
  Report := TfrReport.Create(nil);
  try
    PrepareCheque(Report,Template,Entry);
    Report.ModifyPrepared := False;
    Report.PreviewButtons := [pbZoom,pbPrint,pbExit];
    Report.ShowPreparedReport;
  finally
    Report.Free;
  end;
end;

procedure DesignCheque(const Template: string);
var Report: TfrReport;
begin
  Report := TfrReport.Create(nil);
  try
    if not FileExists(Template) then
    begin
      LoadLayout(Report,Template,True);
      Report.SaveToFile(Template);
    end;
    Report.LoadFromFile(Template);
    Report.DesignReport;
  finally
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
