unit uFrmSettings;

interface

uses
  uEdition,

  Windows, Messages, SysUtils, Variants, Classes, Graphics, Controls, Forms,
  Dialogs, cxGraphics, cxControls, cxLookAndFeels, cxLookAndFeelPainters,
  cxContainer, cxEdit, dxSkinsCore, dxSkinBlack, dxSkinBlue, dxSkinCaramel,
  dxSkinCoffee, dxSkinDarkRoom, dxSkinDarkSide, dxSkinFoggy, dxSkinGlassOceans,
  dxSkiniMaginary, dxSkinLilian, dxSkinLiquidSky, dxSkinLondonLiquidSky,
  dxSkinMcSkin, dxSkinMoneyTwins, dxSkinOffice2007Black, dxSkinOffice2007Blue,
  dxSkinOffice2007Green, dxSkinOffice2007Pink, dxSkinOffice2007Silver,
  dxSkinOffice2010Black, dxSkinOffice2010Blue, dxSkinOffice2010Silver,
  dxSkinPumpkin, dxSkinSeven, dxSkinSharp, dxSkinSilver, dxSkinSpringTime,
  dxSkinStardust, dxSkinSummer2008, dxSkinsDefaultPainters, dxSkinValentine,
  dxSkinXmas2008Blue, cxGroupBox, cxCheckBox, cxMaskEdit, cxSpinEdit,
  cxTextEdit, cxLabel, cxCheckListBox, Menus, StdCtrls, cxButtons, ComCtrls,
  ShlObj, cxShellCommon, cxDropDownEdit, cxShellComboBox, dxSkinBlueprint,
  dxSkinDevExpressDarkStyle, dxSkinDevExpressStyle, dxSkinHighContrast,
  dxSkinSevenClassic, dxSkinSharpPlus, dxSkinTheAsphaltWorld, dxSkinVS2010,
  dxSkinWhiteprint, PrjConst, dxSkinOffice2013White, dxSkinMetropolis, dxSkinMetropolisDark, dxSkinOffice2013DarkGray,
  dxSkinOffice2013LightGray, dxSkinVisualStudio2013Blue, dxSkinVisualStudio2013Dark, dxSkinVisualStudio2013Light;

type
  TfrmSettings = class(TForm)
    gbMainSettings: TcxGroupBox;
    gbButtons: TcxGroupBox;
    labelRproPath: TcxLabel;
    labelDaysToUpdate: TcxLabel;
    seDaysToUpdate: TcxSpinEdit;
    labelSubId: TcxLabel;
    labelSubName: TcxLabel;
    seSubNo: TcxSpinEdit;
    teSubName: TcxTextEdit;
    clbAreas: TcxCheckListBox;
    cxLabel1: TcxLabel;
    butSave: TcxButton;
    butCancel: TcxButton;
    shellCBRpro8Path: TcxShellComboBox;
    labelWriteAfter: TcxLabel;
    seWriteAfter: TcxSpinEdit;
    checkAutoSubNo: TcxCheckBox;
    bAreasReverse: TcxButton;
    bAreasUntickAll: TcxButton;
    bAreasSelectAll: TcxButton;
    seLogDays: TcxSpinEdit;
    labelLogDays: TcxLabel;
    cbDbMaint: TcxCheckBox;
    cbRunDeltaQty: TcxCheckBox;
    seWorkstation: TcxSpinEdit;
    labelWorkstation: TcxLabel;
    cbInvnDailyQtyAutoPrune: TcxCheckBox;
    seInvnDailyQtyPruneDays: TcxSpinEdit;
    lblInvnDailyQtyPruneDays: TcxLabel;
    procedure FormShow(Sender: TObject);
    procedure butSaveClick(Sender: TObject);
    procedure cxCheckBox1PropertiesChange(Sender: TObject);
    procedure bAreasSelectAllClick(Sender: TObject);
    procedure bAreasUntickAllClick(Sender: TObject);
    procedure bAreasReverseClick(Sender: TObject);
    procedure cbInvnDailyQtyAutoPrunePropertiesChange(Sender: TObject);
  private
    { Private declarations }
    procedure SaveSettings();

    // Quick Validity Checkers
    function ValidateRproPath(strRpro8Path: string): boolean;
    procedure SelectAreas(bChecked: boolean);
    procedure ReverseAreas();

    procedure SetupEditionLimitations();

    procedure RefreshInvnDailyQty();
  public
    { Public declarations }
    procedure PopulateSettings();
  end;

