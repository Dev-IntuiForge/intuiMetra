unit uDmDeltaQty;

interface

uses
  { Local }
  uFrmDatastoreLogger,
  uIndices,

  { VCL }
  Dialogs,

  { VCL Auto-Gen }
  SysUtils, Classes, DBAccess, Uni, DB, MemDS;

type
  TdmDeltaQty = class(TDataModule)
    sqlCreateInvnDailyQtyTable: TUniSQL;
    qInvnDailyQty: TUniQuery;
    sqlDeleteInvnDailyQty: TUniSQL;
    qStores: TUniQuery;
    qInvnDailyQtyLastEdit: TUniQuery;
  private
    { Private declarations }
  public
    { Public declarations }
    function CreateInvnDailyQtyTable(Connection: TUniConnection): Boolean;
    function DeleteInvnDailyQtys(dtFrom: TDateTime; dtTo: TDateTime): Boolean;
    function LoadInvnDailyQty(dtToLoad: TDateTime; iSubNo: Integer): TUniQuery;
    function LoadInvnDailyQtyLastEdit(iSubNo: Integer): TUniQuery;
    function LoadStores(iSubNo: Integer): TUniQuery;
  end;

var
  dmDeltaQty: TdmDeltaQty;

implementation

{$R *.dfm}

{ TdmDeltaQty }

function TdmDeltaQty.CreateInvnDailyQtyTable(Connection: TUniConnection): Boolean;
var
  ListTables : TStringList;
begin
  sqlCreateInvnDailyQtyTable.Connection := Connection;

  ListTables := TStringList.Create();
  Connection.GetTableNames(ListTables);
  ListTables.CaseSensitive := false;

  if ListTables.IndexOf('dsInvnDailyQty') = - 1 then
  begin
    try
      sqlCreateInvnDailyQtyTable.Execute;
      Result := true;
    except on e: Exception do
      begin
        frmDatastoreLogger.LogError('Could not create dsInvnDailyQty table:', e.Message);
        Result := false;
      end;
    end;
  end
  else Result := true;

  if Result = true then
  begin
     CreateIndex('idxSubStoreDateSidNum',   'dsInvnDailyQty', 'subid, storeno, DailyQtyDate, itemsid, itemnum');
     CreateIndex('idxSubStoreDateAlphaNum', 'dsInvnDailyQty', 'subid, storeno, DailyQtyDate, itemsid_alpha, itemnum');
     CreateIndex('idxSubStoreDateSid',      'dsInvnDailyQty', 'subid, storeno, DailyQtyDate, itemsid');
     CreateIndex('idxSubStoreDateAlpha',    'dsInvnDailyQty', 'subid, storeno, DailyQtyDate, itemsid_alpha');
  end;

  FreeAndNil(ListTables);
end;

function TdmDeltaQty.DeleteInvnDailyQtys(dtFrom: TDateTime; dtTo: TDateTime): Boolean;
begin
  sqlDeleteInvnDailyQty.ParamByName('PruneFromDate').AsDate := dtFrom;
  sqlDeleteInvnDailyQty.ParamByName('PruneToDate').AsDate   := dtTo;

  try
    sqlDeleteInvnDailyQty.Execute;
    Result := true;
  except on e: exception do
    begin
      frmDatastoreLogger.LogError('Could not prune the Inventory Daily Quantity Table', e.Message);
      Result := false;
    end;
  end;
end;

function TdmDeltaQty.LoadInvnDailyQty(dtToLoad: TDateTime; iSubNo: Integer): TUniQuery;
begin
  if qInvnDailyQty.Active then qInvnDailyQty.Close;

  qInvnDailyQty.ParamByName('dailyqtydate').AsDate := dtToLoad;
  qInvnDailyQty.ParamByName('subid').AsInteger     := iSubNo;

  try
    qInvnDailyQty.Open;
    Result := qInvnDailyQty;
  except on e: Exception do
    begin
      frmDatastoreLogger.LogError('Could not open dsInvnDailyQty table:', e.Message);
      Result := nil;
    end;
  end;
end;

function TdmDeltaQty.LoadInvnDailyQtyLastEdit(iSubNo: Integer): TUniQuery;
begin
  if qInvnDailyQtyLastEdit.Active then qInvnDailyQtyLastEdit.Close;

  qInvnDailyQtyLastEdit.ParamByName('subid').AsInteger := iSubNo;

  try
    qInvnDailyQtyLastEdit.Open;
    Result := qInvnDailyQtyLastEdit;
  except on e: Exception do
    begin
      frmDatastoreLogger.LogError('Could not open dsInvnDailyQtyLastEdit table:', e.Message);
      Result := nil;
    end;
  end;
end;

function TdmDeltaQty.LoadStores(iSubNo: Integer): TUniQuery;
begin
  if qStores.Active then qStores.Close;

  qStores.ParamByName('subid').AsInteger := iSubNo;

  try
    qStores.Open;
    Result := qStores;
  except on e: Exception do
    begin
      frmDatastoreLogger.LogError('Could not open Stores table:', e.Message);
      Result := nil;
    end;
  end;
end;

end.
