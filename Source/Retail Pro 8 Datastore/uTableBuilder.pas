unit uTableBuilder;

interface

uses
  uTable, RDA2_TLB, SysUtils, Character, uRpro;

procedure PopulateTableOutline(var Table: TTableOutline; strTablename: string; RdaDocument: IRdaDocument; bSubTable: boolean);
procedure PopulateTableCommonOutline(var TableCommon: TTableOutline);
procedure PopulateTableLastUpdateOutline(var TableLastUpdate: TTableOutline);
procedure PopulateTableLog(var TableLog: TTableOutline);
procedure PopulateTableEmployeesOutline(var TableEmployees: TTableOutline);
procedure PopulateTableInvnQtysOutline(var TableInvnQtys: TTableOutline);
procedure PopulateTableInvnPriceOutline(var TableInvnPrice: TTableOutline);
procedure PopulateTableStoresOutline(var TableStores: TTableOutline);

procedure PopulateTableDeltaQtyOutline(var TableDeltaQty: TTableOutline);

function CompareTable(var Table: TTableOutline; strTablename: string): boolean;

implementation

uses uFrmDatastore;

procedure PopulateTableOutline(var Table: TTableOutline; strTablename: string; RdaDocument: IRdaDocument; bSubTable: boolean);
var
  FieldList: IRdaCollection;

  RdaField: IRdaField;
  iFieldType: integer;
  iFieldSize: integer;
  strFieldName: string;
  strFieldNameLower: string;

  i: integer;

  bIsSid: boolean;
begin
  FieldList := RdaDocument.AllFieldNames;

  // Setup New Table
  Table.TableName := strTableName;
  Table.SetFieldAmount(FieldList.length);

  Table.AddField('SubId', 2, 0);
  Table.AddField('Filename', 1, 40);
  Table.AddField('DocSeqNum', 2);

  if bSubtable = true then
  begin
    if (ToLower(strTablename) = 'rp8invoiceitem')   or
       (ToLower(strTablename) = 'rp8voucheritems')  or
       (ToLower(strTablename) = 'rp8memoitems')     or
       (ToLower(strTablename) = 'rp8slipitems')     then   // Invoice Items, Voucher Items, Adjustment Items, Slip Items
    begin
      Table.AddField('DocRef', 2);
    end
    else Table.AddField('DocRef', 1, 40);

    Table.AddField('SubDocSeqNum', 2);
  end;

  for i := 0 to FieldList.length - 1 do
  begin
    RdaField := RdaDocument.FieldByName(FieldList.item(i));

    iFieldType := RdaField.FieldType;

    // is this field a SID?
    bIsSid := Pos('sid', LowerCase(RdaField.Name)) > 0;

    if bIsSid then
    begin
      // This is a SID
      // All SIDs taken from retail pro should be a BigInt (Type 2)
      iFieldType := 2;
    end;

    strFieldName := GetRproFieldName(RdaField);
    iFieldSize := RdaField.Size;

    // ~~~~~~~~Field Size Check ~~~~~~~~~~
    // Certain fields in Rpro8 can have a custom size.
    // This ensures that the datastore always uses the max size for these fields
    strFieldNameLower := ToLower(strFieldName);
    if      strFieldNameLower = 'vendorcode'      then iFieldSize := 6
    else if strFieldNameLower = 'desc1'           then iFieldSize := 30
    else if strFieldNameLower = 'desc2'           then iFieldSize := 30
    else if strFieldNameLower = 'desc3'           then iFieldSize := 30
    else if strFieldNameLower = 'desc4'           then iFieldSize := 30
    else if strFieldNameLower = 'vendorcode'      then iFieldSize := 6
    else if strFieldNameLower = 'attr'            then iFieldSize := 8
    else if strFieldNameLower = 'size'            then iFieldSize := 8
    else if strFieldNameLower = 'dcs'             then iFieldSize := 9
    else if strFieldNameLower = 'department'      then iFieldSize := 3
    else if strFieldNameLower = 'Dept'            then iFieldSize := 3
    else if strFieldNameLower = 'class'           then iFieldSize := 3
    else if strFieldNameLower = 'subclass'        then iFieldSize := 3
    else if strFieldNameLower = 'upc'             then iFieldSize := 18
    else if strFieldNameLower = 'fullname'        then iFieldSize := 100
    else if strFieldNameLower = 'billtofullname'  then iFieldSize := 100
    else if strFieldNameLower = 'shiptofullname'  then iFieldSize := 100
    else if strFieldNameLower = 'vouterms'        then iFieldSize := 50
    else if strFieldNameLower = 'clerk'           then iFieldSize := 30
    else if strFieldNameLower = 'pofromsonum'     then iFieldSize := 16;


    Table.AddField(strFieldName, iFieldType, iFieldSize);
    if (bIsSid) and (not bSubTable) then
    begin
      Table.AddField(strFieldName + '_alpha', 1, iFieldSize);
    end;
  end;
end;

procedure PopulateTableCommonOutline(var TableCommon: TTableOutline);
begin
  TableCommon.TableName := 'DatastoreCommon';

  TableCommon.AddField('Setting', 1, 20);
  TableCommon.AddField('Value', 1, 50);
