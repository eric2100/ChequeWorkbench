unit ChequeData;

{$mode objfpc}{$H+}{$codepage utf8}

interface

uses SysUtils, ctypes;

const
  MaxAmount = 9999999999;
  DefaultTemplateName: string = '合作金庫';

type
  TFieldValue = record
    Key, Value: string;
  end;
  TFieldValues = array of TFieldValue;
  TCheque = record
    ID, Amount: Int64;
    StubDate, ChequeDate: TDateTime;
    StubPayee, Payee, Memo, AmountWords: string;
    Whole: Boolean;
    TemplateID: string;
    Extra: TFieldValues;
  end;
  TCheques = array of TCheque;

  TChequeStore = class
  private
    FDatabase: Pointer;
    procedure Check(Code: cint);
    function Prepare(const SQL: string): Pointer;
    procedure Execute(const SQL: string);
    procedure Migrate;
  public
    constructor Create(const FileName: string);
    destructor Destroy; override;
    procedure Save(var Entry: TCheque);
    function Search(const Filter: string): TCheques;
  end;

function AmountInWords(Amount: Int64; Whole: Boolean): string;
function ReadAmount(const Value: string; out Amount: Int64): Boolean;
function ISODate(Value: TDateTime): string;
function ReadDate(const Value: string; out Date: TDateTime): Boolean;
function PrintDate(Value: TDateTime; Spaced: Boolean): string;
function ExtraValue(const Entry: TCheque; const Key: string): string;
procedure SetExtraValue(var Entry: TCheque; const Key, Value: string);

implementation

uses fpjson, jsonparser;

const
  {$IFDEF WINDOWS}
  SQLite = 'winsqlite3.dll';
  {$ELSE}
  SQLite = 'sqlite3';
  {$ENDIF}
  SQLRow = 100;
  SQLDone = 101;

function sqlite3_open_v2(Name: PChar; out Handle: Pointer; Flags: cint;
  VFS: Pointer): cint; cdecl; external SQLite;
function sqlite3_close(Handle: Pointer): cint; cdecl; external SQLite;
function sqlite3_busy_timeout(Handle: Pointer; Milliseconds: cint): cint; cdecl; external SQLite;
function sqlite3_errmsg(Handle: Pointer): PChar; cdecl; external SQLite;
function sqlite3_prepare_v2(Handle: Pointer; SQL: PChar; Length: cint;
  out Statement: Pointer; Tail: Pointer): cint; cdecl; external SQLite;
function sqlite3_step(Statement: Pointer): cint; cdecl; external SQLite;
function sqlite3_finalize(Statement: Pointer): cint; cdecl; external SQLite;
function sqlite3_bind_text(Statement: Pointer; Index: cint; Value: PChar;
  Length: cint; DestroyValue: Pointer): cint; cdecl; external SQLite;
function sqlite3_bind_int64(Statement: Pointer; Index: cint;
  Value: Int64): cint; cdecl; external SQLite;
function sqlite3_column_text(Statement: Pointer; Index: cint): PChar; cdecl; external SQLite;
function sqlite3_column_int64(Statement: Pointer; Index: cint): Int64; cdecl; external SQLite;
function sqlite3_last_insert_rowid(Handle: Pointer): Int64; cdecl; external SQLite;

function DigitsOnly(const Value: string): Boolean;
var Ch: Char;
begin
  for Ch in Value do
    if not (Ch in ['0'..'9']) then Exit(False);
  Result := Value <> '';
end;

function ReadAmount(const Value: string; out Amount: Int64): Boolean;
var S: string;
begin
  S := Trim(Value);
  Result := DigitsOnly(S) and TryStrToInt64(S, Amount) and
    (Amount > 0) and (Amount <= MaxAmount);
end;

