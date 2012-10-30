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


  CreateIndex('DefaultCustomers',       'rp8customers',             'subid, filename, DocSeqNum');
  CreateIndex('DefaultDepartments',     'rp8inventorydepartments',  'subid, filename, DocSeqNum');
  CreateIndex('DefaultVendors',         'rp8inventoryvendors',      'subid, filename, DocSeqNum');
  CreateIndex('DefaultItems',           'rp8inventoryitems',        'subid, filename, DocSeqNum');
  CreateIndex('defaultinvoices',        'rp8invoices',              'subid, filename, DocSeqNum');
  CreateIndex('defaultpo',              'rp8pos',                   'subid, filename, DocSeqNum');
  CreateIndex('defaultso',              'rp8sos',                   'subid, filename, DocSeqNum');
  CreateIndex('defaultformervouchers',  'rp8vouchersformer',        'subid, filename, DocSeqNum');
  CreateIndex('defaultpendingvouchers', 'rp8voucherspending',       'subid, filename, DocSeqNum');
  CreateIndex('defaultasns',            'rp8vouchersasn',           'subid, filename, DocSeqNum');
  CreateIndex('defaultmemos',           'rp8memos',                 'subid, filename, DocSeqNum');
  CreateIndex('defaultslips',           'rp8slips',                 'subid, filename, DocSeqNum');
  CreateIndex('defaultsublocdefs',      'rp8sublocdefs',            'subid, filename, DocSeqNum');
  CreateIndex('defaultsublocs',         'rp8sublocs',               'subid, filename, DocSeqNum', false);
  CreateIndex('defaultmovementnotes',   'rp8movementnotes',         'subid, filename, DocSeqNum');
  CreateIndex('defaultmovementorders',  'rp8movementorders',        'subid, filename, DocSeqNum');
  CreateIndex('defaulttos',             'rp8tos',                   'subid, filename, DocSeqNum');

  CreateIndex('defaultpoitems',             'rp8poitems',             'subid, filename, DocSeqNum, SubDocSeqNum');
  CreateIndex('defaultinvoiceitems',        'rp8invoiceitem',         'subid, filename, DocSeqNum, SubDocSeqNum');
  CreateIndex('defaultinvoicetenders',      'rp8invoicetenders',      'subid, filename, DocSeqNum, SubDocSeqNum');
  CreateIndex('defaultsoitems',             'rp8soitems',             'subid, filename, DocSeqNum, SubDocSeqNum');
  CreateIndex('defaultsodeposits',          'rp8sodeposits',          'subid, filename, DocSeqNum, SubDocSeqNum');
  CreateIndex('defaultsohistory',           'rp8sohistory',           'subid, filename, DocSeqNum, SubDocSeqNum');
  CreateIndex('defaultvoucheritems',        'rp8voucheritems',        'subid, filename, DocSeqNum, SubDocSeqNum');
  CreateIndex('defaultmemoitems',           'rp8memoitems',           'subid, filename, DocSeqNum, SubDocSeqNum');
  CreateIndex('defaultslipitems',           'rp8slipitems',           'subid, filename, DocSeqNum, SubDocSeqNum');
  CreateIndex('defaultmovementnoteitems',   'rp8movementnoteitems',   'subid, filename, DocSeqNum, SubDocSeqNum');
  CreateIndex('defaultmovementorderitems',  'rp8movementorderitems',  'subid, filename, DocSeqNum, SubDocSeqNum');
  CreateIndex('defaulttoitems',             'rp8toitems',             'subid, filename, DocSeqNum, SubDocSeqNum');
  CreateIndex('defaultinventoryqtys',       'rp8inventoryqtys',       'subid, filename, DocSeqNum, storeno');
  CreateIndex('defaultinventorypricelevels','rp8inventorypricelevels','subid, filename, DocSeqNum, pricelevel');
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
