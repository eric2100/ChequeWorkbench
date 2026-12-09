unit ReportDesignerComponents;

{$mode objfpc}{$H+}{$codepage utf8}

interface

uses Classes, Menus, LR_Class, LR_Desgn;

type
  TReportDesignerComponents = class
  private
    FDesigner: TfrDesignerForm;
    FMenu: TMenuItem;
    procedure AddCommand(const Caption: string; Handler: TNotifyEvent; Key: TShortCut = 0);
    function SelectedComponents: TFPList;
    procedure EditGeometry(Sender: TObject);
    procedure MatchWidth(Sender: TObject);
    procedure MatchHeight(Sender: TObject);
    procedure SpaceHorizontally(Sender: TObject);
    procedure SpaceVertically(Sender: TObject);
    procedure MatchSize(Horizontal: Boolean);
    procedure SpaceEvenly(Horizontal: Boolean);
    procedure RefreshDesigner;
  public
    constructor Create(Designer: TfrDesignerForm);
    destructor Destroy; override;
  end;

implementation

uses SysUtils, Math, Controls, Forms, StdCtrls, Dialogs, LCLType, Graphics,
  ChequePrinter;

type
  TDimension = (dmLeft, dmTop, dmWidth, dmHeight);
  TGeometry = array[TDimension] of Integer;

  TComponentGeometryForm = class(TForm)
  private
    FEdits: array[TDimension] of TEdit;
    FScales: array[TDimension] of Double;
    FAngle: TComboBox;
    FStatus: TLabel;
    FValues: TGeometry;
    procedure ApplyClick(Sender: TObject);
  public
    constructor CreateFor(AOwnerForm: TfrDesignerForm; View: TfrView; const Paper: TChequePaper);
  end;

const
  DimensionNames: array[TDimension] of string = ('距左側', '距上緣', '寬度', '高度');
  LockForDimension: array[TDimension] of TlrRestriction =
    (lrrDontMove, lrrDontMove, lrrDontSize, lrrDontSize);

constructor TComponentGeometryForm.CreateFor(AOwnerForm: TfrDesignerForm; View: TfrView;
  const Paper: TChequePaper);
var
  Dimension: TDimension;
  FieldLabel, Heading: TLabel;
  ApplyButton, CancelButton: TButton;
  LeftPos, TopPos: Integer;

  function AddLabel(const Value: string; X, Y: Integer): TLabel;
  begin
    Result := TLabel.Create(Self);
    Result.Parent := Self;
    Result.Caption := Value;
    Result.SetBounds(X,Y,0,0);
  end;

begin
  inherited CreateNew(AOwnerForm);
  Caption := '精確定位';
  BorderStyle := bsDialog;
  BorderIcons := [biSystemMenu];
  Position := poOwnerFormCenter;
  ClientWidth := 352;
  ClientHeight := 246;

  Heading := AddLabel(View.Name,16,14);
  Heading.AutoSize := False;
  Heading.Width := 320;
  Heading.Height := 22;
  Heading.Font.Style := [fsBold];
  Heading.ShowHint := True;
  Heading.Hint := View.Name;

  FScales[dmLeft] := AOwnerForm.Page.PrnInfo.PgW * 10.0 / Paper.Width10;
  FScales[dmTop] := AOwnerForm.Page.PrnInfo.PgH * 10.0 / Paper.Height10;
  FScales[dmWidth] := FScales[dmLeft];
  FScales[dmHeight] := FScales[dmTop];
  FValues[dmLeft] := View.x;
  FValues[dmTop] := View.y;
  FValues[dmWidth] := View.dx;
  FValues[dmHeight] := View.dy;

  for Dimension := Low(TDimension) to High(TDimension) do
  begin
    LeftPos := 16 + (Ord(Dimension) mod 2) * 164;
    TopPos := 46 + (Ord(Dimension) div 2) * 52;
    FieldLabel := AddLabel(Format('%s（mm）',[DimensionNames[Dimension]]),LeftPos,TopPos);
    FEdits[Dimension] := TEdit.Create(Self);
    with FEdits[Dimension] do
    begin
      Parent := Self;
      SetBounds(LeftPos,TopPos+17,156,24);
      Text := FormatFloat('0.00',FValues[Dimension] / FScales[Dimension]);
      ReadOnly := LockForDimension[Dimension] in View.Restrictions;
      AccessibleName := FieldLabel.Caption;
    end;
    FieldLabel.FocusControl := FEdits[Dimension];
  end;

  if View is TfrCustomMemoView then
  begin
    FieldLabel := AddLabel('文字方向',16,159);
    FAngle := TComboBox.Create(Self);
    FAngle.Parent := Self;
    FAngle.SetBounds(96,153,240,26);
    FAngle.Style := csDropDownList;
    FAngle.Items.Add('水平（0°）');
    FAngle.Items.Add('旋轉 90°');
    FAngle.ItemIndex := Ord(TfrCustomMemoView(View).Angle <> 0);
    FAngle.AccessibleName := FieldLabel.Caption;
    FieldLabel.FocusControl := FAngle;
  end
  else
    ClientHeight := 211;

  FStatus := AddLabel('',16,ClientHeight-65);
  FStatus.Font.Color := clMaroon;

  ApplyButton := TButton.Create(Self);
  ApplyButton.Parent := Self;
  ApplyButton.Caption := '套用';
  ApplyButton.Default := True;
  ApplyButton.SetBounds(174,ClientHeight-46,76,30);
  ApplyButton.OnClick := @ApplyClick;

  CancelButton := TButton.Create(Self);
  CancelButton.Parent := Self;
  CancelButton.Caption := '取消';
  CancelButton.Cancel := True;
  CancelButton.ModalResult := mrCancel;
  CancelButton.SetBounds(260,ClientHeight-46,76,30);

  ActiveControl := FEdits[dmLeft];
  AutoScale;