function AmountInWords(Amount: Int64; Whole: Boolean): string;
const
  Numbers: array[0..9] of string = ('零','壹','貳','參','肆','伍','陸','柒','捌','玖');
  Units: array[0..3] of string = ('','拾','佰','仟');
  Groups: array[0..2] of string = ('','萬','億');
  Divisors: array[0..2] of Int64 = (1,10000,100000000);
  Places: array[0..3] of Integer = (1,10,100,1000);
  Yuan: string = '元';
  WholeSuffix: string = '整';
var
  G, P, Part, Digit: Integer;
  PendingZero: Boolean;
begin
  if (Amount < 1) or (Amount > MaxAmount) then Exit('');
  Result := '';
  PendingZero := False;
  for G := High(Groups) downto 0 do
  begin
    Part := (Amount div Divisors[G]) mod 10000;
    if Part = 0 then
    begin
      PendingZero := Result <> '';
      Continue;
    end;
    for P := High(Places) downto 0 do
    begin
      Digit := (Part div Places[P]) mod 10;
      if Digit = 0 then
      begin
        PendingZero := Result <> '';
        Continue;
      end;
      if PendingZero then Result := Result + Numbers[0];
      PendingZero := False;
      Result := Result + Numbers[Digit] + Units[P];
    end;
    Result := Result + Groups[G];
    PendingZero := False;
  end;
  Result := Result + Yuan;
  if Whole then Result := Result + WholeSuffix;
end;

function ISODate(Value: TDateTime): string;
begin
  if Value = 0 then Exit('');
  Result := FormatDateTime('yyyy-mm-dd', Value);
end;

function ReadDate(const Value: string; out Date: TDateTime): Boolean;
var Y, M, D: Integer;
begin
  Result := (Length(Value) = 10) and (Value[5] = '-') and (Value[8] = '-') and
    DigitsOnly(Copy(Value,1,4)) and DigitsOnly(Copy(Value,6,2)) and
    DigitsOnly(Copy(Value,9,2)) and TryStrToInt(Copy(Value,1,4),Y) and
    TryStrToInt(Copy(Value,6,2),M) and TryStrToInt(Copy(Value,9,2),D) and
    (Y > 1911) and TryEncodeDate(Y,M,D,Date);
end;

function PrintDate(Value: TDateTime; Spaced: Boolean): string;
var Y, M, D: Word;
begin
  if Value = 0 then Exit('');
  DecodeDate(Value,Y,M,D);
  if Spaced then Result := Format('%d    %.2d    %d',[Y,M,D])
  else Result := Format('%d/%d/%d',[Y,M,D]);
end;

procedure TChequeStore.Check(Code: cint);
begin
  if Code in [0, SQLRow, SQLDone] then Exit;
  if FDatabase = nil then raise Exception.CreateFmt('SQLite 錯誤 %d',[Code]);
  raise Exception.CreateFmt('SQLite 錯誤 %d：%s',[Code,StrPas(sqlite3_errmsg(FDatabase))]);
end;

function TChequeStore.Prepare(const SQL: string): Pointer;
begin
  Result := nil;
  Check(sqlite3_prepare_v2(FDatabase,PChar(SQL),Length(SQL),Result,nil));
end;

procedure TChequeStore.Execute(const SQL: string);
var Statement: Pointer;
begin
  Statement := Prepare(SQL);
  try Check(sqlite3_step(Statement)); finally sqlite3_finalize(Statement); end;
end;

