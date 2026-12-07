unit AppUpdate;

{$mode objfpc}{$H+}{$codepage utf8}

interface

uses Classes;

type
  TReleaseInfo = record
    Tag, Digest: string;
    Size: Int64;
  end;
  TUpdateTask = (utCheck, utDownload);

  TUpdateWorker = class(TThread)
  private
    FTask: TUpdateTask;
    FRelease: TReleaseInfo;
    FStagedFile, FError: string;
  protected
    procedure Execute; override;
  public
    constructor Create(Task: TUpdateTask; const Release: TReleaseInfo);
    property Task: TUpdateTask read FTask;
    property Release: TReleaseInfo read FRelease;
    property StagedFile: string read FStagedFile;
    property ErrorText: string read FError;
  end;

function FindUpdate(const JSON, CurrentVersion: string): TReleaseInfo;
function SHA256(Stream: TMemoryStream): string;
procedure StartUpdateInstaller(const StagedFile, Digest: string);

implementation

uses SysUtils, Windows, WinInet, fpjson, jsonparser, Process, Base64, AppInfo;

const
  MaxReleaseJSON = 1024 * 1024;
  MaxExecutable = 32 * 1024 * 1024;

type
  TVersion = array[0..2] of Integer;

function ParseVersion(const S: string; out Value: TVersion): Boolean;
var
  I, Start, Part: Integer;
begin
  Part := 0;
  Start := 1;
  for I := 1 to Length(S)+1 do
  begin
    if (I <= Length(S)) and (S[I] in ['0'..'9']) then Continue;
    if (I <= Length(S)) and (S[I] <> '.') then Exit(False);
    if (Part > High(Value)) or (I = Start) or (I-Start > 8) or
       ((I-Start > 1) and (S[Start] = '0')) or
       not TryStrToInt(Copy(S,Start,I-Start),Value[Part]) then Exit(False);
    Inc(Part);
    Start := I+1;
  end;
  Result := Part = Length(Value);
end;

function NewerVersion(const Tag, Current: string): Boolean;
var Candidate, Installed: TVersion; I: Integer;
begin
  if (Tag = '') or (Tag[1] <> 'v') or
     not ParseVersion(Copy(Tag,2,MaxInt),Candidate) or
     not ParseVersion(Current,Installed) then Exit(False);
  for I := Low(Candidate) to High(Candidate) do
    if Candidate[I] <> Installed[I] then Exit(Candidate[I] > Installed[I]);
  Result := False;
end;

function FindUpdate(const JSON, CurrentVersion: string): TReleaseInfo;
var
  Root, AssetData: TJSONData;
  Release, Asset: TJSONObject;
  Assets: TJSONArray;
  Tag, Digest: string;
  Ch: Char;
  Size: Int64;
  Index: Integer;
begin
  Result := Default(TReleaseInfo);
  Root := GetJSON(JSON);
  try
    if not (Root is TJSONObject) then raise Exception.Create('更新資訊格式錯誤。');
    Release := TJSONObject(Root);
    Tag := Release.Get('tag_name','');
    if Release.Get('draft',False) or Release.Get('prerelease',False) or
       not NewerVersion(Tag,CurrentVersion) then Exit;
    Assets := Release.Find('assets',jtArray) as TJSONArray;
    if Assets <> nil then
      for Index := 0 to Assets.Count-1 do
      begin
        AssetData := Assets[Index];
        if not (AssetData is TJSONObject) then Continue;
        Asset := TJSONObject(AssetData);
        if Asset.Get('name','') <> ReleaseAsset then Continue;
        Digest := LowerCase(Asset.Get('digest',''));
        Size := Asset.Get('size',Int64(0));
        if (Length(Digest) <> 71) or (Copy(Digest,1,7) <> 'sha256:') or
           (Size <= 0) or (Size > MaxExecutable) then Break;
        Delete(Digest,1,7);
        for Ch in Digest do
          if not (Ch in ['0'..'9','a'..'f']) then
            raise Exception.Create('新版檔案的 SHA-256 資訊無效。');
        Result.Tag := Tag;
        Result.Digest := Digest;
        Result.Size := Size;
        Exit;
      end;
    raise Exception.Create('已找到新版，但沒有可驗證的 Windows 執行檔。');
  finally
    Root.Free;
  end;
end;

