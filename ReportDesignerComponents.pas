unit ReportDesignerComponents;

{$mode objfpc}{$H+}{$codepage utf8}

interface

uses Classes, Controls, ExtCtrls, Menus, StdCtrls, LR_Class, LR_Desgn;

type
  TDesignerFieldName = function(View: TfrView): string;
  TDesignerScanToggle = procedure(Shown: Boolean) of object;

  TReportDesignerComponents = class
  private
    FDesigner: TfrDesignerForm;
    FMenu: TMenuItem;
    FPanelMenu: TMenuItem;
    FPanel: TPanel;
    FFields: TListBox;
    FInspector: TfrObjectInspector;
    FInspectorPicker: TComboBox;
    FPaper, FPosition, FSize: TLabel;
    FEditPosition, FLeftAlign, FTopAlign, FHorizontalSpace, FVerticalSpace: TButton;
    FFieldName: TDesignerFieldName;
    FScanToggle: TDesignerScanToggle;
    FUpdating: Boolean;
    FPanelStarted: Boolean;
    procedure AddCommand(const Caption: string; Handler: TNotifyEvent; Key: TShortCut = 0);
    procedure BuildPanel;
    procedure UpdatePanel(Sender: TObject; var Done: Boolean);
    procedure TogglePanel(Sender: TObject);
    procedure SelectField(Sender: TObject; User: Boolean);
    procedure FieldMouseUp(Sender: TObject; Button: TMouseButton; Shift: TShiftState; X, Y: Integer);
    procedure SelectFieldAt(Index: Integer; FocusCanvas: Boolean);
    procedure RevealField(View: TfrView; Surface: TfrDesignerPage);
    procedure DesignerKeyDown(Sender: TObject; var Key: Word; Shift: TShiftState);
    function NudgeSelection(Key: Word; Shift: TShiftState): Boolean;
    procedure FitPage(Sender: TObject);
    procedure ToggleScan(Sender: TObject);
    function NameForView(View: TfrView): string;
    function DesignerPage: TfrDesignerPage;
    function SelectedComponents: TFPList;
    procedure EditGeometry(Sender: TObject);
    procedure AlignLeft(Sender: TObject);
    procedure AlignTop(Sender: TObject);
    procedure AlignStarts(Horizontal: Boolean);
    procedure MatchWidth(Sender: TObject);
    procedure MatchHeight(Sender: TObject);
    procedure SpaceHorizontally(Sender: TObject);
    procedure SpaceVertically(Sender: TObject);
    procedure MatchSize(Horizontal: Boolean);
    procedure SpaceEvenly(Horizontal: Boolean);
    procedure RefreshDesigner;
  public
    constructor Create(Designer: TfrDesignerForm; FieldName: TDesignerFieldName = nil;
      ScanToggle: TDesignerScanToggle = nil);
    destructor Destroy; override;
  end;

implementation

uses {$IFDEF WINDOWS}Windows,{$ENDIF} SysUtils, Math, Types, Forms, Dialogs, LCLType, Graphics,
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
    procedure StepValue(Sender: TObject; var Key: Word; Shift: TShiftState);
    procedure ApplyClick(Sender: TObject);
  public
    constructor CreateFor(AOwnerForm: TfrDesignerForm; View: TfrView; const Paper: TChequePaper;
      const FieldName: string);
  end;

const
  DimensionNames: array[TDimension] of string = ('距左側', '距上緣', '寬度', '高度');
  LockForDimension: array[TDimension] of TlrRestriction =
    (lrrDontMove, lrrDontMove, lrrDontSize, lrrDontSize);

constructor TComponentGeometryForm.CreateFor(AOwnerForm: TfrDesignerForm; View: TfrView;
  const Paper: TChequePaper; const FieldName: string);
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

  Heading := AddLabel(FieldName,16,14);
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
      Tag := Ord(Dimension);
      Hint := '用 ↑、↓ 微調數值，按住 Shift 可一次調整 10 格。';
      ShowHint := True;
      OnKeyDown := @StepValue;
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

function TryReadMillimetres(const Text: string; out Value: Double): Boolean;
begin
  Result := TryStrToFloat(Trim(Text),Value) and not IsNan(Value) and
    not IsInfinite(Value) and (Abs(Value) <= 10000);
end;

procedure TComponentGeometryForm.StepValue(Sender: TObject; var Key: Word; Shift: TShiftState);
var
  Edit: TEdit;
  Dimension: TDimension;
  Millimetres: Double;
  Coordinate, Step: Integer;
