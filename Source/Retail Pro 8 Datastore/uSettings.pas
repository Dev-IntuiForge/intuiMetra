unit uSettings;

interface

uses
  uEdition,

  IniFiles, PrjConst;

type
  TSettings = class
  private
    m_Edition: TDatastoreEdition;
    strIniFile: string;

    strRpro8Path: string;
    iWorkStation: Integer;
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

    m_strServerAddress : String;
    m_iServerPort      : Integer;

    m_InvnDailyQtyAutoPrune : Boolean;
    m_InvnDailyQtyPruneDays : Integer;

  private
    procedure SetEditionSettings();

  public
    { Properties }
    property Rpro8Path:          string  read strRpro8Path write strRpro8Path;
    property WS:                 Integer Read iWorkStation write iWorkStation;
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

    property ServerAddress:      String  read m_strServerAddress write m_strServerAddress;
    property ServerPort:         Integer read m_iServerPort      write m_iServerPort;

    property InvnDailyQtyAutoPrune: Boolean read m_InvnDailyQtyAutoPrune write m_InvnDailyQtyAutoPrune;
    property InvnDailyQtyPruneDays: Integer read m_InvnDailyQtyPruneDays write m_InvnDailyQtyPruneDays;

    property IniFile: String read strIniFile;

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
  iWorkStation  := iniSettings.ReadInteger('RetailPro', 'WS',           1);
  strDB         := 'PG';
  //showmessage('strDB: '+strDB);
  iUpdateDays   := iniSettings.ReadInteger('RetailPro', SDaysToUpdate, 0);

  bPreferences  := true;
  bStores       := iniSettings.ReadBool(SAreas, SStores,              true);
  bEmployees    := iniSettings.ReadBool(SAreas1, 'Employees',           true);
  bInventory    := iniSettings.ReadBool(SAreas2, 'IncludeInventory',    true);
  bCustomers    := iniSettings.ReadBool(SAreas3, 'IncludeCustomers',    true);
  bInvoices     := iniSettings.ReadBool(SAreas4, 'IncludeInvoices',     true);
  bPOs          := iniSettings.ReadBool(SAreas5, 'IncludePOs',          true);
  bSalesOrders  := iniSettings.ReadBool(SAreas6, 'IncludeSalesOrders',  true);
  bVouchers     := iniSettings.ReadBool(SAreas7, 'IncludeVouchers',     true);
  bMemos        := iniSettings.ReadBool(SAreas8, 'IncludeMemos',        true);
  bSlips        := iniSettings.ReadBool(SAreas9, 'IncludeSlips',        true);
  bMoveNotes    := iniSettings.ReadBool(SAreas10, 'IncludeMoveNotes',    true);
  bMoveOrders   := iniSettings.ReadBool(SAreas11, 'IncludeMoveOrders',   true);
  bTOs          := iniSettings.ReadBool(SAreas12, 'IncludeTOs',          true);
  bSubLocs      := iniSettings.ReadBool(SAreas13, 'IncludeSubLocs',      true);

  bUseRproSubNo := iniSettings.ReadBool(    'Default', 'UseRproSubId',  true);
  iSubID        := iniSettings.ReadInteger( 'Default', 'SubId',         -1);
  strSubName    := iniSettings.ReadString(  'Default', 'SubName',       'Unused');

  iRecordCutoff := iniSettings.ReadInteger('Default', 'WriteAfterRecordCount', 10000);

  LogDays       := iniSettings.ReadInteger('Logging', 'LogDaysToKeep', 30);

  bAlwaysRunDbMaint := iniSettings.ReadBool('Default', 'AlwaysRunDbMaint', false);
  bAlwaysRunDeltaQtyUpdate := iniSettings.ReadBool('Default', 'AlwaysRunDeltaQtyUpdate', false);

  m_strServerAddress := iniSettings.ReadString('Default', 'ServerAddress', 'localhost');
  m_iServerPort      := iniSettings.ReadInteger('Default', 'ServerPort', 5432);

  m_InvnDailyQtyAutoPrune := iniSettings.ReadBool('InvnDailyQty', 'AutoPrune', true);
  m_InvnDailyQtyPruneDays := iniSettings.ReadInteger('InvnDailyQty', 'AutoPruneDays', 365);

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

  // Save Settings
  iniSettings.WriteString( 'RetailPro', 'Rpro8Path',    strRpro8Path);
  iniSettings.WriteInteger('RetailPro', 'WS',           iWorkStation);
  iniSettings.WriteInteger('RetailPro', SDaysToUpdate1, iUpdateDays);

  iniSettings.WriteBool(SAreas14, 'IncludeInventory',    bInventory);
  iniSettings.WriteBool(SAreas15, 'IncludeCustomers',    bCustomers);
  iniSettings.WriteBool(SAreas16, 'IncludeInvoices',     bInvoices);
  iniSettings.WriteBool(SAreas17, 'IncludePOs',          bPOs);
  iniSettings.WriteBool(SAreas18, 'IncludeSalesOrders',  bSalesOrders);
  iniSettings.WriteBool(SAreas19, 'IncludeVouchers',     bVouchers);
  iniSettings.WriteBool(SAreas20, 'IncludeMemos',        bMemos);
  iniSettings.WriteBool(SAreas21, 'IncludeSlips',        bSlips);
  iniSettings.WriteBool(SAreas22, 'IncludeMoveNotes',    bMoveNotes);
  iniSettings.WriteBool(SAreas23, 'IncludeMoveOrders',   bMoveOrders);
  iniSettings.WriteBool(SAreas24, 'IncludeTOs',          bTOs);
  iniSettings.WriteBool(SAreas25, 'IncludeSubLocs',      bSubLocs);

  iniSettings.WriteBool(    'Default', 'UseRproSubId',  bUseRproSubNo);
  iniSettings.WriteInteger( 'Default', 'SubId',         iSubID);
  iniSettings.WriteString(  'Default', 'SubName',       strSubName);

  iniSettings.WriteInteger('Default', 'WriteAfterRecordCount', iRecordCutoff);

  iniSettings.WriteInteger('Logging', 'LogDaysToKeep', iLogDays);
  iniSettings.WriteBool('Default', 'AlwaysRunDbMaint', bAlwaysRunDbMaint);
  iniSettings.WriteBool('Default', 'AlwaysRunDeltaQtyUpdate', bAlwaysRunDeltaQtyUpdate);

  iniSettings.WriteString( 'Default', 'ServerAddress', m_strServerAddress);
  iniSettings.WriteInteger('Default', 'ServerPort',    m_iServerPort);

  iniSettings.WriteBool('InvnDailyQty', 'AutoPrune', m_InvnDailyQtyAutoPrune);
  iniSettings.WriteInteger('InvnDailyQty', 'AutoPruneDays', m_InvnDailyQtyPruneDays);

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
