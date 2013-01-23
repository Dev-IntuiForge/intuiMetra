unit uSettings;

interface

uses
  uEdition,

  IniFiles;

type
  TSettings = class
  private
    m_Edition: TDatastoreEdition;
    strIniFile: string;

    strRpro8Path: string;
    intws: Integer;
    strDB: string;
    iUpdateDays: integer;

    bPreferences: Boolean;
    bStores:      Boolean;
    bEmployees:   Boolean;

    bInventory:   Boolean;
    bCustomers:   Boolean;
    bInvoices:    Boolean;
    bPOs:         Boolean;
    bSalesOrders: Boolean;
    bVouchers:    Boolean;
    bMemos:       Boolean;
    bSlips:       Boolean;
    bMoveNotes:   Boolean;
    bMoveOrders:  Boolean;
    bTOs:         Boolean;
    bSubLocs:     Boolean;

    bUseRproSubNo: boolean;
    bAlwaysRunDbMaint: boolean;
    iSubId:       integer;
    strSubName:   string;

    iRecordCutoff: integer;

    iLogDays: integer;

    bAlwaysRunDeltaQtyUpdate: boolean;

    strServerAddress: String;

  private
    procedure SetEditionSettings();

  public
    { Properties }
    property Rpro8Path:          string  read strRpro8Path write strRpro8Path;
    property WS:                 Integer Read intWS        write intws;
    property DB:                 string  read strDB        write strDB;
    property DaysToUpdate:       integer read iUpdateDays  write iUpdateDays;

    property IncludePreferences: boolean read bPreferences write bPreferences;
    property IncludeStores:      boolean read bStores      write bStores;
    property IncludeEmployees:   boolean read bEmployees   write bEmployees;

    property IncludeInventory:   boolean read bInventory   write bInventory;
    property IncludeCustomers:   boolean read bCustomers   write bCustomers;
    property IncludeInvoices:    boolean read bInvoices    write bInvoices;
    property IncludePOs:         boolean read bPOs         write bPOs;
    property IncludeSalesOrders: boolean read bSalesOrders write bSalesOrders;
    property IncludeVouchers:    boolean read bVouchers    write bVouchers;
    property IncludeMemos:       boolean read bMemos       write bMemos;
    property IncludeSlips:       boolean read bSlips       write bSlips;
    property IncludeMoveNotes:   boolean read bMoveNotes   write bMoveNotes;
    property IncludeMoveOrders:  boolean read bMoveOrders  write bMoveOrders;
    property IncludeTOs:         boolean read bTOs         write bTOs;
    property IncludeSubLocs:     boolean read bSubLocs     write bSubLocs;

    property UseRproSubId:       boolean read bUseRproSubNo write bUseRproSubNo;
    property SubID:              integer  read iSubId       write iSubId;
    property SubName:            string   read strSubName   write strSubName;

    property RecordWriteCutoff:  integer read iRecordCutoff write iRecordCutoff;
    property AlwaysRunDbMaint:   boolean read bAlwaysRunDbMaint write bAlwaysRunDbMaint;

    property LogDays:            integer read iLogDays      write iLogDays;

    property AlwaysRunDeltaQtyUpdate: boolean read bAlwaysRunDeltaQtyUpdate write bAlwaysRunDeltaQtyUpdate;

    property Edition: TDatastoreEdition read m_Edition write m_Edition;

    Property ServerAddress:       String read strServerAddress;

    { Methods }
    function LoadSettings(strNewIniFile: string): Boolean;
    function WriteSettings(): Boolean;

  end;

implementation

// Load settings from an Ini File
function TSettings.LoadSettings(strNewIniFile: string): Boolean;
var
  iniSettings: TIniFile;

  iEdition: integer;
