unit uDeltaQtyUpdater;

interface

uses
  uDatabasePG,
  uTableFunctions,
  uTable,
  uTableBuilder,

  uFrmDeltaQtyUpdater,

  RDA2_TLB,

  DateUtils, SysUtils;

type
  TDeltaQtyUpdater = class
    private
      m_Rda:        IRdaDB;
      m_TableSales: IRdaTable;
      m_TableVou:   IRdaTable;
      m_TableAdj:   IRdaTable;
    private
      function DeltaTableExists(): boolean;

      function UpdateDeltaDay(dtDate: TDateTime): boolean;

    public
      function GenerateTables(Database: TDatabasePG): boolean;
      procedure UpdateDeltaQtys(Rda2Server: IRdaDB);
      procedure GenerateDeltaQtys(Rda2Server: IRdaDB; dtStart: TDateTime = 0; dtEnd: TDateTime = 0);
  end;

implementation


function TDeltaQtyUpdater.DeltaTableExists(): boolean;
begin
  if TableExists('RP8DeltaQty') then
  begin
    Result := true;
  end
  else
  begin
    Result := false;
  end;
end;

function TDeltaQtyUpdater.GenerateTables(Database: TDatabasePG): boolean;
var
  NewTable: TTableOutline;
begin
  // Create Delta Qty table
  if DeltaTableExists() then
  begin
    Result := true;
  end
  else
  begin
    NewTable := TTableOutline.Create();
    NewTable.TableName := 'RP8DeltaQty';

    PopulateTableDeltaQtyOutline(NewTable);

    Database.CreateTable(NewTable);

    NewTable.Free;

    Result := DeltaTableExists();
  end;
end;

function TDeltaQtyUpdater.UpdateDeltaDay(dtDate: TDateTime): boolean;
begin
  Result := false;
end;

procedure TDeltaQtyUpdater.UpdateDeltaQtys(Rda2Server: IRdaDB);
begin
  if DeltaTableExists() = false then Exit;
end;

procedure TDeltaQtyUpdater.GenerateDeltaQtys(Rda2Server: IRdaDB; dtStart: TDateTime; dtEnd: TDateTime);
//var
//  dtCurrent: TDateTime;
begin
  if DeltaTableExists() = false then Exit;

//  dtCurrent := dtStart;
//
//  while CompareDate(dtCurrent, dtEnd) <= 0 do
//  begin
//    UpdateDeltaDay(dtCurrent);
//
//    IncDay(dtCurrent);
//  end;

end;


end.
