program ChequeWorkbench;

{$mode objfpc}{$H+}{$codepage utf8}
{$apptype GUI}

uses Interfaces, Forms, Classes, SysUtils, Dialogs, Workbench, ChequeData,
  ChequeReport, ReportLanguage, AppUpdate, AppInfo;

{$R *.res}

procedure CheckUpdateSupport;
const
  Payload = 'abc';
  Digest = 'ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad';
  Asset = '"assets":[{"name":"'+ReleaseAsset+'","digest":"sha256:'+Digest+'","size":3}]}';
var
  Data: TMemoryStream;
  Update: TReleaseInfo;
begin
  Update := FindUpdate('{"tag_name":"v1.10.0",'+Asset,'1.2.9');
  if (Update.Tag <> 'v1.10.0') or (Update.Digest <> Digest) or (Update.Size <> 3) then
    raise Exception.Create('A newer release was not recognized.');
  Update := FindUpdate('{"tag_name":"v1.2.9",'+Asset,'1.2.9');
  if Update.Tag <> '' then raise Exception.Create('The current release was offered as an update.');
  Update := FindUpdate('{"tag_name":"v2.0.0","prerelease":true,'+Asset,'1.2.9');
  if Update.Tag <> '' then raise Exception.Create('A prerelease was offered as an update.');
  Update := FindUpdate('{"tag_name":"v2.0.0/invalid",'+Asset,'1.2.9');
  if Update.Tag <> '' then raise Exception.Create('An invalid release tag was accepted.');
  Data := TMemoryStream.Create;
  try
    Data.WriteBuffer(Payload[1],Length(Payload));
    if SHA256(Data) <> Digest then raise Exception.Create('SHA-256 test vector mismatch.');
  finally
    Data.Free;
  end;
end;

procedure RunSmokeTest(const Folder: string);
const
  WithWhole: string = '柒佰伍拾萬陸仟貳佰伍拾肆元整';
  AcrossGroups: string = '壹億零壹元';
  InsideGroup: string = '壹萬零壹元';
var Store: TChequeStore; Entry: TCheque; Found: TCheques; Amount: Int64;
begin
  if not ForceDirectories(Folder) then Halt(2);
  CheckUpdateSupport;
  if ReadAmount('12.3',Amount) or ReadAmount('$10',Amount) or
     ReadAmount('10000000000',Amount) or
     (AmountInWords(7506254,True) <> WithWhole) or
     (AmountInWords(100000001,False) <> AcrossGroups) or
     (AmountInWords(10001,False) <> InsideGroup) then Halt(3);
  Entry := Default(TCheque);
  Entry.StubDate := EncodeDate(2026,12,7);
  Entry.ChequeDate := EncodeDate(2027,1,9);
  Entry.Payee := '測試 O''Neil [樣本]';
  Entry.Amount := 7506254;
  Entry.Whole := True;
  Entry.AmountWords := AmountInWords(Entry.Amount,Entry.Whole);
  Store := TChequeStore.Create(IncludeTrailingPathDelimiter(Folder)+'smoke.sqlite3');
  try
    Store.Save(Entry);
    Entry.Memo := '樣本';
    Store.Save(Entry);
  finally Store.Free; end;
  Store := TChequeStore.Create(IncludeTrailingPathDelimiter(Folder)+'smoke.sqlite3');
  try
    Found := Store.Search('O''Neil');
    if (Length(Found) <> 1) or (Found[0].ID <> Entry.ID) or
       (Found[0].Memo <> Entry.Memo) or (Found[0].Amount <> Entry.Amount) or
       (Found[0].AmountWords <> Entry.AmountWords) then Halt(4);
    if Length(Store.Search('')) <> 1 then Halt(5);
    if Length(Store.Search('%')) <> 0 then Halt(6);
  finally Store.Free; end;
  VerifyReport('',IncludeTrailingPathDelimiter(Folder)+'smoke.frp',Entry);
end;

var Failure: TextFile;
begin
  RequireDerivedFormResource := False;
  Application.Scaled := True;
  UseTraditionalChinese;
  Application.Initialize;
  if (ParamCount = 2) and (ParamStr(1) = '--smoke-test') then
  begin
    try
      RunSmokeTest(ParamStr(2));
    except
      on E: Exception do
      begin
        AssignFile(Failure,IncludeTrailingPathDelimiter(ParamStr(2))+'error.txt');
        Rewrite(Failure);
        WriteLn(Failure,E.ClassName,': ',E.Message);
        DumpExceptionBacktrace(Failure);
        CloseFile(Failure);
        Halt(1);
      end;
    end;
    Halt(0);
  end;
  try
    Application.CreateForm(TWorkbench,MainWindow);
    Application.Run;
  except on E: Exception do MessageDlg(E.Message,mtError,[mbOK],0); end;
end.
