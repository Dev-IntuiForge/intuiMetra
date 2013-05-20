unit uRpro;

interface

uses
  RDA2_TLB, SysUtils, Dialogs;

function Rpro8HistoryExists(iTableId: integer; iYear: integer; iMonth: integer; strRproPath: string): boolean;
function GetRproFieldName(RdaField: IRdaField): string;

function GetTableName(iTableId: integer): string;
function GetSubTableName(iSubTableId: integer): string;

function GetRproFilename(iTableId: integer; iYear: integer; iMonth: integer): string; Overload;
function GetRproFilename(RdaTable: IRdaTable; iTableId: integer): string; Overload;

implementation

function Rpro8HistoryExists(iTableId: integer; iYear: integer; iMonth: integer; strRproPath: string): boolean;
var
  strFilename: string;
begin
  strFilename := GetRproFilename(iTableId, iYear, iMonth);

  Result := FileExists(IncludeTrailingPathDelimiter(strRproPath) + 'Rpro\' + strFilename);
end;

function GetRproFilename(iTableId: integer; iYear: integer; iMonth: integer): string;
var
  bMultipleFiles: boolean;
  strFilename: string;
begin
  bMultipleFiles := false;

  if iTableId = tblInvoices then
  begin
    strFilename := 'SA';
    bMultipleFiles := true;
  end
  else if iTableId = tblMemos then
  begin
    strFilename := 'ME';
    bMultipleFiles := true;
  end
  else if iTableId = tblFrmrVouchers then
  begin
    strFilename := 'RC';
    bMultipleFiles := true;
  end
  else if iTableId = tblPendVouchers then
  begin
    strFilename := 'RcPend';
    bMultipleFiles := false;
  end
  else if iTableId = tblSlips then
  begin
    strFilename := 'TR';
    bMultipleFiles := true;
  end
  else if iTableId = tblMovNotes then
  begin
    strFilename := 'MN';
    bMultipleFiles := true;
  end
  else strFilename := 'Invalid';

  if bMultipleFiles then
  begin
    strFilename := strFilename + IntToStr(iYear);

    if iMonth < 10 then
    begin
      strFilename := strFilename + '0';
    end;

    strFilename := strFileName + IntToStr(iMonth);
  end;

  strFilename := strFilename  + '.Dat';

  Result := strFilename;
end;

function GetRproFilename(RdaTable: IRdaTable; iTableId: integer): string;
begin
  if      iTableId = tblDepartments then Result := 'Dept.Dat'
  else if iTableId = tblCustomers   then Result := 'Client.Dat'
  else if iTableId = tblVendors     then Result := 'Vendor.Dat'
  else Result := RdaTable.FileName;
end;

function GetRproFieldName(RdaField: IRdaField): string;
var
  strFinal: string;
begin
  // All Rpro fields start with fld. We need to remove this.
  strFinal := RdaField.Name;
  Delete(strFinal, 1, 3);

  Result := strFinal;
end;

function GetTableName(iTableId: integer): string;
begin
  if iTableId = tblDepartments then
    Result := 'RP8InventoryDepartments'
  else if iTableId = tblCustomers then
    Result := 'RP8Customers'
  else if iTableId = tblVendors then
    Result := 'RP8InventoryVendors'
  else if iTableId = tblItems then
    Result := 'RP8InventoryItems'
  else if iTableId = tblInvoices then
    Result := 'RP8Invoices'
  else if iTableId = tblPOs then
    Result := 'RP8POs'
  else if iTableId = tblSOs then
    Result := 'RP8SOs'
  else if iTableId = tblFrmrVouchers then
    Result := 'RP8VouchersFormer'
  else if iTableId = tblPendVouchers then
    Result := 'RP8VouchersPending'
  else if iTableId = tblASNVouchers then
    Result := 'RP8VouchersASN'
  else if iTableId = tblMemos then
    Result := 'RP8Memos'
  else if iTableId = tblSlips then
    Result := 'RP8Slips'
  else if iTableId = tblSubLocDefs then
    Result := 'RP8SubLocDefs'
  else if iTableId = tblSubLocs then
    Result := 'RP8SubLocs'
  else if iTableId = tblMovNotes then
    Result := 'RP8MovementNotes'
  else if iTableId = tblMovOrders then
    Result := 'RP8MovementOrders'
  else if iTableId = tblTOs then
    Result := 'RP8TOs'
  else
    Result := 'RP8InvalidTable';
end;

function GetSubTableName(iSubTableId: integer): string;
begin
  case iSubTableId of
    ntblPOItems:      Result := 'RP8POItems';
    ntblInvoiceItems: Result := 'RP8InvoiceItem';
    ntblSOItems:      Result := 'RP8SOItems';
    ntblSODeposits:   Result := 'RP8SODeposits';
    ntblSOHistory:    Result := 'RP8SOHistory';
    ntblVoucherItems: Result := 'RP8VoucherItems';
    ntblMemoItems:    Result := 'RP8MemoItems';
    ntblSlipItems:    Result := 'RP8SlipItems';
    ntblMovNoteItems: Result := 'RP8MovementNoteItems';
    ntblMovOrdItems:  Result := 'RP8MovementOrderItems';
    ntblTOItems:      Result := 'RP8TOItems';
  end;
end;

end.
