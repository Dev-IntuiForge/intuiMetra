unit uIndices;

interface

uses
  { Event Logging }
  uDsEventLog,

  { VCL }
  System.SysUtils, System.StrUtils, System.Character;

procedure CreateIndices();
procedure CreateIndex(strIndexName: string; strTableName: string; strFields: string; bUnique: boolean = true);
procedure CreatePrimaryKey(strIndexName: String; strTableName: String; strFields: String);

procedure DropIndices();
procedure DropIndex(strIndexName: string);

implementation

uses uFrmDatastore;

procedure CreateIndex(strIndexName: string; strTableName: string; strFields: string; bUnique: boolean = true);
var
  strUniquePart: string;
begin
  with frmDatastore.queryFindIndex do
  begin
    Close;
    ParamByName('IndexName').AsString := ToLower(strIndexName);
    Execute;

    if RecordCount > 0 then exit;
  end;

  if bUnique then strUniquePart := 'UNIQUE '
  else strUniquePart := '';

  with frmDatastore.uniSQLCreateIndices do
  begin
    SQL.Clear;
    SQL.Add('CREATE ' + strUniquePart + 'INDEX ' + strIndexName);
    SQL.Add('  ON rp8datastore.' + strTableName);
    SQL.Add('  USING btree');
    SQL.Add('  (' + strFields + ');');
  end;
//  frmDatastore.uniSQLCreateIndices.ParamByName('IndexName').AsString := strIndexName;
//  frmDatastore.uniSQLCreateIndices.ParamByName('TableName').AsString := 'rp8datastore.' + strTableName;
//  frmDatastore.uniSQLCreateIndices.SQL[3] := '  (' + strFields + ');';

  // Create the Index
  try
    frmDatastore.uniSQLCreateIndices.Execute;
    LogDsEvent(False, 'Indices', 'Created index ' + strIndexName);
  except on e: exception do
    begin
      LogDsEvent(true, 'Indices', 'Failed to create index ' + strIndexName + ': ' + e.Message);
    end;
  end;
end;

procedure CreatePrimaryKey(strIndexName: String; strTableName: String; strFields: String);
begin
  with frmDatastore.queryFindIndex do
  begin
    Close;
    ParamByName('IndexName').AsString := ToLower(strIndexName);
    Execute;

    if RecordCount > 0 then exit;
  end;

  with frmDatastore.uniSQLCreateIndices do
  begin
    SQL.Clear;
    SQL.Add('ALTER TABLE ' + strTableName + ' ADD CONSTRAINT ' + strIndexName + ' PRIMARY KEY (' + strFields + ');');
  end;

  // Create the Primary Key
  try
    frmDatastore.uniSQLCreateIndices.Execute;
    LogDsEvent(False, 'Indices', 'Created primary key ' + strIndexName);
  except on e: exception do
    begin
      LogDsEvent(true, 'Indices', 'Failed to create primary key ' + strIndexName + ': ' + e.Message);
    end;
  end;
end;

