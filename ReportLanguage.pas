unit ReportLanguage;

{$mode objfpc}{$H+}{$codepage utf8}

interface

procedure UseTraditionalChinese;

implementation

uses Classes, SysUtils, Windows, Translations;

{$R ReportLanguage.rc}

procedure TranslateEmbedded(const UnitName, ResourceName: string);
var
  Stream: TResourceStream;
  Catalog: TPOFile;
begin
  Stream := TResourceStream.Create(HInstance, ResourceName, RT_RCDATA);
  try
    Catalog := TPOFile.Create(Stream);
    try
      if not TranslateUnitResourceStrings(UnitName, Catalog) then
        raise Exception.CreateFmt('無法載入 %s 的繁體中文介面。',[UnitName]);
    finally
      Catalog.Free;
    end;
  finally
    Stream.Free;
  end;
end;

procedure UseTraditionalChinese;
begin
  TranslateEmbedded('LR_Const','LAZREPORT_ZHTW');
  TranslateEmbedded('LCLStrConsts','LCL_ZHTW');
end;

end.
