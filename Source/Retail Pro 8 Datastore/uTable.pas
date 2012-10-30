unit uTable;

interface

type
  { Enumerations }
  TFieldType = ( fTypeString = 1,
                 fTypeInteger = 2,
                 fTypeDouble = 3,
                 fTypeDate = 4,
                 fTypeBool = 5,
                 fTypeEnum = 6,
                 fTypeDateTime = 7,
                 fTypeText = 8  );

  TTableType = (TablePreferences,
                TableEmployees,
                TableStores,
                TableInventory,
                TableCustomers,
                TableInvoices,
                TablePOs,
                TableSalesOrders,
                TableVouchers,
                TableMemos,
                TableSlips,
                TableMoveNotes,
                TableMoveOrders,
                TableTOs);

  { Classes }
  // ~~~~~ Field Outline Class ~~~~~
  // Used as a basis for creating a field
  TFieldOutline = class
    private
      strFieldName: string;
      iFieldType: integer;
      iSize: integer;

    public
      property FieldName: string read strFieldName write strFieldName;
      property FieldType: integer read iFieldType write iFieldType;
      property Size: integer read iSize write iSize;
  end;

  // ~~~~~ Table Outline Class ~~~~~
  // Used as a basis for creating a table
  TTableOutline = class
    { Members }
    private
      eTableType: TTableType;
      strTableName: string;
      FieldList: array of TFieldOutline;

      iFieldAmount: integer;
      iFieldSize: integer;

    { Methods }
    public
      procedure SetFieldAmount(iNewFieldAmount: integer);

      property TableType: TTableType read eTableTYpe write eTableType;
      property TableName: string read strTableName write strTableName;
      property FieldCount: integer read iFieldAmount write SetFieldAmount;

      function AddField(strFieldName: string; iFieldType: integer; iSize: integer = 0): boolean;

      function GetField(i: integer): TFieldOutline;

    private

  end;

implementation

procedure TTableOutline.SetFieldAmount(iNewFieldAmount: integer);
begin
  SetLength(FieldList, iNewFieldAmount);
  iFieldSize := iNewFieldAmount;
end;

function TTableOutline.AddField(strFieldName: string; iFieldType: integer;  iSize: integer = 0): boolean;
begin
  if iFieldAmount >= iFieldSize then
  begin
    SetFieldAmount(iFieldSize + 1);
  end;

  FieldList[iFieldAmount] := TFieldOutline.Create;
  FieldList[iFieldAmount].FieldName := strFieldName;
  FieldList[iFieldAmount].FieldType := iFieldType;
  FieldList[iFieldAmount].Size := iSize;

  iFieldAmount := iFieldAmount + 1;

  Result := true;
end;

function TTableOutline.GetField(i: integer): TFieldOutline;
begin
  Result := FieldList[i];
end;

end.