begin
  if not (Key in [VK_UP,VK_DOWN]) or (Shift * [ssCtrl,ssAlt] <> []) then Exit;
  Edit := TEdit(Sender);
  if Edit.ReadOnly then Exit;
  Dimension := TDimension(Edit.Tag);
  if ssShift in Shift then Step := 10 else Step := 1;
  if Key = VK_DOWN then Step := -Step;
  Key := 0;
  if not TryReadMillimetres(Edit.Text,Millimetres) then
  begin
    FStatus.Caption := Format('請輸入有效的%s（mm）。',[DimensionNames[Dimension]]);
    Exit;
  end;
  Coordinate := Round(Millimetres * FScales[Dimension]) + Step;
  if Dimension in [dmWidth,dmHeight] then Coordinate := Max(1,Coordinate);
  Edit.Text := FormatFloat('0.00',Coordinate / FScales[Dimension]);
  FStatus.Caption := '';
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
    if not TryReadMillimetres(Input,Millimetres) then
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


constructor TReportDesignerComponents.Create(Designer: TfrDesignerForm; FieldName: TDesignerFieldName;
  ScanToggle: TDesignerScanToggle);
begin
  inherited Create;
  FDesigner := Designer;
  FFieldName := FieldName;
  FScanToggle := ScanToggle;
  FMenu := TMenuItem.Create(Designer.MainMenu1);
  FMenu.Caption := '元件';
  Designer.MainMenu1.Items.Insert(Designer.EditMenu.MenuIndex+1,FMenu);
  AddCommand('精確定位與旋轉…',@EditGeometry,ShortCut(VK_P,[ssCtrl,ssShift]));
  AddCommand('-',nil);
  FPanelMenu := TMenuItem.Create(FMenu);
  FPanelMenu.Caption := '顯示欄位面板';
  FPanelMenu.Checked := True;
  FPanelMenu.ShortCut := ShortCut(VK_L,[ssCtrl,ssAlt]);
  FPanelMenu.OnClick := @TogglePanel;
  FMenu.Add(FPanelMenu);
  AddCommand('-',nil);
  AddCommand('統一為最大寬度',@MatchWidth);
  AddCommand('統一為最大高度',@MatchHeight);
  AddCommand('水平等間距',@SpaceHorizontally);
  AddCommand('垂直等間距',@SpaceVertically);
  BuildPanel;
  Application.AddOnKeyDownBeforeHandler(@DesignerKeyDown,True);
  Application.AddOnIdleHandler(@UpdatePanel,False);
end;

destructor TReportDesignerComponents.Destroy;
begin
  Application.RemoveOnIdleHandler(@UpdatePanel);
  Application.RemoveOnKeyDownBeforeHandler(@DesignerKeyDown);
  FPanel.Free;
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

procedure TReportDesignerComponents.BuildPanel;
var
  Header, Tools: TPanel;
  Heading: TLabel;
  Scan: TCheckBox;
  Index, Child: Integer;

  function S(Value: Integer): Integer;
  begin
    Result := FDesigner.Scale96ToForm(Value);
  end;

  function AddLabel(Parent: TWinControl; Left, Top, Width: Integer; const Caption: string): TLabel;
  begin
    Result := TLabel.Create(Parent);
    Result.Parent := Parent;
    Result.AutoSize := False;
    Result.SetBounds(S(Left),S(Top),S(Width),S(22));
    Result.Caption := Caption;
  end;

  function AddButton(const Caption: string; Left, Top, Width: Integer; Handler: TNotifyEvent): TButton;
  begin
    Result := TButton.Create(Tools);
    Result.Parent := Tools;
    Result.SetBounds(S(Left),S(Top),S(Width),S(31));
    Result.Caption := Caption;
    Result.OnClick := Handler;
  end;

