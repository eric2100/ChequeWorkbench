unit ReportDesignerZoom;

{$mode objfpc}{$H+}{$codepage utf8}

interface

uses Classes, Types, Controls, Forms, LR_Desgn
  {$IFDEF WINDOWS}, Windows, LMessages{$ENDIF};

type
  TReportDesignerZoom = class
  private
    FDesigner: TfrDesignerForm;
    FPage: TfrDesignerPage;
    FScroll: TScrollBox;
    FWheelRemainder: Integer;
    FOriginalZoomHint: string;
    {$IFDEF WINDOWS}
    FOriginalWindowProc: TWndMethod;
    FLargeReference: HDC;
    FLargeReferenceChecked: Boolean;
    procedure DesignerWindowProc(var Message: TLMessage);
    function PaintZoomed(DC: HDC): Boolean;
    {$ENDIF}
    procedure MouseWheel(Sender: TObject; Shift: TShiftState; WheelDelta: Integer;
      MousePos: TPoint; var Handled: Boolean);
  public
    constructor Create(Designer: TfrDesignerForm);
    destructor Destroy; override;
  end;

implementation

uses Math, LR_Class{$IFDEF WINDOWS}, Printers{$ENDIF};

{$IFDEF WINDOWS}
type
  TDesignerPageAccess = class(TfrDesignerPage)
  public
    procedure PaintAtOriginalScale(const OriginalProc: TWndMethod; DC: HDC);
  end;

procedure TDesignerPageAccess.PaintAtOriginalScale(const OriginalProc: TWndMethod; DC: HDC);
var PaintMessage: TLMPaint; SavedMultiplier, SavedDivisor: Integer;
begin
  SavedMultiplier := FZMul;
  SavedDivisor := FZDiv;
  FZMul := 1;
  FZDiv := 1;
  PaintMessage := Default(TLMPaint);
  PaintMessage.Msg := LM_PAINT;
  PaintMessage.DC := DC;
  try OriginalProc(PLMessage(@PaintMessage)^);
  finally
    FZMul := SavedMultiplier;
    FZDiv := SavedDivisor;
  end;
end;

function TReportDesignerZoom.PaintZoomed(DC: HDC): Boolean;
var
  OriginalWidth, OriginalHeight, DeviceWidth, DeviceHeight, DeviceWidthMm, DeviceHeightMm: Integer;
  Reference, Recording: HDC;
  PrinterName: UnicodeString;
  Drawing: HENHMETAFILE;
  Frame, Destination: TRect;
begin
  Result := False;
  OriginalWidth := FDesigner.Page.PrnInfo.PgW;
  OriginalHeight := FDesigner.Page.PrnInfo.PgH;
  Reference := DC;
  if (OriginalWidth > GetDeviceCaps(DC,HORZRES)) or (OriginalHeight > GetDeviceCaps(DC,VERTRES)) then
  begin
    // Metafile recording is clipped to the reference device. A printer
    // information context provides a larger surface without opening a print job.
    if not FLargeReferenceChecked then
    begin
      FLargeReferenceChecked := True;
      if Printer.Printers.Count <> 0 then
      begin
        PrinterName := UTF8Decode(Printer.PrinterName);
        if PrinterName <> '' then
          FLargeReference := CreateICW(PWideChar(UnicodeString('WINSPOOL')),PWideChar(PrinterName),nil,nil);
      end;
    end;
    if FLargeReference = 0 then Exit;
    Reference := FLargeReference;
  end;
  DeviceWidth := GetDeviceCaps(Reference,HORZRES);
  DeviceHeight := GetDeviceCaps(Reference,VERTRES);
  DeviceWidthMm := GetDeviceCaps(Reference,HORZSIZE);
  DeviceHeightMm := GetDeviceCaps(Reference,VERTSIZE);
  if (OriginalWidth <= 0) or (OriginalHeight <= 0) or (OriginalWidth > DeviceWidth)
    or (OriginalHeight > DeviceHeight) or (DeviceWidthMm <= 0) or (DeviceHeightMm <= 0) then Exit;

  // The metafile frame uses the reference device's physical size, in 0.01 mm.
  Frame := Types.Rect(0,0,MulDiv(OriginalWidth,100*DeviceWidthMm,DeviceWidth),
    MulDiv(OriginalHeight,100*DeviceHeightMm,DeviceHeight));
  Recording := CreateEnhMetaFileW(Reference,nil,@Frame,nil);
  if Recording = 0 then Exit;
  Drawing := 0;
  try
    IntersectClipRect(Recording,0,0,OriginalWidth,OriginalHeight);
    SetStretchBltMode(Recording,HALFTONE);
    SetBrushOrgEx(Recording,0,0,nil);
    try TDesignerPageAccess(FPage).PaintAtOriginalScale(FOriginalWindowProc,Recording);
    finally Drawing := CloseEnhMetaFile(Recording); end;
    if Drawing = 0 then Exit;
    Destination := FPage.ClientRect;
    Result := PlayEnhMetaFile(DC,Drawing,Destination);
  finally
    if Drawing <> 0 then DeleteEnhMetaFile(Drawing);
  end;
end;