var
  frmSettings: TfrmSettings;

implementation

{$R *.dfm}

uses uFrmDatastore;

procedure TfrmSettings.SaveSettings();
begin
  if ValidateRproPath(shellCBRpro8Path.AbsolutePath) = false then
  begin
    ShowMessage(SRetailPro8PathIsInvalidIg);
    shellCBRpro8Path.AbsolutePath := frmDatastore.Settings.Rpro8Path;
  end
  else frmDatastore.Settings.Rpro8Path      := shellCBRpro8Path.AbsolutePath;

  frmDatastore.Settings.WS                  := seWorkstation.Value;

  frmDatastore.Settings.DaysToUpdate        := seDaysToUpdate.Value;
  frmDatastore.Settings.SubID               := seSubNo.Value;
  frmDatastore.Settings.SubName             := teSubName.Text;
  frmDatastore.Settings.UseRproSubId        := checkAutoSubNo.Checked;

  //frmDatastore.Settings.IncludePreferences  := clbAreas.Items[0].Checked;
  frmDatastore.Settings.IncludeInventory    := clbAreas.Items[1].Checked;
  frmDatastore.Settings.IncludeCustomers    := clbAreas.Items[2].Checked;
  frmDatastore.Settings.IncludeInvoices     := clbAreas.Items[3].Checked;
  frmDatastore.Settings.IncludePOs          := clbAreas.Items[4].Checked;
  frmDatastore.Settings.IncludeSalesOrders  := clbAreas.Items[5].Checked;
  frmDatastore.Settings.IncludeVouchers     := clbAreas.Items[6].Checked;
  frmDatastore.Settings.IncludeMemos        := clbAreas.Items[7].Checked;
  frmDatastore.Settings.IncludeSlips        := clbAreas.Items[8].Checked;
  frmDatastore.Settings.IncludeMoveNotes    := clbAreas.Items[9].Checked;
  frmDatastore.Settings.IncludeMoveOrders   := clbAreas.Items[10].Checked;
  frmDatastore.Settings.IncludeTOs          := clbAreas.Items[11].Checked;
  frmDatastore.Settings.IncludeSubLocs      := clbAreas.Items[12].Checked;

  frmDatastore.Settings.RecordWriteCutoff   := seWriteAfter.Value;

  frmDatastore.Settings.LogDays             := seLogDays.Value;

  frmDatastore.Settings.AlwaysRunDbMaint    := cbDBMaint.Checked;

  frmDatastore.Settings.AlwaysRunDeltaQtyUpdate := cbRunDeltaQty.Checked;

  frmDatastore.Settings.InvnDailyQtyAutoPrune := cbInvnDailyQtyAutoPrune.Checked;
  frmDatastore.Settings.InvnDailyQtyPruneDays := seInvnDailyQtyPruneDays.Value;

  frmDatastore.Settings.WriteSettings();
end;

procedure TfrmSettings.bAreasReverseClick(Sender: TObject);
begin
  ReverseAreas();
end;

procedure TfrmSettings.bAreasSelectAllClick(Sender: TObject);
begin
  SelectAreas(true);
end;

procedure TfrmSettings.bAreasUntickAllClick(Sender: TObject);
begin
  SelectAreas(false);
end;

procedure TfrmSettings.butSaveClick(Sender: TObject);
begin
  SaveSettings();
end;

procedure TfrmSettings.cbInvnDailyQtyAutoPrunePropertiesChange(Sender: TObject);
begin
  RefreshInvnDailyQty();
end;

procedure TfrmSettings.cxCheckBox1PropertiesChange(Sender: TObject);
begin
  if checkAutoSubNo.Checked then
  begin
    seSubNo.Enabled := false;
  end
  else
  begin
    seSubNo.Enabled := true;
  end;
end;

procedure TfrmSettings.FormShow(Sender: TObject);
begin
  PopulateSettings();
end;