end;

procedure TComponentGeometryForm.ApplyClick(Sender: TObject);
var
  Dimension: TDimension;
  Millimetres: Double;
  Coordinate: Integer;
  Input: string;
  Values: TGeometry;
begin
  FStatus.Caption := '';
  Values := FValues;
  for Dimension := Low(TDimension) to High(TDimension) do
  begin
    if FEdits[Dimension].ReadOnly then Continue;
    Input := Trim(FEdits[Dimension].Text);
    if Input = FormatFloat('0.00',FValues[Dimension] / FScales[Dimension]) then Continue;
    if not TryStrToFloat(Input,Millimetres) or IsNan(Millimetres) or IsInfinite(Millimetres)
      or (Abs(Millimetres) > 10000) then
      FStatus.Caption := Format('請輸入有效的%s（mm）。',[DimensionNames[Dimension]])
    else
    begin
      Coordinate := Round(Millimetres * FScales[Dimension]);
      if (Dimension in [dmWidth,dmHeight]) and (Coordinate <= 0) then
        FStatus.Caption := Format('%s必須大於 0，並達到可儲存的最小尺寸。',[DimensionNames[Dimension]])
      else
        Values[Dimension] := Coordinate;
    end;
    if FStatus.Caption <> '' then
    begin
      FEdits[Dimension].SetFocus;
      FEdits[Dimension].SelectAll;
      Exit;
    end;
  end;
  FValues := Values;
  ModalResult := mrOk;
end;


constructor TReportDesignerComponents.Create(Designer: TfrDesignerForm);
begin
  inherited Create;
  FDesigner := Designer;
  FMenu := TMenuItem.Create(Designer.MainMenu1);
  FMenu.Caption := '元件';
  Designer.MainMenu1.Items.Insert(Designer.EditMenu.MenuIndex+1,FMenu);
  AddCommand('精確定位與旋轉…',@EditGeometry,ShortCut(VK_P,[ssCtrl,ssShift]));
  AddCommand('-',nil);
  AddCommand('統一為最大寬度',@MatchWidth);
  AddCommand('統一為最大高度',@MatchHeight);
  AddCommand('水平等間距',@SpaceHorizontally);
  AddCommand('垂直等間距',@SpaceVertically);
end;

destructor TReportDesignerComponents.Destroy;
begin
  FMenu.Free;
  inherited Destroy;
end;

procedure TReportDesignerComponents.AddCommand(const Caption: string; Handler: TNotifyEvent;
  Key: TShortCut);
var Item: TMenuItem;
begin
  Item := TMenuItem.Create(FMenu);
  Item.Caption := Caption;
  Item.ShortCut := Key;
  Item.OnClick := Handler;
  FMenu.Add(Item);
