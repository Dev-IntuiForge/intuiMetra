unit uFrmAdmin;

interface

uses
  uTableFunctions,

  Windows, Messages, SysUtils, Variants, Classes, Graphics, Controls, Forms,
  Dialogs, cxGraphics, cxLookAndFeels, cxLookAndFeelPainters, Menus,
  dxSkinsCore, dxSkinBlack, dxSkinBlue, dxSkinCaramel, dxSkinCoffee,
  dxSkinDarkRoom, dxSkinDarkSide, dxSkinFoggy, dxSkinGlassOceans,
  dxSkiniMaginary, dxSkinLilian, dxSkinLiquidSky, dxSkinLondonLiquidSky,
  dxSkinMcSkin, dxSkinMoneyTwins, dxSkinOffice2007Black, dxSkinOffice2007Blue,
  dxSkinOffice2007Green, dxSkinOffice2007Pink, dxSkinOffice2007Silver,
  dxSkinOffice2010Black, dxSkinOffice2010Blue, dxSkinOffice2010Silver,
  dxSkinPumpkin, dxSkinSeven, dxSkinSharp, dxSkinSilver, dxSkinSpringTime,
  dxSkinStardust, dxSkinSummer2008, dxSkinsDefaultPainters, dxSkinValentine,
  dxSkinXmas2008Blue, StdCtrls, cxButtons, ComCtrls, cxControls, cxContainer,
  cxEdit, cxListView, cxLabel, dxSkinBlueprint, dxSkinDevExpressDarkStyle,
  dxSkinDevExpressStyle, dxSkinHighContrast, dxSkinSevenClassic,
  dxSkinSharpPlus, dxSkinTheAsphaltWorld, dxSkinVS2010, dxSkinWhiteprint,
  siComp, siLngLnk, PrjConst;

type
  TfrmAdmin = class(TForm)
    butDeleteTables: TcxButton;
    butTruncateTables: TcxButton;
    ListViewTableStatus: TcxListView;
    labelTableStatus: TcxLabel;
    butExit: TcxButton;
    siLangLinked_frmAdmin: TsiLangLinked;
    procedure butDeleteTablesClick(Sender: TObject);
    procedure butTruncateTablesClick(Sender: TObject);
    procedure FormShow(Sender: TObject);
  private
    { Private declarations }
    procedure UpdateTableStatus();
    procedure AddTableStatus(strTablename: string);
  public
    { Public declarations }

  end;                                                                                

var
  frmAdmin: TfrmAdmin;

implementation

{$R *.dfm}

uses uFrmDatastore;

procedure TfrmAdmin.butDeleteTablesClick(Sender: TObject);
begin
  DropAllTables();
  ShowMessage('All tables dropped.');
  UpdateTableStatus();
end;

procedure TfrmAdmin.butTruncateTablesClick(Sender: TObject);
begin
  TruncateAllTables();
  ShowMessage('All tables truncated.');
  UpdateTableStatus();
end;

procedure TfrmAdmin.FormShow(Sender: TObject);
begin
  UpdateTableStatus();
end;

procedure TfrmAdmin.UpdateTableStatus();
begin
  ListViewTableStatus.Items.Clear;

  AddTableStatus('datastorelog');
  AddTableStatus('lastupdate');
  AddTableStatus('rp8customers');
  AddTableStatus('rp8employees');
  AddTableStatus('rp8inventorydepartments');
  AddTableStatus('rp8inventoryitems');
  AddTableStatus('rp8inventorypricelevels');                                
  AddTableStatus('rp8inventoryqtys');
  AddTableStatus('rp8inventoryvendors');
  AddTableStatus('rp8invoiceitem');
  AddTableStatus('rp8invoices');
  AddTableStatus('rp8invoicetenders');
  AddTableStatus('rp8memoitems');
  AddTableStatus('rp8memos');
  AddTableStatus('rp8movementnoteitems');
  AddTableStatus('rp8movementnotes');
  AddTableStatus('rp8movementorderitems');                                                     
  AddTableStatus('rp8movementorders');
  AddTableStatus('rp8poitems');
  AddTableStatus('rp8pos');
  AddTableStatus('rp8slipitems');
  AddTableStatus('rp8slips');
  AddTableStatus('rp8sodeposits');
  AddTableStatus('rp8sohistory');
  AddTableStatus('rp8soitems');
  AddTableStatus('rp8sos');
  AddTableStatus('rp8sublocdefs');
  AddTableStatus('rp8sublocs');
  AddTableStatus('rp8toitems');
  AddTableStatus('rp8tos');
  AddTableStatus('rp8voucheritems');
  AddTableStatus('rp8vouchersasn');
  AddTableStatus('rp8vouchersformer');
  AddTableStatus('rp8voucherspending');
  AddTableStatus(SStores13);

end;

procedure TfrmAdmin.AddTableStatus(strTablename: string);
var
  ListItem: TListItem;
begin
  ListItem := ListViewTableStatus.Items.Add;
  ListItem.Caption := strTablename;

  if TableExists(strTablename) then
  begin
    ListItem.SubItems.Add(SBuilt);
  end
  else
  begin
    ListItem.SubItems.Add(SNotBuilt);
  end;

end;

end.
