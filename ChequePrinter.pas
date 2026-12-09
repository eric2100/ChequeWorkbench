unit ChequePrinter;

{$mode objfpc}{$H+}{$codepage utf8}

interface

uses Printers, LR_Class;

type
  TChequePaper = record
    Code, Width10, Height10: Integer;
    Orientation: TPrinterOrientation;
  end;
  TChequePrintOptions = record
    Direct: Boolean;
    Color, Media, Tray, Paper: string;
  end;
  PChequePrintOptions = ^TChequePrintOptions;
  TPrinterChoice = record
    Key, LabelText: string;
  end;
  TPrinterChoices = array of TPrinterChoice;
  TPrinterPaper = record
    Key, LabelText: string;
    Code, Width10, Height10: Integer;
  end;
  TPrinterPapers = array of TPrinterPaper;

function ReportPaper(Page: TfrPage; const Template: string; const ReportKeywords: string = ''): TChequePaper;
function ReadPrinterMedia: TPrinterChoices;
function ReadPrinterTrays: TPrinterChoices;
function ReadPrinterPapers: TPrinterPapers;
function OutputPaper(const LayoutPaper: TChequePaper; const Key: string): TChequePaper;
procedure ConfigureChequePrinter(const Paper: TChequePaper; const Options: TChequePrintOptions);
procedure CheckPhysicalPaper(const Paper: TChequePaper; const Info: TfrPrnInfo);

implementation

uses SysUtils, Classes, TypInfo, LR_Prntr, LazUTF8
  {$IFDEF WINDOWS}, Windows, OSPrinters, WinUtilPrn{$ENDIF}
  {$IFDEF LINUX}, Types, OSPrinters{$ENDIF};

function ReportPaper(Page: TfrPage; const Template, ReportKeywords: string): TChequePaper;
const
  PagePath = 'LazReport/Pages/Page1/';
  ExactPaperPrefix = 'CheckbookPaperSize=';
var
  Config: TLrXMLConfig;
  Width, Height, Orientation, ExactWidth10, ExactHeight10, Separator: Integer;
  Units: TlrPaperUnits;
  Keywords, ExactPaper: string;
begin
  Result.Code := Page.pgSize;
  Result.Orientation := Page.Orientation;
  Width := Page.Width;
  Height := Page.Height;
  Units := puPoints;
  Keywords := ReportKeywords;
  if Prn.UseVirtualPrinter then Units := puTenthsMM;
  if SameText(ExtractFileExt(Template),'.lrf') then
  begin
    // LazReport can replace the loaded page dimensions with the current driver's dimensions.
    Config := TLrXMLConfig.Create(nil);
    try
      Config.Filename := UTF8ToSys(Template);
      Keywords := Config.GetValue('LazReport/KeyWords/Value','');
      Result.Code := Config.GetValue(PagePath+'PgSize/Value',Result.Code);
      Width := Config.GetValue(PagePath+'Width/Value',Width);
      Height := Config.GetValue(PagePath+'Height/Value',Height);
      Orientation := GetEnumValue(TypeInfo(TPrinterOrientation),Config.GetValue(PagePath+'Orientation/Value',''));
      if Orientation >= 0 then Result.Orientation := TPrinterOrientation(Orientation);
      if Config.GetValue('LazReport/Pages/PrintToDefault/Value',False) then Units := puTenthsMM
      else Units := puPoints;
    finally Config.Free; end;
  end;
  if Result.Code = 9 then
  begin
    if Result.Orientation in [poLandscape,poReverseLandscape] then
    begin
      Result.Width10 := 2970;
      Result.Height10 := 2100;
    end
    else
    begin
      Result.Width10 := 2100;
      Result.Height10 := 2970;
    end;
  end
  else if Units = puTenthsMM then
  begin
    Result.Width10 := Width;
    Result.Height10 := Height;
  end
  else
  begin
    Result.Width10 := Round(Width * 254 / 72);
    Result.Height10 := Round(Height * 254 / 72);
    if (Result.Code = 256) and (Copy(Keywords,1,Length(ExactPaperPrefix)) = ExactPaperPrefix) then
    begin
      // Exact custom dimensions may lie between two LazReport points. Use the
      // saved size only while the points still match the same paper setting.
      ExactPaper := Copy(Keywords,Length(ExactPaperPrefix)+1,MaxInt);
      Separator := Pos('x',ExactPaper);
      if (Separator > 1)
        and TryStrToInt(Copy(ExactPaper,1,Separator-1),ExactWidth10)
        and TryStrToInt(Copy(ExactPaper,Separator+1,MaxInt),ExactHeight10)
        and (ExactWidth10 > 0) and (ExactWidth10 <= 7000)
        and (ExactHeight10 > 0) and (ExactHeight10 <= 7000)
        and (Round(ExactWidth10 * 72 / 254) = Width)
        and (Round(ExactHeight10 * 72 / 254) = Height) then
      begin
        Result.Width10 := ExactWidth10;
        Result.Height10 := ExactHeight10;
      end;
    end;
  end;
