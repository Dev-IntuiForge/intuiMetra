unit uDBMaintenance;

interface

uses
  uSettings;

procedure MaintainDatabase(Settings: TSettings);
procedure VacuumTable(strTableName: string);

implementation

uses ufrmDatastore;

procedure MaintainDatabase(Settings: TSettings);
begin
  //frmDatastore.uniSQLVacuum.Execute;

  VacuumTable('lastupdate');

  if Settings.IncludeInventory then
  begin
    VacuumTable('RP8InventoryDepartments');
    VacuumTable('RP8InventoryVendors');
    VacuumTable('RP8InventoryItems');
    VacuumTable('RP8InventoryPriceLevels');
    VacuumTable('RP8InventoryQtys');
  end;

  if Settings.IncludeCustomers then
  begin
    VacuumTable('RP8Customers');
  end;

  if Settings.IncludeInvoices then
  begin
    VacuumTable('RP8Invoices');
    VacuumTable('RP8InvoiceItem');
    VacuumTable('RP8InvoiceTenders');
  end;

  if Settings.IncludePOs then
  begin
    VacuumTable('RP8POs');
    VacuumTable('RP8POItems');
  end;

  if Settings.IncludeSalesOrders then
  begin
    VacuumTable('RP8SOs');
    VacuumTable('RP8SOItems');
    VacuumTable('RP8SODeposits');
    VacuumTable('RP8SOHistory');
  end;

  if Settings.IncludeVouchers then
  begin
    VacuumTable('RP8VouchersFormer');
    VacuumTable('RP8VouchersPending');
    VacuumTable('RP8VouchersASN');
    VacuumTable('RP8VoucherItems');
  end;

  if Settings.IncludeMemos then
  begin
    VacuumTable('RP8Memos');
    VacuumTable('RP8MemoItems');
  end;

  if Settings.IncludeSlips then
  begin
    VacuumTable('RP8Slips');
    VacuumTable('RP8SlipItems');
  end;

  if Settings.IncludeMoveNotes then
  begin
    VacuumTable('RP8MovementNotes');
    VacuumTable('RP8MovementNoteItems');
  end;

  if Settings.IncludeMoveOrders then
  begin
    VacuumTable('RP8MovementOrders');
    VacuumTable('RP8MovementOrderItems');
  end;

  if Settings.IncludeTOs then
  begin
    VacuumTable('RP8TOs');
    VacuumTable('RP8TOItems');
  end;

  if Settings.IncludeSubLocs then
  begin
    VacuumTable('RP8SubLocDefs');
    VacuumTable('RP8SubLocs');
  end;

  if Settings.IncludePreferences then
  begin
    VacuumTable('RP8Employees');
  end;
end;

procedure VacuumTable(strTableName: string);
var
  strSQLVacuum: string;
begin
  strSQLVacuum := 'VACUUM FULL ANALYZE rp8datastore.' + strTablename;
  frmDatastore.UniConnection.ExecSQL(strSQLVacuum, []);
end;

end.