begin
  FPanel := TPanel.Create(FDesigner.panTab);
  FPanel.Parent := FDesigner.panTab;
  FPanel.Align := alLeft;
  FPanel.Width := S(254);
  FPanel.BorderWidth := S(12);
  FPanel.BevelOuter := bvNone;
  FPanel.Caption := '';

  Header := TPanel.Create(FPanel);
  Header.Parent := FPanel;
  Header.Align := alTop;
  Header.Height := S(54);
  Header.BevelOuter := bvNone;
  Heading := AddLabel(Header,0,0,228,'欄位');
  Heading.Font.Style := [fsBold];
  FPaper := AddLabel(Header,0,26,228,'');

  FFields := TListBox.Create(FPanel);
  FFields.Parent := FPanel;
  FFields.Top := Header.Height;
  FFields.Align := alTop;
  FFields.Height := S(176);
  FFields.AccessibleName := '報表欄位清單';
  FFields.Hint := '方向鍵移動欄位，Shift 加快，Alt 調整大小。用 Ctrl+↑ 或 Ctrl+↓ 切換欄位。';
  FFields.ShowHint := True;
  FFields.OnSelectionChange := @SelectField;
  FFields.OnMouseUp := @FieldMouseUp;
  FFields.OnDblClick := @EditGeometry;

  Tools := TPanel.Create(FPanel);
  Tools.Parent := FPanel;
  Tools.Top := FFields.Top + FFields.Height;
  Tools.Align := alTop;
  Tools.Height := S(196);
  Tools.BevelOuter := bvNone;
  FPosition := AddLabel(Tools,0,9,228,'選取欄位後顯示位置');
  FSize := AddLabel(Tools,0,30,228,'');
  FEditPosition := AddButton('精確定位…',0,54,228,@EditGeometry);
  FLeftAlign := AddButton('靠左對齊',0,92,110,@AlignLeft);
  FTopAlign := AddButton('靠上對齊',118,92,110,@AlignTop);
  FHorizontalSpace := AddButton('水平等間距',0,129,110,@SpaceHorizontally);
  FVerticalSpace := AddButton('垂直等間距',118,129,110,@SpaceVertically);
  AddButton('符合視窗',0,166,110,@FitPage);
  if Assigned(FScanToggle) then
  begin
    Scan := TCheckBox.Create(Tools);
    Scan.Parent := Tools;
    Scan.SetBounds(S(118),S(169),S(110),S(25));
    Scan.Caption := '顯示底圖';
    Scan.Checked := True;
    Scan.OnChange := @ToggleScan;
  end;

  for Index := 0 to FDesigner.ComponentCount-1 do
    if FDesigner.Components[Index] is TfrObjectInspector then
    begin
      FInspector := TfrObjectInspector(FDesigner.Components[Index]);
      for Child := 0 to FInspector.ControlCount-1 do
        if FInspector.Controls[Child] is TComboBox then
        begin
          FInspectorPicker := TComboBox(FInspector.Controls[Child]);
          Exit;
        end;
    end;
end;

function TReportDesignerComponents.NameForView(View: TfrView): string;
begin
  if Assigned(FFieldName) then Result := FFieldName(View) else Result := View.Name;
  if Result = '' then Result := View.Name;
end;

function TReportDesignerComponents.DesignerPage: TfrDesignerPage;
var Index: Integer;
begin
  for Index := 0 to FDesigner.ScrollBox1.ControlCount-1 do
    if FDesigner.ScrollBox1.Controls[Index] is TfrDesignerPage then
      Exit(TfrDesignerPage(FDesigner.ScrollBox1.Controls[Index]));
  Result := nil;
end;

function IsEditableDesignView(View: TfrView): Boolean;
begin
  Result := (View.Typ <> gtBand) and (View.DesignOptions = []);
end;

procedure TReportDesignerComponents.UpdatePanel(Sender: TObject; var Done: Boolean);
var
  Items: TFPList;
  View, Selected: TfrView;
  Index, Count: Integer;
  Changed: Boolean;
  Paper: TChequePaper;
  ScaleX, ScaleY: Double;
