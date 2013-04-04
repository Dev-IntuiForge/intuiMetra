unit uStoreManager;

interface

uses
  uDatastoreStatistics,

  MSXML_TLB, SysUtils, uDatabaseHandler, uDatabaseSQL, uDatabasePG, uTable,
  Variants, uTableFunctions, uTableBuilder, PrjConst;

type
  TStoreManager = class
  private

  public
    procedure GenerateStoresTable(Database: TDatabaseSQLite); overload;
    procedure GenerateStoresTable(Database: TDatabasePG); overload;
    procedure PopulateStores(Database: TDatabaseSQLite; XMLPreferences: IXMLDOMDocument; iSubId: integer; strSubName: string); overload;
    procedure PopulateStores(Database: TDatabasePG; XMLPreferences: IXMLDOMDocument; iSubId: integer; strSubName: string); overload;

    function GetSubName(    iSubNo: integer; iStoreNo: integer): string;
    function GetStoreCode(  iSubNo: integer; iStoreNo: integer): string;
    function GetStoreName(  iSubNo: integer; iStoreNo: integer): string;
    function GetLongName(   iSubNo: integer; iStoreNo: integer): string;

  end;

implementation

uses uDatastore, uFrmDatastore;

procedure TStoreManager.GenerateStoresTable(Database: TDatabaseSQLite);
var
  NewTable: TTableOutline;
begin
  if TableExists('Stores') then Exit;

  NewTable := TTableOutline.Create();
  NewTable.TableName := 'Stores';

  PopulateTableStoresOutline(NewTable);

  Database.CreateTable(NewTable);

  NewTable.Free;

  // Write Update
  frmDatastore.RP8Datastore.WriteLastUpdate('Stores');
end;

procedure TStoreManager.GenerateStoresTable(Database: TDatabasePG);
var
  NewTable: TTableOutline;
begin
  if TableExists('Stores') then Exit;

  NewTable := TTableOutline.Create();

  PopulateTableStoresOutline(NewTable);

  Database.CreateTable(NewTable);

  NewTable.Free;

  // Write Update
  frmDatastore.RP8Datastore.WriteLastUpdate('Stores');
end;

procedure TStoreManager.PopulateStores(Database: TDatabaseSQLite; XMLPreferences: IXMLDOMDocument; iSubId: integer; strSubName: string);
var
  XMLNodeList: IXMLDOMNodeList;
  XMLNode: IXMLDOMNode;

  i: integer;

  iXMLSubNo: integer;
  iStoreNumber: integer;
  strCode: string;
  strName: string;

  iCurrentStoreNo: integer;
begin
  // Setup table for editing
  Database.SetTable('Stores');
  //Database.ClearTable('Stores');

  // Get the Subsidiary Number
  iXMLSubNo := StrToInt(XMLPreferences.documentElement.getElementsByTagName(SSTORES_AND_REGIONS)[0].attributes.getNamedItem('SBS_NO').text);

  // Get the Store Number
  iCurrentStoreNo := StrToInt(XMLPreferences.documentElement.getElementsByTagName(SSTORES_AND_REGIONS1)[0].attributes.getNamedItem(SSTORE_NUMBER).text);

  // Find the Stores and Regions Node
  XMLNodeList := XMLPreferences.DocumentElement.getElementsByTagName(SSTORE);

  if not Assigned(XMLNodeList) then
  begin
    Exit;
  end;

  // Stores and Regions was fou
  // Extract Store information
  for i := 0 to XMLNodeList.length - 1 do
  begin
    XMLNode := XMLNodeList[i];

    iStoreNumber   := StrToInt(XMLNode.attributes.getNamedItem('NUMBER').text);

    strCode     := XMLNode.attributes.getNamedItem('CODE').text;
    strName     := XMLNode.attributes.getNamedItem('NAME').text;

    if frmDatastore.UniTable.Locate('SubId;StoreNo', VarArrayOf([iSubId, iStoreNumber]), []) then
    begin
      Database.EditCurrentLine;
      Database.SetFieldAsString('SubName', strSubName);
      Database.SetFieldAsString('StoreCode', strCode);
      Database.SetFieldAsString('StoreName', strName);
      Database.EndEdit;
    end
    else
    begin
      Database.BeginAddLine;
      Database.SetFieldAsInteger('SubId', iSubId);
      Database.SetFieldAsString('SubName', strSubName);
      Database.SetFieldAsInteger('StoreNo', iStoreNumber);
      Database.SetFieldAsString('StoreCode', strCode);
      Database.SetFieldAsString('StoreName', strName);
      Database.EndAddLine;
    end;
  end; // End Add Stores

  // Log Last Update
  frmDatastore.RP8Datastore.WriteLastUpdate('Stores');