begin
  // Ensure Ini file is valid
  if strNewIniFile = '' then
  begin
    Result := false;
    Exit; // File path does not exist
  end;
  //showmessage('ini file: '+strNewIniFile);
  // Load Ini File
  iniSettings := TIniFile.Create(strNewIniFile);
  strIniFile := strNewIniFile;

  // Load Settings
  strRpro8Path  := iniSettings.ReadString( 'RetailPro', 'Rpro8Path',    'C:\Retail');
  intWS         := iniSettings.ReadInteger( 'RetailPro', 'WS',                    1);
  strDB         := 'PG';
  //showmessage('strDB: '+strDB);
  iUpdateDays   := iniSettings.ReadInteger('RetailPro', 'DaysToUpdate', 0);

  bPreferences  := true;
  bStores       := iniSettings.ReadBool('Areas', 'Stores',              true);
  bEmployees    := iniSettings.ReadBool('Areas', 'Employees',           true);
  bInventory    := iniSettings.ReadBool('Areas', 'IncludeInventory',    true);
  bCustomers    := iniSettings.ReadBool('Areas', 'IncludeCustomers',    true);
  bInvoices     := iniSettings.ReadBool('Areas', 'IncludeInvoices',     true);
  bPOs          := iniSettings.ReadBool('Areas', 'IncludePOs',          true);
  bSalesOrders  := iniSettings.ReadBool('Areas', 'IncludeSalesOrders',  true);
  bVouchers     := iniSettings.ReadBool('Areas', 'IncludeVouchers',     true);
  bMemos        := iniSettings.ReadBool('Areas', 'IncludeMemos',        true);
  bSlips        := iniSettings.ReadBool('Areas', 'IncludeSlips',        true);
  bMoveNotes    := iniSettings.ReadBool('Areas', 'IncludeMoveNotes',    true);
  bMoveOrders   := iniSettings.ReadBool('Areas', 'IncludeMoveOrders',   true);
  bTOs          := iniSettings.ReadBool('Areas', 'IncludeTOs',          true);
  bSubLocs      := iniSettings.ReadBool('Areas', 'IncludeSubLocs',      true);

  bUseRproSubNo := iniSettings.ReadBool(    'Default', 'UseRproSubId',  true);
  iSubID        := iniSettings.ReadInteger( 'Default', 'SubId',         -1);
  strSubName    := iniSettings.ReadString(  'Default', 'SubName',       'Unused');

  iRecordCutoff := iniSettings.ReadInteger('Default', 'WriteAfterRecordCount', 10000);

  LogDays       := iniSettings.ReadInteger('Logging', 'LogDaysToKeep', 30);

  bAlwaysRunDbMaint := iniSettings.ReadBool('Default', 'AlwaysRunDbMaint', false);
  bAlwaysRunDeltaQtyUpdate := iniSettings.ReadBool('Default', 'AlwaysRunDeltaQtyUpdate', false);

  strServerAddress := iniSettings.ReadString(  'Default', 'ServerAddress','LocalHost');

  iEdition       := iniSettings.ReadInteger('Default', 'Edition', 0);
  if iEdition = 1 then Edition := deMultiSub
  else
  begin
    Edition := deSingleSub;
  end;

  SetEditionSettings();

  // Release Ini File
  iniSettings.Free;

  Result := true;
end;

// Write current settings into an Ini File, creating the Ini file if it does
// not exist
function TSettings.WriteSettings(): Boolean;
var
  iniSettings: TIniFile;
begin
  // Ensure Ini file is valid
  if strIniFile = '' then
  begin
    Result := false;
    Exit; // File path does not exist
  end;

  // Load Ini File
  iniSettings := TIniFile.Create(strIniFile);

 // Load Settings
  iniSettings.WriteString( 'RetailPro', 'Rpro8Path',    strRpro8Path);
  iniSettings.WriteInteger('RetailPro', 'DaysToUpdate', iUpdateDays);

  iniSettings.WriteBool('Areas', 'IncludeInventory',    bInventory);
  iniSettings.WriteBool('Areas', 'IncludeCustomers',    bCustomers);
  iniSettings.WriteBool('Areas', 'IncludeInvoices',     bInvoices);
  iniSettings.WriteBool('Areas', 'IncludePOs',          bPOs);
  iniSettings.WriteBool('Areas', 'IncludeSalesOrders',  bSalesOrders);
  iniSettings.WriteBool('Areas', 'IncludeVouchers',     bVouchers);
  iniSettings.WriteBool('Areas', 'IncludeMemos',        bMemos);
  iniSettings.WriteBool('Areas', 'IncludeSlips',        bSlips);
  iniSettings.WriteBool('Areas', 'IncludeMoveNotes',    bMoveNotes);
  iniSettings.WriteBool('Areas', 'IncludeMoveOrders',   bMoveOrders);
  iniSettings.WriteBool('Areas', 'IncludeTOs',          bTOs);
  iniSettings.WriteBool('Areas', 'IncludeSubLocs',      bSubLocs);

  iniSettings.WriteBool(    'Default', 'UseRproSubId',  bUseRproSubNo);
  iniSettings.WriteInteger( 'Default', 'SubId',         iSubID);
  iniSettings.WriteString(  'Default', 'SubName',       strSubName);

  iniSettings.WriteInteger('Default', 'WriteAfterRecordCount', iRecordCutoff);

  iniSettings.WriteInteger('Logging', 'LogDaysToKeep', iLogDays);
  iniSettings.WriteBool('Default', 'AlwaysRunDbMaint', bAlwaysRunDbMaint);
  iniSettings.WriteBool('Default', 'AlwaysRunDeltaQtyUpdate', bAlwaysRunDeltaQtyUpdate);

  if Edition = deMultiSub then iniSettings.WriteInteger('Default', 'Edition', 1)
                          else iniSettings.WriteInteger('Default', 'Edition', 0);


  // Release Ini File
  iniSettings.Free;

  Result := true;
end;

procedure TSettings.SetEditionSettings();
begin
  if Edition = deSingleSub then
  begin
    iSubId := 0;
    bUseRproSubNo := false;
  end
  else if Edition = deMultiSub then
  begin
    // Settings to not need to be altered
  end;
end;

end.
