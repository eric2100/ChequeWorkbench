program ReportBridge;
{$mode objfpc}{$H+}{$codepage utf8}
{$apptype GUI}
uses {$IFDEF WINDOWS}Windows, WinSpool,{$ENDIF}
  Interfaces, Forms, Classes, SysUtils, fpjson, jsonparser, Printers,
  ChequeData, ChequeReport, ReportLanguage, LazUTF8;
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

var
  Request, Reply, Extra: TJSONObject;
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
        'inputs':
          begin
            Fields := TJSONArray.Create;
            Reply.Add('fields',Fields);
            for Field in ReadReportInputs(Layout) do
              Fields.Add(TJSONObject.Create(['key',Field.Key,'label',Field.LabelText,'kind',Ord(Field.Kind)]));
          end;
        'copy': CopyChequeTemplate(Layout,Destination);
        'design': DesignCheque(Layout);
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
                  Printed := PrintCheque(Layout,Entry,Request.Get('ownerWindow',Int64(0)),Destination,
                    Request.Get('preferredPrinter',''));
                  Reply.Add('printed',Printed);
                  if Printed then Reply.Add('printer',Printer.PrinterName);
                end;
              'prepare-preview':
                begin
                  PreparePrintPreview(Layout,Destination,Entry,Width,Height,PreviewFields);
                  Reply.Add('width',Width);
                  Reply.Add('height',Height);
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