end;

function TReportDesignerComponents.SelectedComponents: TFPList;
var
  Index: Integer;
  View: TfrView;
begin
  Result := TFPList.Create;
  if not (FDesigner.Page is TfrPageReport) then Exit;

  for Index := 0 to FDesigner.Page.Objects.Count-1 do
  begin
    View := TfrView(FDesigner.Page.Objects[Index]);
    if View.Selected and (View.Typ <> gtBand) and (View.DesignOptions = []) then
      Result.Add(View);
  end;
end;

procedure TReportDesignerComponents.EditGeometry(Sender: TObject);
var
  Selected: TFPList;
  View: TfrView;
  Dialog: TComponentGeometryForm;
  Values: TGeometry;
  Angle: Byte;
  RotateText: Boolean;
  Paper: TChequePaper;
begin
  Selected := SelectedComponents;
  try
    if Selected.Count <> 1 then
    begin
      MessageDlg('請選取一個報表元件，再設定位置、尺寸或文字方向。',mtInformation,[mbOK],0);
      Exit;
    end;
    View := TfrView(Selected[0]);
  finally
    Selected.Free;
  end;
  if lrrDontModify in View.Restrictions then
  begin
    MessageDlg('這個元件已鎖定，無法調整。',mtInformation,[mbOK],0);
    Exit;
  end;
  if Assigned(CurReport) then Paper := ReportPaper(FDesigner.Page,'',CurReport.KeyWords)
  else Paper := ReportPaper(FDesigner.Page,'');
  if (Paper.Width10 <= 0) or (Paper.Height10 <= 0) or
    (FDesigner.Page.PrnInfo.PgW <= 0) or (FDesigner.Page.PrnInfo.PgH <= 0) then
  begin
    MessageDlg('讀不到有效的紙張尺寸，請先檢查報表的紙張設定。',mtWarning,[mbOK],0);
    Exit;
  end;

  Dialog := TComponentGeometryForm.CreateFor(FDesigner,View,Paper);
  try
    if Dialog.ShowModal <> mrOk then Exit;
    Values := Dialog.FValues;
    Angle := 0;
    RotateText := False;
    if Assigned(Dialog.FAngle) then
    begin
      Angle := Dialog.FAngle.ItemIndex * 90;
      RotateText := TfrCustomMemoView(View).Angle <> Angle;
    end;
    if not RotateText and (View.x = Values[dmLeft]) and (View.y = Values[dmTop]) and
      (View.dx = Values[dmWidth]) and (View.dy = Values[dmHeight]) then Exit;

    FDesigner.BeforeChange;
    View.BeginUpdate;
    try
      View.SetBounds(Values[dmLeft],Values[dmTop],Values[dmWidth],Values[dmHeight]);
      if RotateText then TfrCustomMemoView(View).Angle := Angle;
    finally
      View.EndUpdate;
    end;
    RefreshDesigner;
  finally
    Dialog.Free;
  end;
end;

procedure TReportDesignerComponents.RefreshDesigner;
var Index: Integer;
begin
  for Index := 0 to FDesigner.ScrollBox1.ControlCount-1 do
    if FDesigner.ScrollBox1.Controls[Index] is TfrDesignerPage then
    begin
      TfrDesignerPage(FDesigner.ScrollBox1.Controls[Index]).GetMultipleSelected;
      Break;
    end;
  FDesigner.Modified := True;
  FDesigner.AfterChange;
  FDesigner.UpdateStatus;
end;

function AxisSize(View: TfrView; Horizontal: Boolean): Integer;
begin
  if Horizontal then Result := View.dx else Result := View.dy;
end;

function AxisStart(View: TfrView; Horizontal: Boolean): Integer;
begin
  if Horizontal then Result := View.x else Result := View.y;
end;

procedure TReportDesignerComponents.MatchSize(Horizontal: Boolean);
var
  Selected: TFPList;
  View: TfrView;
  Index, Largest: Integer;
  Changed: Boolean;