begin
  if FUpdating or not FPanel.Visible or not FDesigner.Visible or not Assigned(CurReport) or
    not (FDesigner.Page is TfrPageReport) then Exit;
  if not FPanelStarted then
  begin
    FPanelStarted := True;
    if Assigned(FInspector) then FInspector.Visible := False;
  end;
  FUpdating := True;
  Items := TFPList.Create;
  try
    Count := 0;
    Selected := nil;
    for Index := 0 to FDesigner.Page.Objects.Count-1 do
    begin
      View := TfrView(FDesigner.Page.Objects[Index]);
      if not IsEditableDesignView(View) then Continue;
      Items.Add(View);
      if View.Selected then
      begin
        Inc(Count);
        Selected := View;
      end;
    end;
    Changed := Items.Count <> FFields.Count;
    if not Changed then
      for Index := 0 to Items.Count-1 do
        if (FFields.Items.Objects[Index] <> TObject(Items[Index])) or
          (FFields.Items[Index] <> NameForView(TfrView(Items[Index]))) then
        begin
          Changed := True;
          Break;
        end;
    if Changed then
    begin
      FFields.Items.BeginUpdate;
      try
        FFields.Clear;
        for Index := 0 to Items.Count-1 do
          FFields.Items.AddObject(NameForView(TfrView(Items[Index])),TObject(Items[Index]));
      finally
        FFields.Items.EndUpdate;
      end;
    end;
    if Count = 1 then FFields.ItemIndex := FFields.Items.IndexOfObject(Selected)
    else FFields.ItemIndex := -1;
    Paper := ReportPaper(FDesigner.Page,'',CurReport.KeyWords);
    FPaper.Caption := Format('%g × %g mm',[Paper.Width10/10,Paper.Height10/10]);
    FEditPosition.Enabled := (Count = 1) and not (lrrDontModify in Selected.Restrictions);
    FLeftAlign.Enabled := Count >= 2;
    FTopAlign.Enabled := Count >= 2;
    FHorizontalSpace.Enabled := Count >= 3;
    FVerticalSpace.Enabled := Count >= 3;
    FSize.Caption := '';
    if (Count = 1) and (FDesigner.Page.PrnInfo.PgW > 0) and (FDesigner.Page.PrnInfo.PgH > 0) then
    begin
      ScaleX := Paper.Width10/(10.0*FDesigner.Page.PrnInfo.PgW);
      ScaleY := Paper.Height10/(10.0*FDesigner.Page.PrnInfo.PgH);
      FPosition.Caption := Format('左 %.2f   上 %.2f mm',[Selected.x*ScaleX,Selected.y*ScaleY]);
      FSize.Caption := Format('寬 %.2f   高 %.2f mm',[Selected.dx*ScaleX,Selected.dy*ScaleY]);
    end
    else if Count > 1 then FPosition.Caption := Format('已選取 %d 個欄位',[Count])
    else FPosition.Caption := '選取欄位後顯示位置';
  finally
    Items.Free;
    FUpdating := False;
  end;
end;

procedure TReportDesignerComponents.TogglePanel(Sender: TObject);
begin
  FPanel.Visible := not FPanel.Visible;
  FPanelMenu.Checked := FPanel.Visible;
  if FPanel.Visible and FFields.CanFocus then FFields.SetFocus;
end;

procedure TReportDesignerComponents.SelectField(Sender: TObject; User: Boolean);
begin
  if User then SelectFieldAt(FFields.ItemIndex,False);
end;

procedure TReportDesignerComponents.FieldMouseUp(Sender: TObject; Button: TMouseButton;
  Shift: TShiftState; X, Y: Integer);
begin
  if Button = mbLeft then SelectFieldAt(FFields.ItemAtPos(Point(X,Y),True),True);
end;

procedure TReportDesignerComponents.SelectFieldAt(Index: Integer; FocusCanvas: Boolean);
var
  View: TfrView;
  Surface: TfrDesignerPage;
begin
  if FUpdating or not Assigned(FInspectorPicker) or (Index < 0) or (Index >= FFields.Count) or
    not (FDesigner.Page is TfrPageReport) then Exit;
  View := TfrView(FFields.Items.Objects[Index]);
  if FDesigner.Page.Objects.IndexOf(View) < 0 then Exit;
  // Use the existing selector so LazReport keeps its selection count and property inspector in sync.
  FInspector.Select(View);
  FInspectorPicker.ItemIndex := FInspectorPicker.Items.IndexOfObject(View);
  FInspector.cboxObjListOnChanged(FInspectorPicker);
  Surface := DesignerPage;
  if Assigned(Surface) then
  begin
    Surface.GetMultipleSelected;
    RevealField(View,Surface);
    Surface.Invalidate;
    if FocusCanvas then
    begin
      if Surface.CanFocus then Surface.SetFocus
      else FDesigner.ActiveControl := nil;
    end;
  end;
  FDesigner.UpdateStatus;
end;

procedure TReportDesignerComponents.RevealField(View: TfrView; Surface: TfrDesignerPage);
var
  Scroll: TScrollBox;
  Origin: TPoint;
  ScaleX, ScaleY: Double;
  Margin, Left, Top, Right, Bottom: Integer;

  function Offset(First, Last, Limit: Integer): Integer;
  begin
    if (First < Margin) or (Last-First > Limit-2*Margin) then Exit(First-Margin);
    Result := Max(0,Last+Margin-Limit);
  end;

