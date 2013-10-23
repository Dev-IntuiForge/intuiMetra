unit uIndices;

interface

uses
  SysUtils, StrUtils, Character;

procedure CreateIndices();
procedure CreateIndex(strIndexName: string; strTableName: string; strFields: string; bUnique: boolean = true);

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

  frmDatastore.uniSQLCreateIndices.Execute;
end;

procedure CreateIndices();
begin
  //DropIndices();


  // Customers
  CreateIndex('DefaultCustomers',            'rp8customers',             'subid, filename, DocSeqNum');

  CreateIndex('CustomersSid',                'rp8customers',             'subid, custsid', false);
  CreateIndex('CustomersSidAlpha',           'rp8customers',             'subid, custsid_alpha', false);

  // Departments
  CreateIndex('DefaultDepartments',          'rp8inventorydepartments',  'subid, filename, DocSeqNum');

  CreateIndex('DepartmentsSubDcs',           'rp8inventorydepartments',  'subid, dcs', false);

  // Vendors
  CreateIndex('DefaultVendors',              'rp8inventoryvendors',      'subid, filename, DocSeqNum');

  CreateIndex('InvnVendorsVc',               'rp8inventoryvendors',      'subid, vendorcode', false);

  // Items
  CreateIndex('DefaultItems',                'rp8inventoryitems',        'subid, filename, DocSeqNum');
  CreateIndex('defaultinventorylookup',      'rp8inventoryitems',        'subid, filename, DocSeqNum, itemsid');
  CreateIndex('defaultinventoryqtys',        'rp8inventoryqtys',         'subid, filename, DocSeqNum, storeno');
  CreateIndex('defaultinventorypricelevels', 'rp8inventorypricelevels',  'subid, filename, DocSeqNum, pricelevel');

  CreateIndex('ItemsSidVcDcs',               'rp8inventoryitems',        'subid, itemsid, vendorcode, dcs', false);
  CreateIndex('InvnQtySubStore',             'rp8inventoryqtys',         'subid, storeno', false);
  CreateIndex('InvnQtySubSid',               'rp8inventoryqtys',         'subid, itemsid', false);
  CreateIndex('InvnPriceLevels',             'rp8inventorypricelevels',  'subid, itemsid, pricelevel', false);

  // Invoices
  CreateIndex('defaultinvoices',             'rp8invoices',              'subid, filename, DocSeqNum');
  CreateIndex('defaultinvoicelookup',        'rp8invoices',              'subid, filename, DocSeqNum, docsid, docdate');
  CreateIndex('defaultinvoiceitems',         'rp8invoiceitem',           'subid, filename, DocSeqNum, SubDocSeqNum');
  CreateIndex('defaultinvoicetenders',       'rp8invoicetenders',        'subid, filename, DocSeqNum, SubDocSeqNum');

  CreateIndex('InvoiceSubStoreSid',          'rp8invoices',              'subid, store, docsid', false);
  CreateIndex('InvoiceSubStoreSidAlpha',     'rp8invoices',              'subid, store, docsid_alpha', false);
  CreateIndex('InvoiceItemsDocRef',          'rp8invoiceitem',           'subid, docref', false);
  CreateIndex('InvoiceTendersRefType',       'rp8invoicetenders',        'subid, docref, tendertype', false);
  CreateIndex('InvoiceTendersRefSeq',        'rp8invoicetenders',        'subid, docref, docseqnum', false);

  // POs
  CreateIndex('defaultpo',                   'rp8pos',                   'subid, filename, DocSeqNum');
  CreateIndex('defaultpoitems',              'rp8poitems',               'subid, filename, DocSeqNum, SubDocSeqNum');

  // SOs
  CreateIndex('defaultso',                   'rp8sos',                   'subid, filename, DocSeqNum');
  CreateIndex('defaultsoitems',              'rp8soitems',               'subid, filename, DocSeqNum, SubDocSeqNum');
  CreateIndex('defaultsodeposits',           'rp8sodeposits',            'subid, filename, DocSeqNum, SubDocSeqNum');
  CreateIndex('defaultsohistory',            'rp8sohistory',             'subid, filename, DocSeqNum, SubDocSeqNum');

  // Vouchers
  CreateIndex('defaultformervouchers',       'rp8vouchersformer',        'subid, filename, DocSeqNum');
  CreateIndex('defaultpendingvouchers',      'rp8voucherspending',       'subid, filename, DocSeqNum');
  CreateIndex('defaultasns',                 'rp8vouchersasn',           'subid, filename, DocSeqNum');
  CreateIndex('defaultvoucheritems',         'rp8voucheritems',          'subid, filename, DocSeqNum, SubDocSeqNum');

  CreateIndex('VoucherFormerSid',            'rp8vouchersformer',        'subid, docsid', false);
  CreateIndex('VoucherFormerSidAlpha',       'rp8vouchersformer',        'subid, docsid_alpha', false);
  CreateIndex('VoucherAsnSid',               'rp8vouchersasn',           'subid, docsid', false);
  CreateIndex('VoucherAsnSidAlpha',          'rp8vouchersasn',           'subid, docsid_alpha', false);
  CreateIndex('VoucherItemsRef',             'rp8voucheritems',          'subid, docref', false);

  // Memos
  CreateIndex('defaultmemos',                'rp8memos',                 'subid, filename, DocSeqNum');
  CreateIndex('defaultmemoitems',            'rp8memoitems',             'subid, filename, DocSeqNum, SubDocSeqNum');

  CreateIndex('MemosStoreSid',               'rp8memos',                 'subid, store, docsid', false);
  CreateIndex('MemosStoreSidAlpha',          'rp8memos',                 'subid, store, docsid_alpha', false);

  // Slips
  CreateIndex('defaultslips',                'rp8slips',                 'subid, filename, DocSeqNum');
  CreateIndex('defaultslipitems',            'rp8slipitems',             'subid, filename, DocSeqNum, SubDocSeqNum');

  // Sublocs
  CreateIndex('defaultsublocdefs',           'rp8sublocdefs',            'subid, filename, DocSeqNum');
  CreateIndex('defaultsublocs',              'rp8sublocs',               'subid, filename, DocSeqNum', false);

  // Movement Notes & Orders
  CreateIndex('defaultmovementnotes',        'rp8movementnotes',         'subid, filename, DocSeqNum');
  CreateIndex('defaultmovementorders',       'rp8movementorders',        'subid, filename, DocSeqNum');
  CreateIndex('defaultmovementnoteitems',    'rp8movementnoteitems',     'subid, filename, DocSeqNum, SubDocSeqNum');
  CreateIndex('defaultmovementorderitems',   'rp8movementorderitems',    'subid, filename, DocSeqNum, SubDocSeqNum');

  // TOs
  CreateIndex('defaulttos',                  'rp8tos',                   'subid, filename, DocSeqNum');
  CreateIndex('defaulttoitems',              'rp8toitems',               'subid, filename, DocSeqNum, SubDocSeqNum');

  // Employees
  CreateIndex('DefaultEmployees',            'rp8employees',             'subid, employeeno, employee', false);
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