begin
  Selected := SelectedComponents;
  try
    if Selected.Count < 2 then
    begin
      MessageDlg('請選取至少兩個報表元件，再統一尺寸。',mtInformation,[mbOK],0);
      Exit;
    end;
    Largest := AxisSize(TfrView(Selected[0]),Horizontal);
    for Index := 1 to Selected.Count-1 do
      Largest := Max(Largest,AxisSize(TfrView(Selected[Index]),Horizontal));
    Changed := False;
    for Index := 0 to Selected.Count-1 do
    begin
      View := TfrView(Selected[Index]);
      if AxisSize(View,Horizontal) = Largest then Continue;
      if View.Restrictions * [lrrDontModify,lrrDontSize] <> [] then
      begin
        MessageDlg('選取範圍內有鎖定尺寸的元件。請取消選取該元件後再試。',mtInformation,[mbOK],0);
        Exit;
      end;
      Changed := True;
    end;
    if not Changed then Exit;

    FDesigner.BeforeChange;
    for Index := 0 to Selected.Count-1 do
    begin
      View := TfrView(Selected[Index]);
      if AxisSize(View,Horizontal) = Largest then Continue;
      if Horizontal then View.dx := Largest else View.dy := Largest;
    end;
    RefreshDesigner;
  finally
    Selected.Free;
  end;
end;

function CompareHorizontal(Left,Right: Pointer): Integer;
begin
  Result := CompareValue(TfrView(Left).x,TfrView(Right).x);
end;

function CompareVertical(Left,Right: Pointer): Integer;
begin
  Result := CompareValue(TfrView(Left).y,TfrView(Right).y);
end;

procedure TReportDesignerComponents.SpaceEvenly(Horizontal: Boolean);
var
  Selected: TFPList;
  View: TfrView;
  Index, TotalGap, Origin, LastStart, Widths: Integer;
  NewPositions: array of Integer;
  Changed: Boolean;
begin
  Selected := SelectedComponents;
  try
    if Selected.Count < 3 then
    begin
      MessageDlg('請選取至少三個報表元件，再設定等間距。',mtInformation,[mbOK],0);
      Exit;
    end;
    if Horizontal then Selected.Sort(@CompareHorizontal)
    else Selected.Sort(@CompareVertical);

    View := TfrView(Selected[0]);
    Origin := AxisStart(View,Horizontal) + AxisSize(View,Horizontal);
    LastStart := AxisStart(TfrView(Selected[Selected.Count-1]),Horizontal);
    TotalGap := LastStart-Origin;
    for Index := 1 to Selected.Count-2 do
      Dec(TotalGap,AxisSize(TfrView(Selected[Index]),Horizontal));
    if TotalGap < 0 then
    begin
      MessageDlg('最外側的元件之間空間不足，請先拉開一點距離。',mtInformation,[mbOK],0);
      Exit;
    end;

    SetLength(NewPositions,Selected.Count-2);
    Changed := False;
    Widths := 0;
    for Index := 1 to Selected.Count-2 do
    begin
      View := TfrView(Selected[Index]);
      NewPositions[Index-1] := Origin+Widths+Round(Int64(TotalGap)*Index/(Selected.Count-1));
      Inc(Widths,AxisSize(View,Horizontal));
      if NewPositions[Index-1] = AxisStart(View,Horizontal) then Continue;
      if View.Restrictions * [lrrDontModify,lrrDontMove] <> [] then
      begin
        MessageDlg('選取範圍內有鎖定位置的元件。請取消選取該元件後再試。',mtInformation,[mbOK],0);
        Exit;
      end;
      Changed := True;
    end;

    if not Changed then Exit;
    FDesigner.BeforeChange;
    for Index := 1 to Selected.Count-2 do
    begin
      View := TfrView(Selected[Index]);
      if Horizontal then View.x := NewPositions[Index-1] else View.y := NewPositions[Index-1];
    end;
    RefreshDesigner;
  finally
    Selected.Free;
  end;
end;

procedure TReportDesignerComponents.MatchWidth(Sender: TObject);
begin
  MatchSize(True);
end;

procedure TReportDesignerComponents.MatchHeight(Sender: TObject);
begin
  MatchSize(False);
end;

procedure TReportDesignerComponents.SpaceHorizontally(Sender: TObject);
begin
  SpaceEvenly(True);
end;

procedure TReportDesignerComponents.SpaceVertically(Sender: TObject);
begin
  SpaceEvenly(False);
end;

end.