procedure TChequeStore.Migrate;
const
  CurrentSchema = 2;
  CreateTable = 'CREATE TABLE cheques ('+
    'id INTEGER PRIMARY KEY, stub_date TEXT NOT NULL, cheque_date TEXT NOT NULL,'+
    'stub_payee TEXT NOT NULL, payee TEXT NOT NULL, memo TEXT NOT NULL,'+
    'amount INTEGER NOT NULL CHECK(amount BETWEEN 0 AND 9999999999),'+
    'amount_words TEXT NOT NULL, whole INTEGER NOT NULL CHECK(whole IN (0,1)),'+
    'template_id TEXT NOT NULL DEFAULT '''', extra_json TEXT NOT NULL DEFAULT ''{}'')';
var Statement: Pointer; Version, Code: Integer; Existing: Boolean;
begin
  Execute('BEGIN IMMEDIATE');
  try
    Statement := Prepare('PRAGMA user_version');
    try
      Code := sqlite3_step(Statement);
      Check(Code);
      Version := sqlite3_column_int64(Statement,0);
    finally sqlite3_finalize(Statement); end;
    if Version > CurrentSchema then raise Exception.Create('請使用較新的支票套印版本開啟資料庫。');
    if Version < CurrentSchema then
    begin
      Statement := Prepare('SELECT 1 FROM sqlite_master WHERE type=''table'' AND name=''cheques''');
      try
        Code := sqlite3_step(Statement);
        Check(Code);
        Existing := Code = SQLRow;
      finally sqlite3_finalize(Statement); end;
      if Existing then Execute('ALTER TABLE cheques RENAME TO cheques_legacy');
      Execute(CreateTable);
      if Existing then
      begin
        Execute('INSERT INTO cheques (id,stub_date,cheque_date,stub_payee,payee,memo,amount,amount_words,whole) '+
          'SELECT id,stub_date,cheque_date,stub_payee,payee,memo,amount,amount_words,whole FROM cheques_legacy');
        Execute('DROP TABLE cheques_legacy');
      end;
      Execute('PRAGMA user_version=2');
    end;
    Execute('COMMIT');
  except
    Execute('ROLLBACK');
    raise;
  end;
end;

constructor TChequeStore.Create(const FileName: string);
begin
  inherited Create;
  Check(sqlite3_open_v2(PChar(FileName),FDatabase,6,nil));
  Check(sqlite3_busy_timeout(FDatabase,5000));
  Migrate;
end;

function ExtraValue(const Entry: TCheque; const Key: string): string;
var Field: TFieldValue;
begin
  for Field in Entry.Extra do
    if Field.Key = Key then Exit(Field.Value);
  Result := '';
end;

procedure SetExtraValue(var Entry: TCheque; const Key, Value: string);
var Index: Integer;
begin
  for Index := 0 to High(Entry.Extra) do
    if Entry.Extra[Index].Key = Key then
    begin
      Entry.Extra[Index].Value := Value;
      Exit;
    end;
  Index := Length(Entry.Extra);
  SetLength(Entry.Extra,Index+1);
  Entry.Extra[Index].Key := Key;
  Entry.Extra[Index].Value := Value;
end;

function EncodeExtra(const Fields: TFieldValues): string;
var ObjectData: TJSONObject; Field: TFieldValue;
begin
  ObjectData := TJSONObject.Create;
  try
    for Field in Fields do ObjectData.Add(Field.Key,Field.Value);
    Result := ObjectData.AsJSON;
  finally ObjectData.Free; end;
end;

function DecodeExtra(const Value: string): TFieldValues;
var Data: TJSONData; ObjectData: TJSONObject; I: Integer;
begin
  Result := nil;
  Data := GetJSON(Value);
  try
    if not (Data is TJSONObject) then raise Exception.Create('自訂欄位資料格式錯誤。');
    ObjectData := TJSONObject(Data);
    SetLength(Result,ObjectData.Count);
    for I := 0 to ObjectData.Count-1 do
    begin
      Result[I].Key := ObjectData.Names[I];
      Result[I].Value := ObjectData.Items[I].AsString;
    end;
  finally Data.Free; end;
end;

destructor TChequeStore.Destroy;
begin
  if FDatabase <> nil then sqlite3_close(FDatabase);
  inherited Destroy;
end;

procedure TChequeStore.Save(var Entry: TCheque);
var Statement: Pointer;
  procedure Bind(Index: Integer; const S: string);
  begin
    Check(sqlite3_bind_text(Statement,Index,PChar(S),Length(S),Pointer(-1)));
  end;