begin
  if (FDesigner.Page.PrnInfo.PgW <= 0) or (FDesigner.Page.PrnInfo.PgH <= 0) then Exit;
  Scroll := FDesigner.ScrollBox1;
  Origin := Scroll.ScreenToClient(Surface.ClientToScreen(Point(0,0)));
  ScaleX := Surface.Width / FDesigner.Page.PrnInfo.PgW;
  ScaleY := Surface.Height / FDesigner.Page.PrnInfo.PgH;
  Margin := FDesigner.Scale96ToForm(12);
  Left := Origin.X + Round(View.x * ScaleX);
  Top := Origin.Y + Round(View.y * ScaleY);
  Right := Origin.X + Round((View.x + View.dx) * ScaleX);
  Bottom := Origin.Y + Round((View.y + View.dy) * ScaleY);
  Scroll.HorzScrollBar.Position := Scroll.HorzScrollBar.Position + Offset(Left,Right,Scroll.ClientWidth);
  Scroll.VertScrollBar.Position := Scroll.VertScrollBar.Position + Offset(Top,Bottom,Scroll.ClientHeight);
end;

procedure TReportDesignerComponents.DesignerKeyDown(Sender: TObject; var Key: Word; Shift: TShiftState);
var
  Control: TControl;
  Index: Integer;
begin
  if not (Key in [VK_UP,VK_DOWN,VK_LEFT,VK_RIGHT,VK_Z,VK_Y,VK_RETURN,VK_DELETE]) or
    not (Sender is TControl) then Exit;
  Control := TControl(Sender);
  if GetParentForm(Control,False) <> FDesigner then Exit;
  if Control = FDesigner then Control := FDesigner.ActiveControl;
  if Assigned(Control) and (Control <> DesignerPage) and (Control <> FDesigner.ScrollBox1) and
    not FPanel.ContainsControl(Control) then Exit;

  {$IFDEF WINDOWS}
  // A Windows key message can omit modifiers held during a remote session.
  if Windows.GetAsyncKeyState(VK_SHIFT) < 0 then Include(Shift,ssShift);
  if Windows.GetAsyncKeyState(VK_MENU) < 0 then Include(Shift,ssAlt);
  if Windows.GetAsyncKeyState(VK_CONTROL) < 0 then Include(Shift,ssCtrl);
  {$ENDIF}
  if Control = FFields then
  begin
    if Key = VK_RETURN then
    begin
      Key := 0;
      if FEditPosition.Enabled then EditGeometry(FFields);
      Exit;
    end;
    if Key = VK_DELETE then
    begin
      Key := 0;
      Exit;
    end;
    if (Shift * [ssCtrl,ssShift,ssAlt] = [ssCtrl]) and (Key in [VK_UP,VK_DOWN]) then
    begin
      Index := FFields.ItemIndex;
      if Key = VK_UP then Dec(Index) else Inc(Index);
      SelectFieldAt(Index,False);
      Key := 0;
      Exit;
    end;
  end;

  if (ssCtrl in Shift) and not (ssAlt in Shift) and (Key in [VK_Z,VK_Y]) then
  begin
    if (Key = VK_Y) or (ssShift in Shift) then FDesigner.edtRedo.Execute
    else FDesigner.edtUndo.Execute;
    Key := 0;
  end
  else if (Key in [VK_UP,VK_DOWN,VK_LEFT,VK_RIGHT]) and not (ssCtrl in Shift) and
    NudgeSelection(Key,Shift) then
    Key := 0;
end;

function TReportDesignerComponents.NudgeSelection(Key: Word; Shift: TShiftState): Boolean;
var
  Selected: TFPList;
  View: TfrView;
  Surface: TfrDesignerPage;
  Index, Step, DeltaX, DeltaY: Integer;
  Resize, Changed: Boolean;
  Locked: TlrRestrictions;

  function CanChange(Component: TfrView): Boolean;
  begin
    if Component.Restrictions * Locked <> [] then Exit(False);
    Result := not Resize or ((DeltaX <> 0) and (Component.dx + DeltaX > 0)) or
      ((DeltaY <> 0) and (Component.dy + DeltaY > 0));
  end;