procedure CreateIndices();
begin
  // Customers
  CreatePrimaryKey('pkCustomers',            'rp8customers',             'subid, filename, DocSeqNum');

  CreateIndex('CustomersSid',                'rp8customers',             'subid, custsid', false);
  CreateIndex('CustomersSidAlpha',           'rp8customers',             'subid, custsid_alpha', false);

  // Departments
  CreatePrimaryKey('pkDepartments',          'rp8inventorydepartments',  'subid, filename, DocSeqNum');

  CreateIndex('DepartmentsSubDcs',           'rp8inventorydepartments',  'subid, dcs', false);

  // Vendors
  CreatePrimaryKey('pkVendors',              'rp8inventoryvendors',      'subid, filename, DocSeqNum');

  CreateIndex('InvnVendorsVc',               'rp8inventoryvendors',      'subid, vendorcode', false);

  // Items
  CreatePrimaryKey('pkInventoryItems',       'rp8inventoryitems',        'subid, DocSeqNum');
  CreateIndex('defaultinventorylookup',      'rp8inventoryitems',        'subid, filename, DocSeqNum, itemsid');
  CreateIndex('ItemsSidVcDcs',               'rp8inventoryitems',        'subid, itemsid, vendorcode, dcs', false);

  CreatePrimaryKey('pkInventoryQtys',        'rp8inventoryqtys',         'subid, DocSeqNum, storeno');
  CreateIndex('InvnQtySubStore',             'rp8inventoryqtys',         'subid, storeno', false);
  CreateIndex('InvnQtySubSid',               'rp8inventoryqtys',         'subid, itemsid', false);

  CreatePrimaryKey('pkInventoryPriceLevels', 'rp8inventorypricelevels',  'subid, DocSeqNum, pricelevel');
  CreateIndex('InvnPriceLevels',             'rp8inventorypricelevels',  'subid, itemsid, pricelevel', false);

  // Invoices
  CreatePrimaryKey('pkInvoices',             'rp8invoices',              'subid, filename, DocSeqNum');
  CreateIndex('defaultinvoicelookup',        'rp8invoices',              'subid, filename, DocSeqNum, docsid, docdate');
  CreateIndex('InvoiceSubStoreSid',          'rp8invoices',              'subid, store, docsid', false);
  CreateIndex('InvoiceSubStoreSidAlpha',     'rp8invoices',              'subid, store, docsid_alpha', false);
  CreateIndex('idxDocDateDocSID',            'rp8invoices',              'docdate, docsid', false);

  CreatePrimaryKey('pkInvoiceItems',         'rp8invoiceitem',           'subid, filename, DocSeqNum, SubDocSeqNum');
  CreateIndex('InvoiceItemsDocRef',          'rp8invoiceitem',           'subid, docref', false);
  CreateIndex('idxDocrefItemSID',            'rp8invoiceitem',           'docref, itemsid', False);
  CreateIndex('idxItemSIDDocRef',            'rp8invoiceitem',           'itemsid, docref', False);

  CreatePrimaryKey('pkInvoiceTenders',       'rp8invoicetenders',        'subid, filename, DocSeqNum, SubDocSeqNum');
  CreateIndex('InvoiceTendersRefType',       'rp8invoicetenders',        'subid, docref, tendertype', false);
  CreateIndex('InvoiceTendersRefSeq',        'rp8invoicetenders',        'subid, docref, docseqnum', false);

  // POs
  CreatePrimaryKey('pkPOs',                  'rp8pos',                   'subid, filename, DocSeqNum');

  CreatePrimaryKey('pkPOItems',              'rp8poitems',               'subid, filename, DocSeqNum, SubDocSeqNum');

  // SOs
  CreatePrimaryKey('pkSOs',                  'rp8sos',                   'subid, filename, DocSeqNum');

  CreatePrimaryKey('pkSOItems',              'rp8soitems',               'subid, filename, DocSeqNum, SubDocSeqNum');
  CreatePrimaryKey('pkSODeposits',           'rp8sodeposits',            'subid, filename, DocSeqNum, SubDocSeqNum');
  CreatePrimaryKey('pkSOHistory',            'rp8sohistory',             'subid, filename, DocSeqNum, SubDocSeqNum');

  // Vouchers
  CreatePrimaryKey('pkFormerVouchers',       'rp8vouchersformer',        'subid, filename, DocSeqNum');

  CreatePrimaryKey('pkPendingVouchers',      'rp8voucherspending',       'subid, filename, DocSeqNum');
  CreatePrimaryKey('pkASNs',                 'rp8vouchersasn',           'subid, filename, DocSeqNum');
  CreatePrimaryKey('pkVoucherItems',         'rp8voucheritems',          'subid, filename, DocSeqNum, SubDocSeqNum');

  CreateIndex('VoucherFormerSid',            'rp8vouchersformer',        'subid, docsid', false);
  CreateIndex('VoucherFormerSidAlpha',       'rp8vouchersformer',        'subid, docsid_alpha', false);
  CreateIndex('VoucherAsnSid',               'rp8vouchersasn',           'subid, docsid', false);
  CreateIndex('VoucherAsnSidAlpha',          'rp8vouchersasn',           'subid, docsid_alpha', false);
  CreateIndex('VoucherItemsRef',             'rp8voucheritems',          'subid, docref', false);

  // Memos
  CreatePrimaryKey('pkMemos',                'rp8memos',                 'subid, filename, DocSeqNum');
  CreatePrimaryKey('pkMemoItems',            'rp8memoitems',             'subid, filename, DocSeqNum, SubDocSeqNum');

  CreateIndex('MemosStoreSid',               'rp8memos',                 'subid, store, docsid', false);
  CreateIndex('MemosStoreSidAlpha',          'rp8memos',                 'subid, store, docsid_alpha', false);

  // Slips
  CreatePrimaryKey('pkSslips',                'rp8slips',                'subid, filename, DocSeqNum');
  CreatePrimaryKey('pkSlipItems',            'rp8slipitems',             'subid, filename, DocSeqNum, SubDocSeqNum');

  // Sublocs
  CreatePrimaryKey('pkSublocDefs',           'rp8sublocdefs',            'subid, filename, DocSeqNum');
  CreatePrimaryKey('pkSublocs',              'rp8sublocs',               'subid, filename, DocSeqNum');

  // Movement Notes & Orders
  CreatePrimaryKey('pkMovementNotes',        'rp8movementnotes',         'subid, filename, DocSeqNum');
  CreatePrimaryKey('pkMovementOrders',       'rp8movementorders',        'subid, filename, DocSeqNum');
  CreatePrimaryKey('pkMovementNoteItems',    'rp8movementnoteitems',     'subid, filename, DocSeqNum, SubDocSeqNum');
  CreatePrimaryKey('pkMovementOrderItems',   'rp8movementorderitems',    'subid, filename, DocSeqNum, SubDocSeqNum');

  // TOs
  CreatePrimaryKey('pkTOs',                  'rp8tos',                   'subid, filename, DocSeqNum');
  CreatePrimaryKey('pkTOIems',              'rp8toitems',                'subid, filename, DocSeqNum, SubDocSeqNum');

  // Employees
  CreatePrimaryKey('pkEmployees',            'rp8employees',             'subid, employeeno, employee');
