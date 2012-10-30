unit uTableFunctions;

interface

uses
  Classes, SysUtils, Variants;

procedure TruncateTable(strTablename: string);
procedure TruncateAllTables();

procedure DropTable(strTablename: string);
procedure DropAllTables();

function TableExists(strTableName: string): boolean;

implementation

uses uFrmDatastore;

procedure TruncateTable(strTablename: string);
var
  strSQL: string;
begin
  strSQL := 'TRUNCATE rp8datastore.' + strTablename + ';';

  frmDatastore.UniConnection.ExecSQL(strSQL, []);
end;

procedure TruncateAllTables();
var
  TableList: TStringList;
  i: Integer;
begin
  TableList := TStringList.Create;

  frmDatastore.UniConnection.GetTableNames(TableList);

  for i := 0 to TableList.Count - 1 do
  begin
    TruncateTable(TableList[i]);
  end;

  FreeAndNil(TableList);
end;

procedure DropTable(strTablename: string);
var
  strSQL: string;
begin
  strSQL := 'DROP TABLE IF EXISTS rp8datastore.' + strTablename + ';';

  frmDatastore.UniConnection.ExecSQL(strSQL, []);
end;

procedure DropAllTables();
var
  TableList: TStringList;
  i: Integer;
begin

  TableList := TStringList.Create;

  frmDatastore.UniConnection.GetTableNames(TableList);

  for i := 0 to TableList.Count - 1 do
  begin
    DropTable(TableList[i]);
  end;

  FreeAndNil(TableList);
end;

function TableExists(strTableName: string): boolean;
var
  TableList: TStringList;
  iIndex: integer;  // This is only required for the Find function
begin
  TableList := TStringList.Create;

  frmDatastore.UniConnection.GetTableNames(TableList);

  Result := TableList.Find(strTableName, iIndex);
  //Result := frmDatastore.TableLastUpdate.Locate('TableName', strTableName, []);

  FreeAndNil(TableList);
end;


end.
