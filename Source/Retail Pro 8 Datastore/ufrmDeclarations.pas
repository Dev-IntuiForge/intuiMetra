unit ufrmDeclarations;

interface

uses
  Windows, Messages, SysUtils, Variants, Classes, Graphics, Controls, Forms,
  Dialogs, DB, ABSMain, typinfo;

type
  TfrmDeclarations = class(TForm)
    dbDefaults: TABSDatabase;
    tPrivateLabel: TABSTable;
    dsPL: TDataSource;
    qClearActivePL: TABSQuery;
    procedure FormCreate(Sender: TObject);
  private
    { Private declarations }
  public
    { Public declarations }
  end;


 Function GetFQName: String;
Procedure SetEditionsList;
Procedure SetAppsList;
Procedure SetModulesList;
Function SubscriptionExpiry(FromDate: TDateTime): TDatetime;

Function GetMyFlexqueryName: String;

var
  frmDeclarations: TfrmDeclarations;

  PrivateLabelID: Integer;

  slEditions, slApps, slModules: TStringList;
  slLicensedEditions, slLicensedApps, slLicensedModules: TStringList;





implementation

{$R *.dfm}

Function  GetFQName: String;
begin
   Result := 'Flexquery';
   with frmdeclarations do
   begin
     tPrivateLabel.locate('PrivateLabelID', PrivateLabelID, []);
     Result := tPrivateLabel.FieldByName('Name').AsString;
     //Set PL as active
     if not tPrivateLabel.FieldByName('Active').asBoolean then
     begin
       //Clear all Active flags
       qClearActivePL.ExecSQL;
       //set Active Flag
       with tPrivateLabel do
       begin
         locate('PrivateLabelID', PrivateLabelID, []); //ensure the correct record is edited
         Edit;
         FieldByName('Active').asBoolean := True;
         Post;
       end;
     end;




   end;

end;

Function  GetMyFlexQueryName: String;
begin
   Result := 'My Flexquery';
   with frmdeclarations do
   begin
     tPrivateLabel.locate('PrivateLabelID', PrivateLabelID, []);
     Result := tPrivateLabel.FieldByName('PLMyFlexQueryName').AsString;
   end;

end;


Procedure SetEditionsList;
Begin
  if not assigned( slEditions) then
    slEditions := TStringList.Create;
  slEditions.Clear;
  slEditions.Add('Viewer');
  slEditions.Add('Viewer Plus');
  slEditions.Add('Standard');
  slEditions.Add('Professional');

End;

Procedure SetAppsList;
Begin
  if not assigned(slApps) then
  slApps := TStringList.Create;
  slApps.Clear;
  slApps.Add('Retail Pro 9');
  slApps.Add('Retail Pro 8');
  slApps.Add('Navision');
  slApps.Add('Stadis');
  slApps.Add('Counterpoint');
  slApps.Add('Quickbooks');
  slApps.Add('AccPac');
  slApps.Add('Manage Engine');
  slApps.Add('Asterisk');

End;

Procedure SetModulesList;
Begin
   if not assigned(slModules) then
  slModules := TStringList.Create;
  slModules.Clear;
  slModules.Add('FlexQuery');
  slModules.Add('DataStore');
  slModules.Add('Sales Targets');
  slModules.Add('Purchase Budgets');
  slModules.Add('DMA');
  slModules.Add('Quadrox Link');

End;

function SubscriptionExpiry(FromDate: TDateTime): TDatetime;
begin

end;



procedure TfrmDeclarations.FormCreate(Sender: TObject);
begin
  dbDefaults.Open;
  tprivateLabel.Open;
end;

end.