begin
  if Entry.ID = 0 then
    Statement := Prepare('INSERT INTO cheques (stub_date,cheque_date,stub_payee,payee,memo,'+
      'amount,amount_words,whole,template_id,extra_json) VALUES (?,?,?,?,?,?,?,?,?,?)')
  else
    Statement := Prepare('UPDATE cheques SET stub_date=?,cheque_date=?,stub_payee=?,payee=?,'+
      'memo=?,amount=?,amount_words=?,whole=?,template_id=?,extra_json=? WHERE id=?');
  try
    Bind(1,ISODate(Entry.StubDate));
    Bind(2,ISODate(Entry.ChequeDate));
    Bind(3,Entry.StubPayee);
    Bind(4,Entry.Payee);
    Bind(5,Entry.Memo);
    Check(sqlite3_bind_int64(Statement,6,Entry.Amount));
    Bind(7,Entry.AmountWords);
    Check(sqlite3_bind_int64(Statement,8,Ord(Entry.Whole)));
    Bind(9,Entry.TemplateID);
    Bind(10,EncodeExtra(Entry.Extra));
    if Entry.ID <> 0 then Check(sqlite3_bind_int64(Statement,11,Entry.ID));
    Check(sqlite3_step(Statement));
    if Entry.ID = 0 then Entry.ID := sqlite3_last_insert_rowid(FDatabase);
  finally
    sqlite3_finalize(Statement);
  end;
end;

function TChequeStore.Search(const Filter: string): TCheques;
var Statement: Pointer; Code, N: Integer; Stub, Cheque: string;
begin
  Result := nil;
  Statement := Prepare('SELECT id,stub_date,cheque_date,stub_payee,payee,memo,amount,amount_words,whole,template_id,extra_json '+
    'FROM cheques WHERE ?1='''' OR instr(payee,?1)>0 OR instr(stub_payee,?1)>0 '+
    'OR instr(memo,?1)>0 OR instr(cheque_date,?1)>0 OR instr(stub_date,?1)>0 '+
    'OR instr(CASE WHEN template_id='''' THEN ?2 ELSE template_id END,?1)>0 '+
    'OR instr(extra_json,?1)>0 ORDER BY id DESC');
  try
    Check(sqlite3_bind_text(Statement,1,PChar(Filter),Length(Filter),Pointer(-1)));
    Check(sqlite3_bind_text(Statement,2,PChar(DefaultTemplateName),Length(DefaultTemplateName),Pointer(-1)));
    N := 0;
    repeat
      Code := sqlite3_step(Statement);
      Check(Code);
      if Code = SQLDone then Break;
      if N = Length(Result) then SetLength(Result,N+128);
      with Result[N] do
      begin
        ID := sqlite3_column_int64(Statement,0);
        Stub := StrPas(sqlite3_column_text(Statement,1));
        Cheque := StrPas(sqlite3_column_text(Statement,2));
        if ((Stub <> '') and not ReadDate(Stub,StubDate)) or
           ((Cheque <> '') and not ReadDate(Cheque,ChequeDate)) then
          raise Exception.CreateFmt('紀錄 #%d 的日期無法讀取。',[ID]);
        StubPayee := StrPas(sqlite3_column_text(Statement,3));
        Payee := StrPas(sqlite3_column_text(Statement,4));
        Memo := StrPas(sqlite3_column_text(Statement,5));
        Amount := sqlite3_column_int64(Statement,6);
        AmountWords := StrPas(sqlite3_column_text(Statement,7));
        Whole := sqlite3_column_int64(Statement,8) <> 0;
        TemplateID := StrPas(sqlite3_column_text(Statement,9));
        Extra := DecodeExtra(StrPas(sqlite3_column_text(Statement,10)));
      end;
      Inc(N);
    until False;
    SetLength(Result,N);
  finally
    sqlite3_finalize(Statement);
  end;
end;

end.