end;

procedure DropIndex(strIndexName: string);
begin
  with frmDatastore.uniSQLDropIndices do
  begin
    SQL.Clear;
    SQL.Add('DROP INDEX IF EXISTS rp8datastore.' + strIndexName);

    Execute;
  end;
end;

procedure DropIndices();
begin
  DropIndex('DefaultCustomers');
  DropIndex('DefaultDepartments');
  DropIndex('DefaultVendors');
  DropIndex('DefaultItems');
  DropIndex('defaultinvoices');
  DropIndex('defaultpo');
  DropIndex('defaultso');
  DropIndex('defaultformervouchers');
  DropIndex('defaultpendingvouchers');
  DropIndex('defaultasns');
  DropIndex('defaultmemos');
  DropIndex('defaultslips');
  DropIndex('defaultsublocdefs');
  DropIndex('defaultsublocs');
  DropIndex('defaultmovementnotes');
  DropIndex('defaultmovementorders');
  DropIndex('defaulttos');

  DropIndex('defaultpoitems');
  DropIndex('defaultinvoiceitems');
  DropIndex('defaultinvoicetenders');
  DropIndex('defaultsoitems');
  DropIndex('defaultsodeposits');
  DropIndex('defaultsohistory');
  DropIndex('defaultvoucheritems');
  DropIndex('defaultmemoitems');
  DropIndex('defaultslipitems');
  DropIndex('defaultmovementnoteitems');
  DropIndex('defaultmovementorderitems');
  DropIndex('defaulttoitems');
  DropIndex('defaultinventoryqtys');
  DropIndex('defaultinventorypricelevels');
end;

end.
