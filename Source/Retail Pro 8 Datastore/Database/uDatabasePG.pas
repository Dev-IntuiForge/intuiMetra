unit uDatabasePG;

interface

uses
  { Event Logging }
  uDsEventLog,

  uDatabaseHandler, uTable, SysUtils, Variants, dialogs;

type
  TDatabasePG = class(TDatabaseHandler)
  public
    function Connect(strNewFilename: string): boolean; Virtual;
    function Disconnect(): boolean; Virtual;

    function StartWrite(): boolean; Virtual;
    function EndWrite(): boolean; Virtual;
    procedure Rollback();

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

function TDatabasePG.Connect(strNewFilename: string): boolean;
begin

end;

function TDatabasePG.Disconnect(): boolean;
begin

end;

function TDatabasePG.StartWrite(): boolean;
begin
  frmDatastore.UniConnection.StartTransaction;
end;

function TDatabasePG.EndWrite(): boolean;
begin
  frmDatastore.UniTable.Active := false;

  // Check to see if the Database is in a transaction
  if frmDatastore.UniConnection.InTransaction = false then result := false
  else
  begin
  try
    frmDatastore.UniConnection.Commit;
  except on e: exception do
    begin
      Rollback;
    end; // End except
  end;// End Try
  end; // End if

  // Return result
  if frmDatastore.UniConnection.InTransaction = true then result := false
  else result := true;
end;

procedure TDatabasePG.Rollback();
begin
  frmDatastore.UniConnection.Rollback;
end;

function TDatabasePG.CreateTable(Table: TTableOutline): boolean;
var
  strSQLCreate: string;
  Field: TFieldOutline;

  i: integer;
begin
  strSQLCreate := 'CREATE TABLE ' + Table.TableName + ' (';

  with Table do
  begin
    for i := 0 to FieldCount - 1 do
    begin
      Field := GetField(i);
      strSQLCreate := strSQLCreate + Field.FieldName + ' ' + GetFieldTypeString(Field);

      if i < FieldCount - 1 then
       strSQLCreate := strSQLCreate + ',';
    end;
  end;

  strSQLCreate := strSQLCreate + ',RiqLastEdit' + ' timestamp with time zone';

  strSQLCreate := strSQLCreate + ' )';
  strSQLCreate:=lowercase(strSQLCreate);
  //if pos('tenders',strSQLCreate)>0 then showmessage('SQL: '+strSQLCreate);
  frmDatastore.UniConnection.ExecSQL(strSQLCreate, []);
end;

procedure TDatabasePG.ClearTable(strTableName: string; iSubNo: integer);
var
  strSQLCreate: string;

begin
  strSQLCreate := 'DELETE FROM ' + strTableName;
  if iSubNo > -1 then
  begin
    strSQLCreate := strSQLCreate + ' WHERE subid = ' + IntToStr(iSubNo);
  end;
  strSQLCreate := lowercase(strSQLCreate);
  //showmessage('SQL: '+strSQLCreate);

  frmDatastore.UniConnection.ExecSQL(strSQLCreate, []);
end;

function TDatabasePG.GetFieldTypeString(Field: TFieldOutline): string;
var
  strFieldType: string;
  intFieldsize: integer;
begin
  if field.FieldType = 1 then
  begin
    if field.Size < 1 then intFieldSize := 20 else intFieldSize := field.Size;    //for Postgres -cannot be a size of 0
  end;

  case field.fieldType of
    1: strFieldType := 'varchar(' + IntToStr(intFieldSize) + ')';    // string
    2: strFieldType := 'bigint';                                     // Integer (Large)
    3: strFieldType := 'real';                                       // Double
    4: strFieldType := 'Timestamp';                                  // Date
    5: strFieldType := 'boolean';                                    // Boolean
    6: strFieldType := 'varchar(20)';                                // Enum
    7: strFieldType := 'timestamp';                                  // DateTime
    8: strFieldType := 'text';                                       // Text unlimited
  end;

  Result := strFieldType;
end;

function TDatabasePG.SetTable(strTable: string): boolean;
begin
  frmDatastore.UniTable.Active := false;
  frmDatastore.UniTable.TableName := strTable;
  frmDatastore.UniTable.FilterSQL := '';
  frmDatastore.UniTable.Active := true;
end;

function TDatabasePG.BeginAddLine(): boolean;
begin
  frmDatastore.UniTable.Insert;
  frmDatastore.UniTable.FieldByName('riqlastedit').AsDateTime := now;
end;

function TDatabasePG.EndAddLine(): boolean;
begin
  EndEdit();
end;

function TDatabasePG.EditCurrentLine(): boolean;
begin
  frmDataStore.UniTable.Edit;
  frmDatastore.UniTable.FieldByName('riqlastedit').AsDateTime := now;
end;

function TDatabasePG.EndEdit(): boolean;
begin
  try
    frmDataStore.UniTable.Post();
    Result := True;
  except on e: exception do
    begin
      LogDsEvent(True, 'Database', 'Failed to post to UniTable: ' + e.Message);
      frmDataStore.UniTable.Cancel();
      Result := False;
    end;
  end;
end;

function TDatabasePG.SetFieldAsString(strFieldName: string; Input: variant): boolean;
begin
  if (VarIsNull(Input)) or (VarIsEmpty(Input)) then
    Exit;
  if strFieldName='VendorCode' then frmDatastore.UniTable.FieldByName(strFieldName).AsString := trim(Input)     //remove leading and following spaces
    else frmDatastore.UniTable.FieldByName(strFieldName).AsString := Trim(Input);
end;

function TDatabasePG.SetFieldAsBoolean(strFieldName: string; Input: variant): boolean;
begin
  if (VarIsNull(Input)) or (VarIsEmpty(Input)) then
    Exit;

  frmDatastore.UniTable.FieldByName(strFieldName).AsBoolean := Input;
end;

function TDatabasePG.SetFieldAsInteger(strFieldName: string; Input: variant): boolean;
begin
  if (VarIsNull(Input)) or (VarIsEmpty(Input)) then
    Exit;

  frmDatastore.UniTable.FieldByName(strFieldName).AsVariant := Input;
end;

function TDatabasePG.SetFieldAsDouble(strFieldName: string; Input: variant): boolean;
begin
  if (VarIsNull(Input)) or (VarIsEmpty(Input))  then
    Exit;

  frmDatastore.UniTable.FieldByName(strFieldName).AsFloat := Input;
end;

function TDatabasePG.SetFieldAsDate(strFieldName: string; Input: variant): boolean;
begin
  if (VarIsNull(Input)) or (VarIsEmpty(Input))  then
    Exit;

  frmDatastore.UniTable.FieldByName(strFieldName).AsDateTime := Input;
end;

end.
