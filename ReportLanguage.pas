unit ReportLanguage;

{$mode objfpc}{$H+}{$codepage utf8}

interface

procedure UseTraditionalChinese;

implementation

uses Classes, SysUtils, Translations
  {$IFDEF WINDOWS}, Windows{$ENDIF};

{$IFDEF WINDOWS}
{$R ReportLanguage.rc}
{$ENDIF}

procedure TranslateCatalog(const UnitName, ResourceName, FileName: string);
var
  Stream: TStream;
  Catalog: TPOFile;
begin
  {$IFDEF WINDOWS}
  Stream := TResourceStream.Create(HInstance, ResourceName, RT_RCDATA);
  {$ELSE}
  Stream := TFileStream.Create(ExtractFilePath(ParamStr(0))+'languages'+PathDelim+FileName,
    fmOpenRead or fmShareDenyNone);
  {$ENDIF}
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
  TranslateCatalog('LR_Const','LAZREPORT_ZHTW','lr_const.zh_TW.po');
  TranslateCatalog('LCLStrConsts','LCL_ZHTW','lclstrconsts.zh_TW.po');
end;

end.