function BCryptOpenAlgorithmProvider(out Handle: Pointer; Algorithm, ProviderName: PWideChar;
  Flags: ULONG): LongInt; stdcall; external 'bcrypt.dll';
function BCryptHash(Handle: Pointer; Secret: Pointer; SecretSize: ULONG; Input: Pointer;
  InputSize: ULONG; Output: Pointer; OutputSize: ULONG): LongInt; stdcall; external 'bcrypt.dll';
function BCryptCloseAlgorithmProvider(Handle: Pointer; Flags: ULONG): LongInt;
  stdcall; external 'bcrypt.dll';

function SHA256(Stream: TMemoryStream): string;
var
  Provider: Pointer;
  Digest: array[0..31] of Byte;
  B: Byte;
begin
  if BCryptOpenAlgorithmProvider(Provider,'SHA256',nil,0) <> 0 then
    raise Exception.Create('無法啟用 SHA-256 驗證。');
  try
    if BCryptHash(Provider,nil,0,Stream.Memory,Stream.Size,@Digest[0],Length(Digest)) <> 0 then
      raise Exception.Create('無法計算檔案的 SHA-256。');
    Result := '';
    for B in Digest do Result := Result + LowerCase(IntToHex(B,2));
  finally
    BCryptCloseAlgorithmProvider(Provider,0);
  end;
end;

constructor TUpdateWorker.Create(Task: TUpdateTask; const Release: TReleaseInfo);
begin
  inherited Create(True);
  FTask := Task;
  FRelease := Release;
end;

procedure TUpdateWorker.Execute;
var
  Session, Request: HINTERNET;
  URL: string;
  WideURL: UnicodeString;
  Timeout, Status, StatusSize, BytesRead: DWORD;
  Data: TMemoryStream;
  Buffer: array[0..16383] of Byte;
  Text: string;
  MaxSize: Int64;
  Nonce: TGUID;
begin
  try
    if Task = utCheck then
    begin
      URL := 'https://api.github.com/repos/'+RepositorySlug+'/releases/latest';
      MaxSize := MaxReleaseJSON;
    end
    else
    begin
      URL := RepositoryURL+'/releases/download/'+FRelease.Tag+'/'+ReleaseAsset;
      MaxSize := FRelease.Size;
    end;
    Session := InternetOpenW(PWideChar(UnicodeString('ChequeWorkbench/'+AppVersion)),
      INTERNET_OPEN_TYPE_PRECONFIG,nil,nil,0);
    if Session = nil then RaiseLastOSError;
    try
      Timeout := 8000;
      InternetSetOptionW(Session,INTERNET_OPTION_CONNECT_TIMEOUT,@Timeout,SizeOf(Timeout));
      InternetSetOptionW(Session,INTERNET_OPTION_RECEIVE_TIMEOUT,@Timeout,SizeOf(Timeout));
      WideURL := UnicodeString(URL);
      Request := InternetOpenUrlW(Session,PWideChar(WideURL),nil,0,
        INTERNET_FLAG_RELOAD or INTERNET_FLAG_NO_CACHE_WRITE or
        INTERNET_FLAG_NO_UI or INTERNET_FLAG_NO_COOKIES or INTERNET_FLAG_NO_AUTH,0);
      if Request = nil then RaiseLastOSError;
      try
        StatusSize := SizeOf(Status);
        if not HttpQueryInfoW(Request,HTTP_QUERY_STATUS_CODE or HTTP_QUERY_FLAG_NUMBER,
          @Status,@StatusSize,nil) then RaiseLastOSError;
        if Status <> 200 then
          raise Exception.CreateFmt('GitHub 更新服務回傳 HTTP %d。',[Status]);
        Data := TMemoryStream.Create;
        try
          repeat
            if Terminated then Exit;
            if not InternetReadFile(Request,@Buffer[0],SizeOf(Buffer),BytesRead) then
              RaiseLastOSError;
            if Data.Size+BytesRead > MaxSize then
              raise Exception.Create('更新檔案大小超出預期。');
            Data.WriteBuffer(Buffer,BytesRead);
          until BytesRead = 0;
          if Terminated then Exit;
          if Task = utCheck then
          begin
            SetString(Text,PChar(Data.Memory),Data.Size);
            FRelease := FindUpdate(Text,AppVersion);
          end
          else
          begin
            if (Data.Size <> FRelease.Size) or (SHA256(Data) <> FRelease.Digest) then
              raise Exception.Create('更新檔案的大小或 SHA-256 驗證失敗。');
            if CreateGUID(Nonce) <> 0 then raise Exception.Create('無法建立暫存檔名稱。');
            FStagedFile := IncludeTrailingPathDelimiter(ExtractFileDir(ParamStr(0)))+
              '.chequeworkbench-'+GUIDToString(Nonce)+'.update';
            try
              Data.SaveToFile(FStagedFile);
            except
              SysUtils.DeleteFile(FStagedFile);
              FStagedFile := '';
              raise;
            end;
          end;
        finally
          Data.Free;
        end;
      finally
        InternetCloseHandle(Request);
      end;
    finally
      InternetCloseHandle(Session);
    end;
  except
    on E: Exception do FError := E.Message;
  end;
