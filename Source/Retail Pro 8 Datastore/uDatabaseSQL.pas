unit uDatabaseSQL;

interface

uses
  uDatabaseHandler, uTable, SysUtils, Variants;

type
  TDatabaseSQLite = class(TDatabaseHandler)
  public
    function Connect(strNewFilename: string): boolean; Virtual;
    function Disconnect(): boolean; Virtual;

    function StartWrite(): boolean; Virtual;
    function EndWrite(): boolean; Virtual;

    function CreateTable(Table: TTableOutline): boolean; Virtual;
    procedure ClearTable(strTableName: string; iSubNo: integer = -1); Virtual;

    function GetFieldTypeString(Field: TFieldOutline): string; Virtual;

    function SetTable(strTable: string): boolean; Virtual;
    function BeginAddLine(): boolean; Virtual;
    function EndAddLine(): boolean; Virtual;
    function EditCurrentLine(): boolean; Virtual;
    function EndEdit(): boolean; Virtual;

    function SetFieldAsString(strFieldName: string; Input: variant): boolean; Virtual;
    function SetFieldAsBoolean(strFieldName: string;Input: variant): boolean; Virtual;
    function SetFieldAsInteger(strFieldName: string; Input: variant): boolean; Virtual;
    function SetFieldAsDouble(strFieldName: string; Input: variant): boolean; Virtual;
    function SetFieldAsDate(strFieldName: string; Input: variant): boolean; Virtual;
  end;

implementation

uses uFrmDatastore;

function TDatabaseSQLite.Connect(strNewFilename: string): boolean;
begin

end;

function TDatabaseSQLite.Disconnect(): boolean;
begin

end;

function TDatabaseSQLite.StartWrite(): boolean;
begin
  frmDatastore.UniConnection.StartTransaction;
end;

function TDatabaseSQLite.EndWrite(): boolean;
begin
  frmDatastore.UniTable.Active := false;

  with frmDatastore.UniConnection do
  begin
     // Check to see if the Database is in a transaction
     if InTransaction = false then result := false
     else
     begin
      try
        Commit;
      except on e: exception do
        begin
          Rollback;
        end; // End except
      end;// End Try
     end; // End if

     // Return result
     if InTransaction = true then result := false
     else result := true;
  end; // End With
end;

function TDatabaseSQLite.CreateTable(Table: TTableOutline): boolean;
var
  strSQLCreate: string;
  Field: TFieldOutline;

  i: integer;
begin
  strSQLCreate := 'CREATE TABLE ' + Table.TableName +
                  ' (';

  with Table do
  begin
    for i := 0 to FieldCount - 1 do
    begin
      Field := GetField(i);
      strSQLCreate := strSQLCreate + ' ''' + Field.FieldName + ''' ' + GetFieldTypeString(Field);

      if i < FieldCount - 1 then
       strSQLCreate := strSQLCreate + ',';
    end;
  end;

  strSQLCreate := strSQLCreate + ' )';

  frmDatastore.UniConnection.ExecSQL(strSQLCreate, []);
end;

procedure TDatabaseSQLite.ClearTable(strTableName: string; iSubNo: integer);
var
  strSQLCreate: string;

begin
  strSQLCreate := 'DELETE FROM ' + strTableName;

  frmDatastore.UniConnection.ExecSQL(strSQLCreate, []);
end;

function TDatabaseSQLite.GetFieldTypeString(Field: TFieldOutline): string;
var
  strFieldType: string;
begin
  if Field.FieldType = 1 then // String
    strFieldType := 'VARCHAR(' + IntToStr(Field.Size) + ')'
  else if Field.FieldType = 2 then // Integer
    strFieldType := 'BIGINT'
  else if Field.FieldType = 3 then // Double
    strFieldType := 'DOUBLE'
  else if Field.FieldType = 4 then // Date
    strFieldType := 'DATE'
  else if Field.FieldType = 5 then // Bool
    strFieldType := 'BOOLEAN'
  else if Field.FieldType = 6 then // Enum
    strFieldType := 'VARCHAR(20)'
  else if Field.FieldType = 7 then // DateTime
    strFieldTYpe := 'DATETIME';

  Result := strFieldType;
end;

function TDatabaseSQLite.SetTable(strTable: string): boolean;
begin
  frmDatastore.UniTable.Active := false;
  frmDatastore.UniTable.TableName := strTable;
  frmDatastore.UniTable.Active := true;
end;

function TDatabaseSQLite.BeginAddLine(): boolean;
begin
  frmDatastore.UniTable.Insert;
end;

function TDatabaseSQLite.EndAddLine(): boolean;
begin
  frmDatastore.UniTable.Post;
end;

function TDatabaseSQLite.EditCurrentLine(): boolean;
begin
  frmDataStore.UniTable.Edit;
end;

function TDatabaseSQLite.EndEdit(): boolean;
begin
  frmDataStore.UniTable.Post();
end;

function TDatabaseSQLite.SetFieldAsString(strFieldName: string; Input: variant): boolean;
begin
  if (VarIsNull(Input)) or (VarIsEmpty(Input)) then
    Exit;
  frmDatastore.UniTable.FieldByName(strFieldName).AsString := Trim(Input);
end;

function TDatabaseSQLite.SetFieldAsBoolean(strFieldName: string; Input: variant): boolean;
begin
  if (VarIsNull(Input)) or (VarIsEmpty(Input)) then
    Exit;

  frmDatastore.UniTable.FieldByName(strFieldName).AsBoolean := Input;
end;

function TDatabaseSQLite.SetFieldAsInteger(strFieldName: string; Input: variant): boolean;
begin
  if (VarIsNull(Input)) or (VarIsEmpty(Input)) then
    Exit;

  frmDatastore.UniTable.FieldByName(strFieldName).AsVariant := Input;
end;

function TDatabaseSQLite.SetFieldAsDouble(strFieldName: string; Input: variant): boolean;
begin
  if (VarIsNull(Input)) or (VarIsEmpty(Input))  then
    Exit;

  frmDatastore.UniTable.FieldByName(strFieldName).AsFloat := Input;
end;

function TDatabaseSQLite.SetFieldAsDate(strFieldName: string; Input: variant): boolean;
begin
  if (VarIsNull(Input)) or (VarIsEmpty(Input))  then
    Exit;

  frmDatastore.UniTable.FieldByName(strFieldName).AsDateTime := Input;
end;

end.