end;

procedure PopulateTableLastUpdateOutline(var TableLastUpdate: TTableOutline);
begin
  TableLastUpdate.TableName := 'LastUpdate';

  TableLastUpdate.AddField('SubId', 2); // Integer
  TableLastUpdate.AddField('TableName', 1, 40); // String
  TableLastUpdate.AddField('LastUpdated', 7); // DateTime
end;

procedure PopulateTableEmployeesOutline(var TableEmployees: TTableOutline);
begin
  TableEmployees.TableName := 'RP8Employees';

  TableEmployees.AddField('SubId', 2, 0);
  TableEmployees.AddField('EmployeeNo', 2);
  TableEmployees.AddField('Employee', 1, 30);
end;

procedure PopulateTableInvnQtysOutline(var TableInvnQtys: TTableOutline);
begin
  TableInvnQtys.TableName := 'RP8InventoryQtys';

  TableInvnQtys.AddField('SubId',         2);
  TableInvnQtys.AddField('Filename',      1, 40);
  TableInvnQtys.AddField('DocSeqNum',     2);
  TableInvnQtys.AddField('ItemSID',        2);
  //TableInvnQtys.AddField('SubNo',          2);
  TableInvnQtys.AddField('StoreNo',        2);
  TableInvnQtys.AddField('OnHand',         3);
  //TableInvnQtys.AddField('InTransitOut',   2);
  //TableInvnQtys.AddField('InTransitIn',    2);
  TableInvnQtys.AddField('Min',            3);
  TableInvnQtys.AddField('Max',            3);
  TableInvnQtys.AddField('OnOrder',        3);
  TableInvnQtys.AddField('Received',       3);
  TableInvnQtys.AddField('Sold',           3);
end;

procedure PopulateTableLog(var TableLog: TTableOutline);
begin
  TableLog.TableName := 'DatastoreLog';

  TableLog.AddField('SubId', 2);
  TableLog.AddField('Event', 1, 20);
  TableLog.AddField('LogTime', 7);
  TableLog.AddField('Log', 8);
end;

procedure PopulateTableInvnPriceOutline(var TableInvnPrice: TTableOutline);
begin
  TableInvnPrice.TableName := 'RP8InventoryPriceLevels';

  TableInvnPrice.AddField('SubId', 2);
  TableInvnPrice.AddField('Filename', 1, 40);
  TableInvnPrice.AddField('DocSeqNum', 2);
  TableInvnPrice.AddField('ItemSID', 2);
  TableInvnPrice.AddField('ItemNo', 2);
  TableInvnPrice.AddField('PriceLevel', 2);
  TableInvnPrice.AddField('P$', 3);
  TableInvnPrice.AddField('P$T$', 3);
end;

procedure PopulateTableStoresOutline(var TableStores: TTableOutline);
begin
  TableStores.TableName := 'Stores';

  TableStores.AddField('SubId', 2);
  TableStores.AddField('SubName', 1, 30);
  TableStores.AddField('StoreNo', 2);
  TableStores.AddField('StoreCode', 1, 10);
  TableStores.AddField('StoreName', 1, 30);
end;

function CompareTable(var Table: TTableOutline; strTablename: string): boolean;
var
  iFieldTotal: integer;
  i: integer;
begin
  Result := true; // Assume that the tables are the same unless told otherwise

  iFieldTotal := Table.FieldCount;

  with frmDatastore do
  begin
    UniQuery.SQL.Clear;
    UniQuery.SQL.Add('SELECT * FROM ' + strTablename + ' LIMIT 1');
    UniQuery.Execute;

    if iFieldTotal <> UniQuery.FieldCount then
    begin
      Result := false; // The field count is different
      UniQuery.Close;
      Exit;
    end;

    for i := 0 to iFieldTotal - 1 do
    begin
      if Table.GetField(i).FieldName <> UniQuery.FieldList[i].Text then
      begin
        Result := false;
        UniQuery.Close;
        Exit;
      end;
    end;
    UniQuery.Close;
  end;
end;

procedure PopulateTableDeltaQtyOutline(var TableDeltaQty: TTableOutline);
begin
  TableDeltaQty.TableName := 'RP8DeltaQty';

  TableDeltaQty.AddField('SubId',         2);
  TableDeltaQty.AddField('StoreId',       2);
  TableDeltaQty.AddField('ItemSID',       2);
  TableDeltaQty.AddField('DocDate',       7);
  TableDeltaQty.AddField('PostDate',      7);
  TableDeltaQty.AddField('LastUpdated',   7);

  TableDeltaQty.AddField('QtyOnHand',        2);
  TableDeltaQty.AddField('QtySalesSold',     2);
  TableDeltaQty.AddField('QtySalesReturned', 2);
  TableDeltaQty.AddField('QtyMemoAdj',       2);
  TableDeltaQty.AddField('QtyVouReturned',   2);
  TableDeltaQty.AddField('QtyVouReceived',   2);
  TableDeltaQty.AddField('QtyTransIn',       2);
  TableDeltaQty.AddField('QtyTransOut',      2);
end;

end.
