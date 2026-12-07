unit ChequeData;

{$mode objfpc}{$H+}{$codepage utf8}

interface

uses SysUtils, ctypes;

const MaxAmount = 9999999999;

type
  TCheque = record
    ID, Amount: Int64;
    StubDate, ChequeDate: TDateTime;
    StubPayee, Payee, Memo, AmountWords: string;
    Whole: Boolean;
  end;
  TCheques = array of TCheque;

  TChequeStore = class
  private
    FDatabase: Pointer;
    procedure Check(Code: cint);
    function Prepare(const SQL: string): Pointer;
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

implementation

const
  SQLite = 'winsqlite3.dll';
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

constructor TChequeStore.Create(const FileName: string);
var Statement: Pointer;
begin
  inherited Create;
  Check(sqlite3_open_v2(PChar(FileName),FDatabase,6,nil));
  Check(sqlite3_busy_timeout(FDatabase,5000));
  Statement := Prepare('CREATE TABLE IF NOT EXISTS cheques ('+
    'id INTEGER PRIMARY KEY, stub_date TEXT NOT NULL, cheque_date TEXT NOT NULL,'+
    'stub_payee TEXT NOT NULL, payee TEXT NOT NULL, memo TEXT NOT NULL,'+
    'amount INTEGER NOT NULL CHECK(amount BETWEEN 1 AND 9999999999),'+
    'amount_words TEXT NOT NULL, whole INTEGER NOT NULL CHECK(whole IN (0,1)))');
  try Check(sqlite3_step(Statement)); finally sqlite3_finalize(Statement); end;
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
      'amount,amount_words,whole) VALUES (?,?,?,?,?,?,?,?)')
  else
    Statement := Prepare('UPDATE cheques SET stub_date=?,cheque_date=?,stub_payee=?,payee=?,'+
      'memo=?,amount=?,amount_words=?,whole=? WHERE id=?');
  try
    Bind(1,ISODate(Entry.StubDate));
    Bind(2,ISODate(Entry.ChequeDate));
    Bind(3,Entry.StubPayee);
    Bind(4,Entry.Payee);
    Bind(5,Entry.Memo);
    Check(sqlite3_bind_int64(Statement,6,Entry.Amount));
    Bind(7,Entry.AmountWords);
    Check(sqlite3_bind_int64(Statement,8,Ord(Entry.Whole)));
    if Entry.ID <> 0 then Check(sqlite3_bind_int64(Statement,9,Entry.ID));
    Check(sqlite3_step(Statement));
    if Entry.ID = 0 then Entry.ID := sqlite3_last_insert_rowid(FDatabase);
  finally
    sqlite3_finalize(Statement);
  end;
end;

function TChequeStore.Search(const Filter: string): TCheques;
var Statement: Pointer; Code, N: Integer;
begin
  Result := nil;
  Statement := Prepare('SELECT id,stub_date,cheque_date,stub_payee,payee,memo,amount,amount_words,whole '+
    'FROM cheques WHERE ?1='''' OR instr(payee,?1)>0 OR instr(stub_payee,?1)>0 '+
    'OR instr(memo,?1)>0 OR instr(cheque_date,?1)>0 OR instr(stub_date,?1)>0 ORDER BY id DESC');
  try
    Check(sqlite3_bind_text(Statement,1,PChar(Filter),Length(Filter),Pointer(-1)));
    N := 0;
    repeat
      Code := sqlite3_step(Statement);
      Check(Code);
      if Code = SQLDone then Break;
      if N = Length(Result) then SetLength(Result,N+128);
      with Result[N] do
      begin
        ID := sqlite3_column_int64(Statement,0);
        if not ReadDate(StrPas(sqlite3_column_text(Statement,1)),StubDate) or
           not ReadDate(StrPas(sqlite3_column_text(Statement,2)),ChequeDate) then
          raise Exception.CreateFmt('紀錄 #%d 的日期無法讀取。',[ID]);
        StubPayee := StrPas(sqlite3_column_text(Statement,3));
        Payee := StrPas(sqlite3_column_text(Statement,4));
        Memo := StrPas(sqlite3_column_text(Statement,5));
        Amount := sqlite3_column_int64(Statement,6);
        AmountWords := StrPas(sqlite3_column_text(Statement,7));
        Whole := sqlite3_column_int64(Statement,8) <> 0;
      end;
      Inc(N);
    until False;
    SetLength(Result,N);
  finally
    sqlite3_finalize(Statement);
  end;
end;

end.