end;

procedure TStoreManager.PopulateStores(Database: TDatabasePG; XMLPreferences: IXMLDOMDocument; iSubId: integer; strSubName: string);
var
  XMLNodeList: IXMLDOMNodeList;
  XMLNode: IXMLDOMNode;

  i: integer;

  iXMLSubNo: integer;
  iStoreNumber: integer;
  strCode: string;
  strName: string;

  iCurrentStoreNo: integer;
begin
  // Setup table for editing
  Database.SetTable('Stores');
  //Database.ClearTable('Stores');

  // Get the Subsidiary Number
  iXMLSubNo := StrToInt(XMLPreferences.documentElement.getElementsByTagName(SSTORES_AND_REGIONS2)[0].attributes.getNamedItem('SBS_NO').text);

  // Get the Store Number
  iCurrentStoreNo := StrToInt(XMLPreferences.documentElement.getElementsByTagName(SSTORES_AND_REGIONS3)[0].attributes.getNamedItem(SSTORE_NUMBER1).text);

  // Find the Stores and Regions Node
  XMLNodeList := XMLPreferences.DocumentElement.getElementsByTagName(SSTORE1);

  if not Assigned(XMLNodeList) then
  begin
    Exit;
  end;

  // Stores and Regions was fou
  // Extract Store information
  for i := 0 to XMLNodeList.length - 1 do
  begin
    frmDatastore.RP8Datastore.DsStats.AddProcessedRecord();
    XMLNode := XMLNodeList[i];

    iStoreNumber   := StrToInt(XMLNode.attributes.getNamedItem('NUMBER').text);

    strCode     := XMLNode.attributes.getNamedItem('CODE').text;
    strName     := XMLNode.attributes.getNamedItem('NAME').text;

    if frmDatastore.UniTable.Locate('SubId;StoreNo', VarArrayOf([iSubId, iStoreNumber]), []) then
    begin
      Database.EditCurrentLine;
      Database.SetFieldAsString('SubName', strSubName);
      Database.SetFieldAsString('StoreCode', strCode);
      Database.SetFieldAsString('StoreName', strName);

      try
        Database.EndEdit;
        frmDatastore.RP8Datastore.DsStats.AddUpdatedRecord();
      except on E: exception do
        begin
          frmDatastore.RP8Datastore.LogError('Could not add record to table : stores', e.Message);
        end;
      end;
    end
    else
    begin
      Database.BeginAddLine;
      Database.SetFieldAsInteger('SubId', iSubId);
      Database.SetFieldAsString('SubName', strSubName);
      Database.SetFieldAsInteger('StoreNo', iStoreNumber);
      Database.SetFieldAsString('StoreCode', strCode);
      Database.SetFieldAsString('StoreName', strName);

      try
        Database.EndAddLine;
        frmDatastore.RP8Datastore.DsStats.AddRecord();
      except on E: exception do
        begin
          frmDatastore.RP8Datastore.LogError('Could not add record to table : stores', e.Message);
        end;
      end;
    end;
  end; // End Add Stores

  // Log Last Update
  frmDatastore.RP8Datastore.WriteLastUpdate('Stores');

end;

function TStoreManager.GetSubName(iSubNo: integer; iStoreNo: integer): string;
begin

end;

function TStoreManager.GetStoreCode(iSubNo: integer; iStoreNo: integer): string;
begin

end;

function TStoreManager.GetStoreName(iSubNo: integer; iStoreNo: integer): string;
begin

end;

function TStoreManager.GetLongName(iSubNo: integer; iStoreNo: integer): string;
begin

end;

end.