end;

function PSLiteral(const S: string): string;
begin
  Result := ''''+StringReplace(S,'''','''''',[rfReplaceAll])+'''';
end;

procedure StartUpdateInstaller(const StagedFile, Digest: string);
var
  Script: UnicodeString;
  Bytes: RawByteString;
  Runner: TProcess;
begin
  Script := UTF8Decode(
    '$ErrorActionPreference = ''Stop'''+LineEnding+
    '$target = '+PSLiteral(ParamStr(0))+LineEnding+
    '$stage = '+PSLiteral(StagedFile)+LineEnding+
    '$backup = $stage + ''.bak'''+LineEnding+
    'try {'+LineEnding+
    '  Wait-Process -Id '+IntToStr(GetCurrentProcessId)+' -Timeout 60 -ErrorAction SilentlyContinue'+LineEnding+
    '  if (Get-Process -Id '+IntToStr(GetCurrentProcessId)+' -ErrorAction SilentlyContinue) { throw ''Process still running'' }'+LineEnding+
    '  $algorithm = [Security.Cryptography.SHA256]::Create()'+LineEnding+
    '  $stream = [IO.File]::OpenRead($stage)'+LineEnding+
    '  try { $hash = [BitConverter]::ToString($algorithm.ComputeHash($stream)).Replace(''-'','''') }'+LineEnding+
    '  finally { $stream.Dispose(); $algorithm.Dispose() }'+LineEnding+
    '  if ($hash -ne '+PSLiteral(Digest)+') { throw ''Hash mismatch'' }'+LineEnding+
    '  [IO.File]::Replace($stage,$target,$backup)'+LineEnding+
    '  $app = Start-Process -FilePath $target -WorkingDirectory ([IO.Path]::GetDirectoryName($target)) -PassThru'+LineEnding+
    '  if ($app.WaitForExit(2000)) { throw ''Updated process exited on startup'' }'+LineEnding+
    '  Remove-Item -LiteralPath $backup -ErrorAction SilentlyContinue'+LineEnding+
    '} catch {'+LineEnding+
    '  if (Test-Path -LiteralPath $backup) { [IO.File]::Replace($backup,$target,$stage) }'+LineEnding+
    '  if (!(Get-Process -Id '+IntToStr(GetCurrentProcessId)+' -ErrorAction SilentlyContinue)) {'+LineEnding+
    '    Start-Process -FilePath $target -WorkingDirectory ([IO.Path]::GetDirectoryName($target))'+LineEnding+
    '  }'+LineEnding+
    '  Add-Type -AssemblyName System.Windows.Forms'+LineEnding+
    '  [Windows.Forms.MessageBox]::Show('+PSLiteral('更新失敗，已保留原本的版本。')+','+
      PSLiteral(AppName)+') | Out-Null'+LineEnding+
    '} finally { Remove-Item -LiteralPath $stage -ErrorAction SilentlyContinue }');
  SetString(Bytes,PAnsiChar(PWideChar(Script)),Length(Script)*SizeOf(WideChar));
  Runner := TProcess.Create(nil);
  try
    Runner.Executable := IncludeTrailingPathDelimiter(SysUtils.GetEnvironmentVariable('SystemRoot'))+
      'System32\WindowsPowerShell\v1.0\powershell.exe';
    Runner.Parameters.Add('-NoProfile');
    Runner.Parameters.Add('-NonInteractive');
    Runner.Parameters.Add('-EncodedCommand');
    Runner.Parameters.Add(EncodeStringBase64(Bytes));
    Runner.Options := [poNoConsole];
    Runner.Execute;
  finally
    Runner.Free;
  end;
end;

end.
