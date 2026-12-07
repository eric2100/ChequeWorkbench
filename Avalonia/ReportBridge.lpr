program ReportBridge;
{$mode objfpc}{$H+}{$codepage utf8}
{$apptype GUI}
uses Interfaces, Forms, Classes, SysUtils, fpjson, jsonparser,
  ChequeData, ChequeReport, ReportLanguage, LazUTF8;
{$R *.res}
var
  Request, Reply, Extra: TJSONObject;
  Fields: TJSONArray;
  Field: TReportInput;
  Entry: TCheque;
  Stream: TFileStream;
  I: Integer;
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
        'inputs':
          begin
            Fields := TJSONArray.Create;
            Reply.Add('fields',Fields);
            for Field in ReadReportInputs(Layout) do
              Fields.Add(TJSONObject.Create(['key',Field.Key,'label',Field.LabelText,'kind',Ord(Field.Kind)]));
          end;
        'copy': CopyChequeTemplate(Layout,Destination);
        'design': DesignCheque(Layout);
        'preview', 'verify':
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
            if Request.Get('operation','') = 'verify' then VerifyReport(Layout,Destination,Entry)
            else PreviewCheque(Layout,Entry);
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