procedure TReportDesignerZoom.DesignerWindowProc(var Message: TLMessage);
var Paint: ^TLMPaint; PaintInfo: TPaintStruct; DC, OriginalDC: HDC;
begin
  if (Message.Msg <> LM_PAINT) or not Assigned(FDesigner.Page) or (FDesigner.Page is TfrPageDialog)
    or (FPage.Width <= FDesigner.Page.PrnInfo.PgW) or not FPage.HandleAllocated then
  begin
    FOriginalWindowProc(Message);
    Exit;
  end;
  Paint := Pointer(@Message);
  OriginalDC := Paint^.DC;
  DC := OriginalDC;
  if DC = 0 then DC := BeginPaint(FPage.Handle,PaintInfo);
  if DC = 0 then Exit;
  try
    if not PaintZoomed(DC) then
    begin
      Paint^.DC := DC;
      try FOriginalWindowProc(Message);
      finally Paint^.DC := OriginalDC; end;
    end;
  finally
    if OriginalDC = 0 then EndPaint(FPage.Handle,PaintInfo);
  end;
end;
{$ENDIF}

constructor TReportDesignerZoom.Create(Designer: TfrDesignerForm);
var Index: Integer;
begin
  inherited Create;
  FDesigner := Designer;
  FScroll := Designer.ScrollBox1;
  for Index := 0 to FScroll.ControlCount-1 do
    if FScroll.Controls[Index] is TfrDesignerPage then
    begin
      FPage := TfrDesignerPage(FScroll.Controls[Index]);
      Break;
    end;
  if not Assigned(FPage) then Exit;

  FOriginalZoomHint := Designer.btnZ.Hint;
  Designer.btnZ.Hint := '100%／200%。按住 Ctrl 滾動滾輪可逐級縮放。';
  FPage.AddHandlerOnMouseWheel(@MouseWheel);
  FScroll.AddHandlerOnMouseWheel(@MouseWheel);
  {$IFDEF WINDOWS}
  FOriginalWindowProc := FPage.WindowProc;
  FPage.WindowProc := @DesignerWindowProc;
  {$ENDIF}
end;

destructor TReportDesignerZoom.Destroy;
begin
  if Assigned(FPage) then
  begin
    {$IFDEF WINDOWS}
    FPage.WindowProc := FOriginalWindowProc;
    {$ENDIF}
    FPage.RemoveHandlerOnMouseWheel(@MouseWheel);
    FScroll.RemoveHandlerOnMouseWheel(@MouseWheel);
    FDesigner.btnZ.Hint := FOriginalZoomHint;
  end;
  {$IFDEF WINDOWS}
  if FLargeReference <> 0 then DeleteDC(FLargeReference);
  {$ENDIF}
  inherited Destroy;
end;

procedure TReportDesignerZoom.MouseWheel(Sender: TObject; Shift: TShiftState;
  WheelDelta: Integer; MousePos: TPoint; var Handled: Boolean);
const
  WheelNotch = 120;
  ZoomLevels: array[0..11] of Integer = (50, 60, 75, 90, 100, 110, 125, 150, 175, 200, 250, 300);
var
  Steps, Index, CurrentIndex, CurrentPercent, NextPercent: Integer;
  ScreenPoint, PagePoint, NewScreenPoint: TPoint;
  XFraction, YFraction: Double;
begin
  if not Assigned(FDesigner.Page) or (FDesigner.Page is TfrPageDialog) or (WheelDelta = 0)
    or (Shift*[ssAlt,ssShift,ssLeft,ssMiddle,ssRight] <> []) then Exit;
  Handled := True;
  if not (ssCtrl in Shift) then
  begin
    FWheelRemainder := 0;
    FScroll.VertScrollBar.Position := FScroll.VertScrollBar.Position
      - Round(WheelDelta * FScroll.Scale96ToForm(48) / WheelNotch);
    Exit;
  end;

  Inc(FWheelRemainder,WheelDelta);
  Steps := FWheelRemainder div WheelNotch;
  FWheelRemainder := FWheelRemainder mod WheelNotch;
  if (Steps = 0) or (FDesigner.Page.PrnInfo.PgW <= 0) or (FPage.Width <= 0) or (FPage.Height <= 0) then Exit;
  CurrentPercent := Round(100.0 * FPage.Width / FDesigner.Page.PrnInfo.PgW);
  CurrentIndex := Low(ZoomLevels);
  for Index := Low(ZoomLevels)+1 to High(ZoomLevels) do
    if Abs(ZoomLevels[Index]-CurrentPercent) < Abs(ZoomLevels[CurrentIndex]-CurrentPercent) then
      CurrentIndex := Index;
  Index := EnsureRange(CurrentIndex+Steps,Low(ZoomLevels),High(ZoomLevels));
  if Index = CurrentIndex then Exit;
  NextPercent := ZoomLevels[Index];

  ScreenPoint := TControl(Sender).ClientToScreen(MousePos);
  PagePoint := FPage.ScreenToClient(ScreenPoint);
  XFraction := EnsureRange(PagePoint.X / FPage.Width,0.0,1.0);
  YFraction := EnsureRange(PagePoint.Y / FPage.Height,0.0,1.0);
  FPage.Zoom(NextPercent,100);
  FDesigner.btnZ.Down := NextPercent = 200;
  // Recalculate the native scroll ranges before restoring the point under the mouse.
  FScroll.AutoScroll := False;
  FScroll.AutoScroll := True;
  NewScreenPoint := FPage.ClientToScreen(Types.Point(Round(XFraction*FPage.Width),Round(YFraction*FPage.Height)));
  FScroll.HorzScrollBar.Position := FScroll.HorzScrollBar.Position + NewScreenPoint.X-ScreenPoint.X;
  FScroll.VertScrollBar.Position := FScroll.VertScrollBar.Position + NewScreenPoint.Y-ScreenPoint.Y;
end;

end.
