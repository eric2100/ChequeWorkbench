program ReportBridge;
{$mode objfpc}{$H+}{$codepage utf8}
{$apptype GUI}
uses {$IFDEF WINDOWS}Windows, WinSpool,{$ENDIF}
  Interfaces, Forms, Classes, SysUtils, fpjson, jsonparser, Printers,
  ChequeData, ChequeReport, ChequePrinter, ReportLanguage, LazUTF8;
{$R *.res}

function DefaultPrinterName: string;
{$IFDEF WINDOWS}
var Characters: DWORD; Name: UnicodeString;
begin
  Result := '';
  Characters := 0;
  WinSpool.GetDefaultPrinterW(nil,@Characters);
  if Characters = 0 then Exit;
  SetLength(Name,Characters);
  if WinSpool.GetDefaultPrinterW(PWideChar(Name),@Characters) then
    Result := UTF8Encode(UnicodeString(PWideChar(Name)));
end;
{$ELSE}
begin
  if Printer.Printers.Count > 0 then Result := Printer.PrinterName else Result := '';
end;
{$ENDIF}

function ChoiceList(const Choices: TPrinterChoices): TJSONArray;
var Choice: TPrinterChoice;
begin
  Result := TJSONArray.Create;
  for Choice in Choices do
    Result.Add(TJSONObject.Create(['key',Choice.Key,'label',Choice.LabelText]));
end;

function PaperList(const Papers: TPrinterPapers): TJSONArray;
var PaperChoice: TPrinterPaper;
begin
  Result := TJSONArray.Create;
  for PaperChoice in Papers do
    Result.Add(TJSONObject.Create(['key',PaperChoice.Key,'label',PaperChoice.LabelText,
      'width10',PaperChoice.Width10,'height10',PaperChoice.Height10]));
end;

var
  Request, Reply, Extra: TJSONObject;
  PlacementInput: TJSONData;
  Placement: TScanPlacement;
  SettingsInput: TJSONData;
  Settings: TChequePrintOptions;
  PrintOptions: PChequePrintOptions;
  Paper: TChequePaper;
  Fields: TJSONArray;
  Field: TReportInput;
  PreviewFields: TPreviewFields;
  PreviewField: TPreviewField;
  Entry: TCheque;
  Stream: TFileStream;
  I, Width, Height: Integer;
  Printed: Boolean;
  Layout, Destination, ResponseText: string;
begin
  if ParamCount <> 2 then Halt(2);
  RequireDerivedFormResource := False;
  Application.Scaled := True;
  UseTraditionalChinese;
  Application.Initialize;
  Reply := TJSONObject.Create;
  Request := nil;
  try
    try
      Stream := TFileStream.Create(UTF8ToSys(ParamStrUTF8(1)),fmOpenRead);
      try Request := GetJSON(Stream) as TJSONObject; finally Stream.Free; end;
      Layout := Request.Get('layout','');
      Destination := Request.Get('destination','');
      case Request.Get('operation','') of
        'printers':
          begin
            Fields := TJSONArray.Create;
            Reply.Add('printers',Fields);
            for I := 0 to Printer.Printers.Count-1 do Fields.Add(Printer.Printers[I]);
            Reply.Add('defaultPrinter',DefaultPrinterName);
          end;
        'printer-media', 'printer-options':
          begin
            I := Printer.Printers.IndexOf(Request.Get('preferredPrinter',''));
            if I < 0 then raise Exception.Create('目前選用的印表機已不在清單中。請重新選擇。');
            Printer.PrinterIndex := I;
            Reply.Add('media',ChoiceList(ReadPrinterMedia));
            if Request.Get('operation','') = 'printer-options' then
            begin
              Reply.Add('trays',ChoiceList(ReadPrinterTrays));
              Reply.Add('papers',PaperList(ReadPrinterPapers));
            end;
          end;
        'inputs':
          begin
            Fields := TJSONArray.Create;
            Reply.Add('fields',Fields);
            for Field in ReadReportInputs(Layout) do
              Fields.Add(TJSONObject.Create(['key',Field.Key,'label',Field.LabelText,'kind',Ord(Field.Kind)]));
          end;
        'copy': CopyChequeTemplate(Layout,Destination);
        'design':
          begin
            PlacementInput := Request.Find('scanPlacement');
            if PlacementInput is TJSONObject then
              with TJSONObject(PlacementInput) do
              begin
                Placement.WidthMm := Get('widthMm',0.0);
                Placement.HeightMm := Get('heightMm',0.0);
                Placement.CenterMm := Get('centerMm',0.0);
                Placement.TopMm := Get('topMm',0.0);
                DesignCheque(Layout,Request.Get('designScan',''),@Placement);
              end
            else DesignCheque(Layout,Request.Get('designScan',''));
          end;
        'preview', 'prepare-preview', 'print', 'verify':
          begin
            Entry := Default(TCheque);
            ReadDate(Request.Get('stubDate',''),Entry.StubDate);
            ReadDate(Request.Get('chequeDate',''),Entry.ChequeDate);
            Entry.StubPayee := Request.Get('stubPayee','');
            Entry.Payee := Request.Get('payee','');
            Entry.Memo := Request.Get('memo','');
            Entry.Amount := Request.Get('amount',Int64(0));
            Entry.AmountWords := Request.Get('amountWords','');
            Extra := Request.Objects['extra'];
            for I := 0 to Extra.Count-1 do
              SetExtraValue(Entry,Extra.Names[I],Extra.Items[I].AsString);
            case Request.Get('operation','') of
              'verify': VerifyReport(Layout,Destination,Entry);
              'print':
                begin
                  PrintOptions := nil;
                  SettingsInput := Request.Find('printSettings');
                  if SettingsInput is TJSONObject then
                    with TJSONObject(SettingsInput) do
                    begin
                      Settings.Direct := Get('direct',False);
                      Settings.Color := Get('color','');
                      Settings.Media := Get('media','');
                      Settings.Tray := Get('tray','');
                      Settings.Paper := Get('paper','');
                      PrintOptions := @Settings;
                    end;
                  Printed := PrintCheque(Layout,Entry,Request.Get('ownerWindow',Int64(0)),Destination,
                    Request.Get('preferredPrinter',''),PrintOptions);
                  Reply.Add('printed',Printed);
                  if Printed then Reply.Add('printer',Printer.PrinterName);
                end;
              'prepare-preview':
                begin
                  PreparePrintPreview(Layout,Destination,Entry,Width,Height,Paper,PreviewFields);
                  Reply.Add('width',Width);
                  Reply.Add('height',Height);
                  Reply.Add('paperCode',Paper.Code);
                  Reply.Add('width10',Paper.Width10);
                  Reply.Add('height10',Paper.Height10);
                  Reply.Add('landscape',Paper.Orientation in [poLandscape,poReverseLandscape]);
                  Fields := TJSONArray.Create;
                  Reply.Add('fields',Fields);
                  for PreviewField in PreviewFields do
                    Fields.Add(TJSONObject.Create(['label',PreviewField.LabelText,'value',PreviewField.Value]));
                end;
              else PreviewCheque(Layout,Entry);
            end;
          end;
        else raise Exception.Create('未知的報表操作。');
      end;
    except on E: Exception do Reply.Add('error',E.Message); end;
    ResponseText := Reply.AsJSON;
    Stream := TFileStream.Create(UTF8ToSys(ParamStrUTF8(2)),fmCreate);
    try Stream.WriteBuffer(ResponseText[1],Length(ResponseText)); finally Stream.Free; end;
  finally
    Request.Free;
    Reply.Free;
  end;
end.