end;

procedure AddChoice(var Choices: TPrinterChoices; const Key, LabelText: string);
var Choice: TPrinterChoice; Index: Integer;
begin
  if LabelText = '' then Exit;
  for Choice in Choices do
    if Choice.Key = Key then Exit;
  Index := Length(Choices);
  SetLength(Choices,Index+1);
  Choices[Index].Key := Key;
  Choices[Index].LabelText := LabelText;
end;

procedure RequireChoice(const Choices: TPrinterChoices; const Key, ErrorText: string);
var Choice: TPrinterChoice;
begin
  for Choice in Choices do
    if Choice.Key = Key then Exit;
  raise Exception.Create(ErrorText);
end;

{$IFDEF WINDOWS}
function ReadPrinterMedia: TPrinterChoices;
const MediaNames = 34; MediaCodes = 35;
type TMediaName = array[0..63] of WideChar;
var Device: TPrinterDevice; Name, Port, Medium: UnicodeString; Names: array of TMediaName; Codes: array of DWORD;
    Count, I, J: Integer;
begin
  Result := nil;
  if Printer.PrinterIndex < 0 then Exit;
  Device := TPrinterDevice(Printer.Printers.Objects[Printer.PrinterIndex]);
  Name := UTF8Decode(Device.Name);
  Port := UTF8Decode(Device.Port);
  Count := DeviceCapabilitiesW(PWideChar(Name),PWideChar(Port),MediaNames,nil,Device.DevModeW);
  if (Count < 1) or (Count > 4096) then Exit;
  if DeviceCapabilitiesW(PWideChar(Name),PWideChar(Port),MediaCodes,nil,Device.DevModeW) <> Count then Exit;
  SetLength(Names,Count);
  SetLength(Codes,Count);
  if DeviceCapabilitiesW(PWideChar(Name),PWideChar(Port),MediaNames,PWideChar(@Names[0]),Device.DevModeW) <> Count then Exit;
  if DeviceCapabilitiesW(PWideChar(Name),PWideChar(Port),MediaCodes,PWideChar(@Codes[0]),Device.DevModeW) <> Count then Exit;
  for I := 0 to Count-1 do
  begin
    J := 0;
    while (J < 64) and (Names[I][J] <> #0) do Inc(J);
    SetString(Medium,PWideChar(@Names[I][0]),J);
    AddChoice(Result,IntToStr(Codes[I]),UTF8Encode(Medium));
  end;
end;

function ReadPrinterTrays: TPrinterChoices;
type TBinName = array[0..23] of WideChar;
var Device: TPrinterDevice; Name, Port, LabelText: UnicodeString;
    Names: array of TBinName; Codes: array of Word;
    Count, I, J: Integer;
begin
  Result := nil;
  if Printer.PrinterIndex < 0 then Exit;
  Device := TPrinterDevice(Printer.Printers.Objects[Printer.PrinterIndex]);
  Name := UTF8Decode(Device.Name);
  Port := UTF8Decode(Device.Port);
  Count := DeviceCapabilitiesW(PWideChar(Name),PWideChar(Port),DC_BINNAMES,nil,Device.DevModeW);
  if (Count < 1) or (Count > 4096) then Exit;
  if DeviceCapabilitiesW(PWideChar(Name),PWideChar(Port),DC_BINS,nil,Device.DevModeW) <> Count then Exit;
  SetLength(Names,Count);
  SetLength(Codes,Count);
  if DeviceCapabilitiesW(PWideChar(Name),PWideChar(Port),DC_BINNAMES,PWideChar(@Names[0]),Device.DevModeW) <> Count then Exit;
  if DeviceCapabilitiesW(PWideChar(Name),PWideChar(Port),DC_BINS,PWideChar(@Codes[0]),Device.DevModeW) <> Count then Exit;
  for I := 0 to Count-1 do
  begin
    J := 0;
    while (J < Length(Names[I])) and (Names[I][J] <> #0) do Inc(J);
    SetString(LabelText,PWideChar(@Names[I][0]),J);
    AddChoice(Result,IntToStr(Codes[I]),UTF8Encode(LabelText));
  end;
end;

function ReadPrinterPapers: TPrinterPapers;
type TPaperName = array[0..63] of WideChar;
var Device: TPrinterDevice; Name, Port, LabelText: UnicodeString;
    Names: array of TPaperName; Sizes: array of TPoint; Codes: array of Word;
    Count, I, N: Integer;
begin
  Result := nil;
  if Printer.PrinterIndex < 0 then Exit;
  Device := TPrinterDevice(Printer.Printers.Objects[Printer.PrinterIndex]);
  Name := UTF8Decode(Device.Name);
  Port := UTF8Decode(Device.Port);
  Count := DeviceCapabilitiesW(PWideChar(Name),PWideChar(Port),DC_PAPERNAMES,nil,Device.DevModeW);
  if (Count <= 0) or (Count > 4096) then Exit;
  if (DeviceCapabilitiesW(PWideChar(Name),PWideChar(Port),DC_PAPERS,nil,Device.DevModeW) <> Count)
    or (DeviceCapabilitiesW(PWideChar(Name),PWideChar(Port),DC_PAPERSIZE,nil,Device.DevModeW) <> Count) then Exit;
  SetLength(Names,Count);
  SetLength(Sizes,Count);
  SetLength(Codes,Count);
  if (DeviceCapabilitiesW(PWideChar(Name),PWideChar(Port),DC_PAPERNAMES,PWideChar(@Names[0]),Device.DevModeW) <> Count)
    or (DeviceCapabilitiesW(PWideChar(Name),PWideChar(Port),DC_PAPERS,PWideChar(@Codes[0]),Device.DevModeW) <> Count)
    or (DeviceCapabilitiesW(PWideChar(Name),PWideChar(Port),DC_PAPERSIZE,PWideChar(@Sizes[0]),Device.DevModeW) <> Count) then Exit;
  for I := 0 to Count-1 do
  begin
    N := 0;
    while (N < 64) and (Names[I][N] <> #0) do Inc(N);
    if (N = 0) or (Sizes[I].X <= 0) or (Sizes[I].Y <= 0) or (Codes[I] = 0) then Continue;
    SetString(LabelText,PWideChar(@Names[I][0]),N);
    N := Length(Result);
    SetLength(Result,N+1);
    Result[N].Key := IntToStr(Codes[I]);
    Result[N].LabelText := Trim(UTF8Encode(LabelText));
    Result[N].Code := Codes[I];
    Result[N].Width10 := Sizes[I].X;
    Result[N].Height10 := Sizes[I].Y;
  end;
end;

procedure ConfigureWindows(const Paper: TChequePaper; const Options: TChequePrintOptions; Custom: Boolean);
var Device: TPrinterDevice; Mode, Accepted: PDeviceModeW; Name: UnicodeString;
    Handle: THandle; PhysicalWidth, PhysicalHeight, Color: Integer; Media: DWORD; DC: HDC;
    Tray: Word; Orientation: SmallInt;
begin
  // Loading a custom template leaves a cached paper rectangle in LCL.
  // Read the real device rectangle after applying the driver settings.
  if Custom or (Options.Paper <> '') then Printer.PaperSize.PaperName := Printer.PaperSize.DefaultPaperName;
  Device := TPrinterDevice(Printer.Printers.Objects[Printer.PrinterIndex]);
  Mode := Device.DevModeW;
  if Mode = nil then raise Exception.Create('無法讀取這台印表機的列印設定。');
  Name := UTF8Decode(Device.Name);
  Orientation := DMORIENT_PORTRAIT;
  if Paper.Orientation in [poLandscape,poReverseLandscape] then Orientation := DMORIENT_LANDSCAPE;
  Mode^.dmFields := Mode^.dmFields or DM_ORIENTATION;
  Mode^.dmOrientation := Orientation;
  Tray := 0;
  if Options.Tray <> '' then
  begin
    RequireChoice(ReadPrinterTrays,Options.Tray,'這台印表機未提供所選紙匣。');
    Tray := StrToInt(Options.Tray);
    Mode^.dmFields := Mode^.dmFields or DM_DEFAULTSOURCE;
    Mode^.dmDefaultSource := SmallInt(Tray);
  end;
  if Custom then
  begin
    PhysicalWidth := Paper.Width10;
    PhysicalHeight := Paper.Height10;
    if Orientation = DMORIENT_LANDSCAPE then
    begin
      PhysicalWidth := Paper.Height10;
      PhysicalHeight := Paper.Width10;
    end;
    // The driver may accept smaller paper for the requested tray than its generic minimum.
    // Verify the exact settings returned by DocumentProperties and the actual device context.
    Mode^.dmFields := (Mode^.dmFields and not DM_FORMNAME) or DM_PAPERSIZE or DM_PAPERWIDTH or DM_PAPERLENGTH;
    Mode^.dmPaperSize := 0;
    Mode^.dmPaperWidth := PhysicalWidth;
    Mode^.dmPaperLength := PhysicalHeight;
  end
  else Mode^.dmFields := Mode^.dmFields and not (DM_PAPERWIDTH or DM_PAPERLENGTH);
  if Options.Paper <> '' then
  begin
    Mode^.dmFields := (Mode^.dmFields and not DM_FORMNAME) or DM_PAPERSIZE or DM_SCALE;
    Mode^.dmPaperSize := SmallInt(Paper.Code);
    Mode^.dmScale := 100;
  end;
  Color := 0;
  if Options.Color = 'color' then Color := DMCOLOR_COLOR;
  if Options.Color = 'mono' then Color := DMCOLOR_MONOCHROME;
  if Color <> 0 then
  begin
    if (Mode^.dmFields and DM_COLOR = 0) then
    begin
      if Color = DMCOLOR_COLOR then raise Exception.Create('這台印表機未提供彩色設定。');
      Color := 0;
    end
    else Mode^.dmColor := Color;
  end;
  Media := 0;
  if Options.Media <> '' then
  begin
    RequireChoice(ReadPrinterMedia,Options.Media,'這台印表機未提供所選紙張類型。');
    Media := StrToDWord(Options.Media);
    Mode^.dmFields := Mode^.dmFields or DM_MEDIATYPE;
    Mode^.dmMediaType := Media;
  end;

  if not WinUtilPrn.OpenPrinterW(PWideChar(Name),@Handle,nil) then RaiseLastOSError;
  try
    GetMem(Accepted,Device.DevModeSize);
    try
      if WinUtilPrn.DocumentPropertiesW(0,Handle,PWideChar(Name),Accepted,Mode,DM_IN_BUFFER or DM_OUT_BUFFER) <> IDOK then
        raise Exception.Create('印表機拒絕所選的紙張或列印設定。');
      if Accepted^.dmSize+Accepted^.dmDriverExtra <> Device.DevModeSize then
        raise Exception.Create('無法確認印表機套用的列印設定。');
      if ((Accepted^.dmFields and DM_ORIENTATION) <> 0) and (Accepted^.dmOrientation <> Orientation) then
        raise Exception.Create('印表機未接受報表的紙張方向。');
      if Custom and ((Accepted^.dmPaperWidth <> PhysicalWidth) or (Accepted^.dmPaperLength <> PhysicalHeight)
        or (Accepted^.dmFields and (DM_PAPERWIDTH or DM_PAPERLENGTH) <> (DM_PAPERWIDTH or DM_PAPERLENGTH))) then
        raise Exception.CreateFmt('印表機未接受報表的自訂紙張 %.1f × %.1f mm。',
          [Paper.Width10/10,Paper.Height10/10]);
      if (Options.Paper <> '') and ((Accepted^.dmFields and DM_SCALE) <> 0)
        and (Accepted^.dmScale <> 100) then
        raise Exception.Create('印表機未接受 100% 列印倍率。請關閉驅動程式的自動調整。');
      if (Color <> 0) and (Accepted^.dmColor <> Color) then raise Exception.Create('印表機拒絕所選的色彩模式。');
      if (Options.Media <> '') and (Accepted^.dmMediaType <> Media) then
        raise Exception.Create('印表機拒絕所選的紙張類型。');
      if (Options.Tray <> '') and (((Accepted^.dmFields and DM_DEFAULTSOURCE) = 0)
        or (Word(Accepted^.dmDefaultSource) <> Tray)) then
        raise Exception.Create('印表機拒絕所選的紙匣。請確認這個紙匣支援目前的紙張尺寸和種類。');
      Move(Accepted^,Mode^,Device.DevModeSize);
      DC := WinUtilPrn.CreateDCW(PWideChar(UnicodeString('WINSPOOL')),PWideChar(Name),nil,Mode);
      if DC=0 then RaiseLastOSError;
      TWinPrinter(Printer).Handle := DC;
    finally FreeMem(Accepted); end;
  finally WinUtilPrn.ClosePrinter(Handle); end;
end;
{$ENDIF}

{$IFDEF LINUX}
type TCupsAccess = class(TCUPSPrinter);

function ReadCupsChoices(const PpdOption, IppOption: string): TPrinterChoices;
var Cups: TCupsAccess; Labels, Names: TStringList; I: Integer;
begin
  Result := nil;
  Cups := TCupsAccess(Printer);
  Labels := TStringList.Create;
  Names := TStringList.Create;
  try
    Cups.EnumPPDChoice(Labels,PpdOption,Names);
    for I := 0 to Names.Count-1 do AddChoice(Result,PpdOption+':'+Names[I],Labels[I]);
    if Length(Result) = 0 then
    begin
      Cups.GetEnumAttributeString(PChar(IppOption+'-supported'),Names);
      for I := 0 to Names.Count-1 do
        AddChoice(Result,IppOption+':'+Names[I],Names[I]);
    end;
  finally
    Names.Free;
    Labels.Free;
  end;
end;

function ReadPrinterMedia: TPrinterChoices;
begin
  Result := ReadCupsChoices('MediaType','media-type');
end;

function ReadPrinterTrays: TPrinterChoices;
begin
  Result := ReadCupsChoices('InputSlot','media-source');
end;

function ReadPrinterPapers: TPrinterPapers;
var Name: string; Sizes: TStrings; PaperRect: TRect; N: Integer;
    SavedOrientation: TPrinterOrientation;
begin
  Result := nil;
  Sizes := Printer.PaperSize.SupportedPapers;
  if Printer.PaperSize.DefaultPapers then Exit;
  SavedOrientation := Printer.Orientation;
  Printer.Orientation := poPortrait;
  try
    for Name in Sizes do
    begin
      PaperRect := Printer.PaperSize.PaperRectOf[Name].PhysicalRect;
      if (PaperRect.Width <= 0) or (PaperRect.Height <= 0) then Continue;
      N := Length(Result);
      SetLength(Result,N+1);
      Result[N].Key := Name;
      Result[N].LabelText := Name;
      Result[N].Width10 := Round(PaperRect.Width * 254 / Printer.XDPI);
      Result[N].Height10 := Round(PaperRect.Height * 254 / Printer.YDPI);
    end;
  finally Printer.Orientation := SavedOrientation; end;
end;

procedure SetCupsChoice(Cups: TCupsAccess; const Choices: TPrinterChoices; const Key, ErrorText: string);
var Separator: Integer;
begin
  RequireChoice(Choices,Key,ErrorText);
  Separator := Pos(':',Key);
  Cups.cupsAddOption(Copy(Key,1,Separator-1),Copy(Key,Separator+1,MaxInt));
end;

procedure ConfigureCups(const Paper: TChequePaper; const Options: TChequePrintOptions; Custom: Boolean);
var Cups: TCupsAccess; Rects: TPaperRect; OptionsList: TStringList;
    Width10, Height10: Integer;
    WidthPt, HeightPt: Double;
begin
  Cups := TCupsAccess(Printer);
  if Custom then
  begin
    Width10 := Paper.Width10;
    Height10 := Paper.Height10;
    if Paper.Orientation in [poLandscape,poReverseLandscape] then
    begin
      Width10 := Paper.Height10;
      Height10 := Paper.Width10;
    end;
    WidthPt := Width10 * 72 / 254;
    HeightPt := Height10 * 72 / 254;
    if (Cups.CupsPPD = nil) or (Cups.CupsPPD^.variable_sizes = 0)
      or (WidthPt < Cups.CupsPPD^.custom_min[0]) or (HeightPt < Cups.CupsPPD^.custom_min[1])
      or (WidthPt > Cups.CupsPPD^.custom_max[0]) or (HeightPt > Cups.CupsPPD^.custom_max[1]) then
      raise Exception.Create('這台印表機未提供這個自訂紙張尺寸。');
    Rects.PhysicalRect := Bounds(0,0,Round(Paper.Width10 * Printer.XDPI / 254),Round(Paper.Height10 * Printer.YDPI / 254));
    Rects.WorkRect := Rects.PhysicalRect;
    Printer.PaperSize.PaperRect := Rects;
  end;
  OptionsList := TStringList.Create;
  try
    if Options.Color <> '' then
    begin
      Cups.GetEnumAttributeString('print-color-mode-supported',OptionsList);
      if Options.Color = 'mono' then
      begin
        if OptionsList.IndexOf('monochrome') >= 0 then Cups.cupsAddOption('print-color-mode','monochrome')
        else if OptionsList.IndexOf('color') >= 0 then raise Exception.Create('這台印表機未提供黑白設定。')
        else Cups.cupsAddOption('print-color-mode','monochrome');
      end
      else if Options.Color = 'color' then
      begin
        if (OptionsList.Count <> 0) and (OptionsList.IndexOf('color') < 0) then
          raise Exception.Create('這台印表機未提供彩色設定。');
        Cups.cupsAddOption('print-color-mode','color');
      end;
    end;
    if Custom then Cups.cupsAddOption('PageSize',Format('Custom.%d.%dx%d.%dmm',
      [Width10 div 10, Width10 mod 10, Height10 div 10, Height10 mod 10]));
    if Options.Paper <> '' then Cups.cupsAddOption('print-scaling','none');
    if Options.Media <> '' then
      SetCupsChoice(Cups,ReadPrinterMedia,Options.Media,'這台印表機未提供所選紙張類型。');
    if Options.Tray <> '' then
      SetCupsChoice(Cups,ReadPrinterTrays,Options.Tray,'這台印表機未提供所選紙匣。');
  finally
    OptionsList.Free;
  end;
end;
{$ENDIF}

function OutputPaper(const LayoutPaper: TChequePaper; const Key: string): TChequePaper;
var Choice: TPrinterPaper;
begin
  Result := LayoutPaper;
  if Key = '' then Exit;
  for Choice in ReadPrinterPapers do
    if Choice.Key = Key then
    begin
      Result.Code := Choice.Code;
      if Result.Orientation in [poLandscape,poReverseLandscape] then
      begin
        Result.Width10 := Choice.Height10;
        Result.Height10 := Choice.Width10;
      end
      else
      begin
        Result.Width10 := Choice.Width10;
        Result.Height10 := Choice.Height10;
      end;
      Exit;
    end;
  raise Exception.Create('這台印表機已無法使用所選的紙張尺寸。請回到預覽重新選擇。');
end;

procedure ConfigureChequePrinter(const Paper: TChequePaper; const Options: TChequePrintOptions);
var Custom: Boolean; I: Integer;
begin
  if (Paper.Width10 <= 0) or (Paper.Height10 <= 0) or (Paper.Width10 > 7000) or (Paper.Height10 > 7000) then
    raise Exception.Create('報表紙張尺寸無效。');
  Printer.Copies := 1;
  Printer.Orientation := Paper.Orientation;
  Custom := True;
  if Options.Paper <> '' then
  begin
    Custom := False;
    {$IFDEF LINUX}Printer.PaperSize.PaperName := Options.Paper;{$ENDIF}
  end
  else if (Paper.Code > 0) and (Paper.Code < 119) then
    for I := 0 to Prn.PaperSizesNum-1 do
      if Prn.PaperSizes[I] = Paper.Code then
      begin
        Printer.PaperSize.PaperName := Prn.PaperNames[I];
        Custom := False;
        Break;
      end;
  {$IFDEF WINDOWS}ConfigureWindows(Paper,Options,Custom);{$ENDIF}
  {$IFDEF LINUX}ConfigureCups(Paper,Options,Custom);{$ENDIF}
end;

procedure CheckPhysicalPaper(const Paper: TChequePaper; const Info: TfrPrnInfo);
begin
  if (Info.ResX <= 0) or (Info.ResY <= 0) or (Info.PPgw <= 0) or (Info.PPgh <= 0)
    or (Abs(Info.PPgw * 254 / Info.ResX - Paper.Width10) > 5)
    or (Abs(Info.PPgh * 254 / Info.ResY - Paper.Height10) > 5) then
    raise Exception.CreateFmt('印表機未接受 %.1f × %.1f mm 的紙張，已取消列印。',[Paper.Width10/10,Paper.Height10/10]);
end;

end.