begin
  Selected := SelectedComponents;
  try
    Result := Selected.Count > 0;
    if not Result then Exit;
    Resize := ssAlt in Shift;
    if Resize then Locked := [lrrDontModify,lrrDontSize] else Locked := [lrrDontModify,lrrDontMove];
    if ssShift in Shift then Step := 10 else Step := 1;
    DeltaX := 0;
    DeltaY := 0;
    case Key of
      VK_LEFT: DeltaX := -Step;
      VK_RIGHT: DeltaX := Step;
      VK_UP: DeltaY := -Step;
      VK_DOWN: DeltaY := Step;
    end;
    Changed := False;
    for Index := 0 to Selected.Count-1 do
      if CanChange(TfrView(Selected[Index])) then
      begin
        Changed := True;
        Break;
      end;
    if not Changed then Exit;
    FDesigner.BeforeChange;
    for Index := 0 to Selected.Count-1 do
    begin
      View := TfrView(Selected[Index]);
      if not CanChange(View) then Continue;
      if Resize then
        View.SetBounds(View.x,View.y,View.dx+DeltaX,View.dy+DeltaY)
      else
        View.SetBounds(View.x+DeltaX,View.y+DeltaY,View.dx,View.dy);
    end;
    RefreshDesigner;
    Surface := DesignerPage;
    if Assigned(Surface) and (Selected.Count = 1) then RevealField(TfrView(Selected[0]),Surface);
  finally
    Selected.Free;
  end;
end;

procedure TReportDesignerComponents.FitPage(Sender: TObject);
var Surface: TfrDesignerPage; Percent, Margin: Integer;
begin
  Surface := DesignerPage;
  if not Assigned(Surface) or not (FDesigner.Page is TfrPageReport) or
    (FDesigner.Page.PrnInfo.PgW <= 0) or (FDesigner.Page.PrnInfo.PgH <= 0) then Exit;
  Margin := FDesigner.Scale96ToForm(40);
  with FDesigner.ScrollBox1 do
    Percent := EnsureRange(Floor(100*Min((ClientWidth-Margin)/FDesigner.Page.PrnInfo.PgW,
      (ClientHeight-Margin)/FDesigner.Page.PrnInfo.PgH)),10,200);
  Surface.Zoom(Percent,100);
  FDesigner.btnZ.Down := Percent = 200;
  with FDesigner.ScrollBox1 do
  begin
    AutoScroll := False;
    AutoScroll := True;
    HorzScrollBar.Position := 0;
    VertScrollBar.Position := 0;
  end;
end;

procedure TReportDesignerComponents.ToggleScan(Sender: TObject);
var Surface: TfrDesignerPage;
begin
  FScanToggle(TCheckBox(Sender).Checked);
  Surface := DesignerPage;
  if Assigned(Surface) then Surface.Invalidate;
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
    if View.Selected and IsEditableDesignView(View) then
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

  Dialog := TComponentGeometryForm.CreateFor(FDesigner,View,Paper,NameForView(View));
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

procedure TReportDesignerComponents.AlignStarts(Horizontal: Boolean);
var Selected: TFPList; View: TfrView; Index, Start: Integer; Changed: Boolean;
begin
  Selected := SelectedComponents;
  try
    if Selected.Count < 2 then Exit;
    Start := AxisStart(TfrView(Selected[0]),Horizontal);
    for Index := 1 to Selected.Count-1 do
      Start := Min(Start,AxisStart(TfrView(Selected[Index]),Horizontal));
    Changed := False;
    for Index := 0 to Selected.Count-1 do
    begin
      View := TfrView(Selected[Index]);
      if AxisStart(View,Horizontal) = Start then Continue;
      if View.Restrictions * [lrrDontModify,lrrDontMove] <> [] then
      begin
        MessageDlg('選取範圍內有鎖定位置的元件。請取消選取該元件後再試。',mtInformation,[mbOK],0);
        Exit;
      end;
      Changed := True;
    end;
    if not Changed then Exit;
    FDesigner.BeforeChange;
    for Index := 0 to Selected.Count-1 do
    begin
      View := TfrView(Selected[Index]);
      if Horizontal then View.x := Start else View.y := Start;
    end;
    RefreshDesigner;
  finally
    Selected.Free;
  end;
end;

procedure TReportDesignerComponents.AlignLeft(Sender: TObject);
begin
  AlignStarts(True);
end;

procedure TReportDesignerComponents.AlignTop(Sender: TObject);
begin
  AlignStarts(False);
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