procedure TfrmSettings.PopulateSettings();
begin
  // Checkbox IDs:
  // 0 - Properties
  // 1 - Inventory
  // 2 - Customers
  // 3 - Invoices
  // 4 - Purchase Orders
  // 5 - Sales Orders
  // 6 - Vouchers
  // 7 - Memos
  // 8 - Slips
  // 9 - Movement Notes
  // 10 - Movement Orders
  // 11 - Transfer Orders
  // 12 - SubLocs

  shellCBRpro8Path.AbsolutePath   := frmDatastore.Settings.Rpro8Path;
  seWorkstation.Value             := frmDatastore.Settings.WS;
  seDaysToUpdate.Value            := frmDatastore.Settings.DaysToUpdate;
  seSubNo.Value                   := frmDatastore.Settings.SubID;
  teSubName.Text                  := frmDatastore.Settings.SubName;
  checkAutoSubNo.Checked          := frmDatastore.Settings.UseRproSubId;
  //seWriteAfter.Value              := frmDatastore.Settings.

  //clbAreas.Items[0].Checked       := frmDatastore.Settings.IncludePreferences;
  clbAreas.Items[1].Checked       := frmDatastore.Settings.IncludeInventory;
  clbAreas.Items[2].Checked       := frmDatastore.Settings.IncludeCustomers;
  clbAreas.Items[3].Checked       := frmDatastore.Settings.IncludeInvoices;
  clbAreas.Items[4].Checked       := frmDatastore.Settings.IncludePOs;
  clbAreas.Items[5].Checked       := frmDatastore.Settings.IncludeSalesOrders;
  clbAreas.Items[6].Checked       := frmDatastore.Settings.IncludeVouchers;
  clbAreas.Items[7].Checked       := frmDatastore.Settings.IncludeMemos;
  clbAreas.Items[8].Checked       := frmDatastore.Settings.IncludeSlips;
  clbAreas.Items[9].Checked       := frmDatastore.Settings.IncludeMoveNotes;
  clbAreas.Items[10].Checked      := frmDatastore.Settings.IncludeMoveOrders;
  clbAreas.Items[11].Checked      := frmDatastore.Settings.IncludeTOs;
  clbAreas.Items[12].Checked      := frmDatastore.Settings.IncludeSubLocs;

  seWriteAfter.Value              := frmDatastore.Settings.RecordWriteCutoff;

  seLogDays.Value                 := frmDatastore.Settings.LogDays;

  cbDBMaint.Checked               := frmDatastore.Settings.AlwaysRunDbMaint;
  cbRunDeltaQty.Checked           := frmDatastore.Settings.AlwaysRunDeltaQtyUpdate;

  cbInvnDailyQtyAutoPrune.Checked := frmDatastore.Settings.InvnDailyQtyAutoPrune;
  seInvnDailyQtyPruneDays.Value   := frmDatastore.Settings.InvnDailyQtyPruneDays;

  SetupEditionLimitations();
  RefreshInvnDailyQty();
end;

procedure TfrmSettings.SetupEditionLimitations();
begin
  if frmDatastore.Settings.Edition = deSingleSub then
  begin
    seSubNo.Enabled := false;
    teSubName.Enabled := false;
    checkAutoSubNo.Enabled := false;
  end
  else if frmDatastore.Settings.Edition = deMultiSub then
  begin
    seSubNo.Enabled := true;
    teSubName.Enabled := true;
    checkAutoSubNo.Enabled := true;
  end;
end;

function TfrmSettings.ValidateRproPath(strRpro8Path: string): boolean;
begin
  Result := FileExists(strRpro8Path + '\Rpro8.exe');
end;

procedure TfrmSettings.SelectAreas(bChecked: boolean);
var
  i: Integer;
begin
  for i := 1 to clbAreas.Count - 1 do
  begin
    clbAreas.Items[i].Checked := bChecked;
  end;
end;

procedure TfrmSettings.ReverseAreas();
var
  i: Integer;
begin
  for i := 1 to clbAreas.Count - 1 do
  begin
    clbAreas.Items[i].Checked := not clbAreas.Items[i].Checked;
  end;
end;

procedure TfrmSettings.RefreshInvnDailyQty();
begin
  lblInvnDailyQtyPruneDays.Enabled := cbInvnDailyQtyAutoPrune.Checked;
  seInvnDailyQtyPruneDays.Enabled  := cbInvnDailyQtyAutoPrune.Checked;
end;

end.
