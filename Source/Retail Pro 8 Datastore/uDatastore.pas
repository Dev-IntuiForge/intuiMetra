unit uDatastore;

interface

uses
  uDatabaseSQL,
  uDatabasePG,
  uDatabaseHandler,
  uStoreManager,
  uSettings,
  RDA2_TLB,
  uTable,
  uCommon,
  uIndices,
  uFrmPGDatastoreCopy,
  uDBMaintenance,
  uRproHelper,
  uRpro,
  uFrmDatastoreLogger,
  uTableFunctions,
  uTableBuilder,
  uDatastoreStatistics,
  uDeltaQtyUpdater,
  uEdition,

  SysUtils, DateUtils, MSXML_TLB, Forms, Variants, Uni, Classes, IniFiles,
  Dialogs, DB, Windows, Character, PrjConst;

type
  TDatastore = class
  private
    // Primary Variables
    m_Rda2Server : IRdaDb;
    m_Edition: TDatastoreEdition;

    //Database: TDatabaseHandler;
    StoreManager: TStoreManager;

    DatabasePG:  TDatabasePG;
    m_Settings: TSettings;
    m_DeltaQtyUpdater: TDeltaQtyUpdater;

    m_iRecordCutoff: integer;
    m_iDefaultDaysToUpdate: integer;

    m_iCurrentSubId: integer;
    m_strCurrentSubName: string;

    m_bRebuildMode: boolean;

    m_OutputFile: TStringList;
    m_OutputFileSub1: TStringList;
    m_OutputFileSub2: TStringList;
    m_OutputFileSub3: TStringList;
    m_strOutputDelimiter: string;

    m_bSubTable1Active: boolean;
    m_strSubTable1Name: string;

    m_bSubTable2Active: boolean;
    m_strSubTable2Name: string;

    m_bSubTable3Active: boolean;
    m_strSubTable3Name: string;

    m_bRunDBMaint: boolean;

    // Datastore Runtime Options
    m_bAlwaysRebuild: boolean; // Always delete data and rebuild
    m_bCurrentBuildIsUpdate: boolean;

    // Error Handling
    m_bSuppressErrors: boolean;
    ListErrors: TStringList;

    m_bIsProcessing: boolean;

    // Special Build Month things
    m_bBuildMonth: boolean;
    m_iBuildMonth: integer;
    m_iBuildMonthYear: integer;
    m_iBuildMonthTableId: integer;

    // Stats
    m_dsStats: TDatastoreStatistics;

  { Methods }
  public
    property SuppressErrors: boolean read m_bSuppressErrors write m_bSuppressErrors;
    property DsStats: TDatastoreStatistics read m_dsStats;

    procedure ResetLastUpdate(strTableName: string);
    procedure WriteLastUpdate(strTableName: string);

  private
    { Core Methods }
    procedure InitializeSettings(Settings: TSettings; iSubId: integer; strSubName: string);

    function Build(Settings: TSettings; bRebuild: boolean): boolean;
    function Update(iDays: integer; Settings: TSettings): boolean;
    function PrepareAndUpdateTable(iDays: integer; strSectionName: string; iTableId: integer): boolean;

    procedure StartWrite();
    procedure EndWrite();

    { Internal Tables }
    procedure SetupInternalTables();
    procedure SetupLastUpdateTable();
    procedure SetupLogTable();
    procedure SetupCommonTable();

    { Table Creation }
    function CreateTable(iTableId: integer): boolean;
    function CreateSubTables(): boolean;
    function BuildTable(RdaDocument: IRdaDocument; strTableName: string; bSubtable: boolean): boolean;

    function SetupSubtables(RdaTable: IRdaTable): boolean;

    { Table Updating }
    function UpdateTable(iTableId: integer; iUpdateDays: integer): boolean;
    function UpdateTableFromRpro(RdaTable: IRdaTable; iTableId: integer;  FieldList: IRdaCollection; iUpdateDays: integer; var iCurrentRecordCount: integer): boolean;

    function UpdateSubtables(RdaDocument: IRdaDocument; iDocSeqNum: integer; strFilename: string): boolean;
    function PopulateSubtable(Table: TUniTable; SubDoc: IRdaDocument; iDocSeqNum: integer; strId: string; OutputFile: TStringList; strFilename: string): boolean;
    function CloseSubtables(): boolean;

    function RunDatastoreCopy(OutputFile: TStringList; strTablename: string; iYear: integer = -1; iMonth: integer = -1): boolean;
    function SetTable(Table: TUniTable; strTablename: string; strFilename: string): boolean;

    { Specific Tables }
    procedure SetupPreferences();
    procedure PopulatePreferences();

    procedure SetupEmployees();
    procedure PopulateEmployees(XMLPref: IXMLDOMDocument);

    procedure SetupInventoryQtys();
    procedure PopulateInventoryQtys(RdaInvnDoc: IRdaDocument; iDocSeqNum: integer; var iRecordCutoffCount: integer; strFilename: string);

    procedure SetupPriceLevels();
    procedure PopulatePriceLevels(RdaInvnDoc: IRdaDocument; iDocSeqNum: integer; var iRecordCutoffCount: integer; iPriceLevels: integer; strFilename: string);

    procedure SetupTenders();
    procedure PopulateTenders(RdaInvoiceDoc: IRdaDocument; iDocSeqNum: integer; strFilename: string);

    { RDA }
    function ConnectRda(strRpro8Path: string; RPROWS: Integer=1): boolean;

    { Item Updating }
    function ValidRowForImport(RdaDoc: IRdaDocument; iTableId: integer; dtUpdateFrom: TDateTime): boolean;
    function IsModified(RdaDoc: IRdaDocument; iTableId: integer; iDocSeqNum: integer; strFilename: string): boolean;

    function RecordExists(RdaDocument: IRdaDocument; iTableId: integer; strFilename: string; iDocSeqNum: integer): boolean;

    { Delta Qty }
    procedure PrepareAndUpdateDeltaQtys(dtStart: TDateTime; dtEnd: TDateTime);

    { Maintenance }
    procedure ClearAllTables(iSubId: integer = -1);
    procedure ClearSelectedTables(iSubId: integer = -1);

    procedure DeleteFileData(iTableId: integer; strRproFilename: string; iSubId: integer);
    procedure DeleteMonthRelatedData();
    procedure DeleteMonth(strTablename: string; strRproFilename: string; iSubId: integer);

  public
    property RecordCuttoff: integer read m_iRecordCutoff write m_iRecordCutoff;
    property CurrentSubId: integer read m_iCurrentSubId;
    property IsProcessing: boolean read m_bIsProcessing;

    function Initialise(Settings: TSettings): boolean;
    procedure Shutdown();

    procedure Run(bRebuild: boolean; iDays: integer;
                  Settings: TSettings; iSubId: integer; strSubName: string; bAutoRun: boolean;
                  bBuildMonth: boolean = false; strArea: string = ''; iYear: integer = 0; iMonth: integer = 0);
    function GetRproSubId(): integer;

    procedure UpdateLog(strMessage: string);
    procedure LogError(strDetails: string; strError: string);

    procedure UpdateDeltaQtys(dtStart: TDateTime; dtEnd: TDateTime);
  end;

implementation

uses uFrmDatastore;

function TDatastore.Initialise(Settings: TSettings): boolean;
var
  strRproPathToUse: string;
  strErrorMessage: string;
begin
  // Create Objects
  DatabasePG      := TDatabasePG.Create();
  StoreManager  := TStoreManager.Create();

  // Create the RDA2 Object
  try
    m_Rda2Server := CoRda2Server.Create;
  except on E: exception do
    begin
      strErrorMessage := SCouldNotInitializeRetailPro;
      frmDatastoreLogger.LogError(strErrorMessage, E.Message);
      ShowMessage(strErrorMessage + E.Message);
      Result := false;
      Exit;
    end;
  end;

  // Setup Initial Data
  m_bIsProcessing := false;

  SetupInternalTables();

  // Ensure that output files are created for Rebuild mode
  m_OutputFile := TStringList.Create;
  m_OutputFileSub1 := TStringList.Create;
  m_OutputFileSub2 := TStringList.Create;
  m_OutputFileSub3 := TStringList.Create;
  m_strOutputDelimiter := #124 ;     //Added jbw 30/12/2011
  //showmessage('Delimiter: '+m_strOutputDelimiter+'('+inttostr(ord(m_strOutputDelimiter[1]))+')');
  // Error Handling
  ListErrors := TStringList.Create();
  m_bSuppressErrors := true;

  // Statistics
  m_dsStats := TDatastoreStatistics.Create();
  m_dsStats.Reset();

  // Now we need to create the objects for the Delta Qty Update
  m_DeltaQtyUpdater := TDeltaQtyUpdater.Create();

  // Datastore runtime options
  m_bAlwaysRebuild := false;

  Result := true;
end;

procedure TDatastore.InitializeSettings(Settings: TSettings; iSubId: integer; strSubName: string);
begin
  // Get the Edition of the Datastore we are working with
  m_Edition := Settings.Edition;

  // The Number of records required to update into the database before it saves
  m_iRecordCutoff := Settings.RecordWriteCutoff;

  // Additional Run Options
  m_bRunDBMaint := Settings.AlwaysRunDbMaint;

  m_iDefaultDaysToUpdate := Settings.DaysToUpdate;
  m_Settings := Settings;

  // Setup the Subsidiary
  // If the passed SubNo is -1, use the default subsidiary
  if iSubId > -1 then
  begin
    m_iCurrentSubId     := iSubId;
    m_strCurrentSubName := strSubName;
  end
  else
  begin
    if Settings.UseRproSubId then
    begin
      // Find the Subsidiary in Rpro Preferences
      m_iCurrentSubId := GetRproSubId();
    end
    else m_iCurrentSubId     := Settings.SubID;

    m_strCurrentSubName := Settings.SubName;
  end;
end;

procedure TDatastore.Shutdown();
begin
  // Free Objects
  DatabasePG.Free();
  StoreManager.Free();
  frmDatastore.TableLastUpdate.Close;

  FreeAndNil(m_OutputFile);
  FreeAndNil(m_OutputFileSub1);
  FreeAndNil(m_OutputFileSub2);
  FreeAndNil(m_OutputFileSub3);
  FreeAndNil(ListErrors);
  FreeAndNil(m_dsStats);
  FreeAndNil(m_DeltaQtyUpdater);

end;

procedure TDatastore.Run(bRebuild: Boolean; iDays: Integer;
                         Settings: TSettings; iSubId: integer; strSubName: string; bAutoRun: boolean;
                         bBuildMonth: boolean = false; strArea: string = ''; iYear: integer = 0; iMonth: integer = 0);
var
  iStartTime: Int64;
  iEndTime: Int64;
  fTimeTaken: double;

  iDaysToUpdate: integer;

  FileLastRun: TStringList;

  strFailedAreasDetail: string;
  strFailedAreas: string;
begin
  // Initial Error handling
  if m_bIsProcessing = true then
  begin
    ShowMessage(SPreviousUpdateOrBuildDidNot);
    Exit;
  end;

  m_bIsProcessing := true;

  // Logging might not exist
  if TableExists('DatastoreLog') = false then
  begin
    frmDatastoreLogger.CreateLogTable(DatabasePG);
  end;

  // Initialize Settings
  InitializeSettings(Settings, iSubId, strSubName);

  // Statistics need to be Reset so that they don't carry over from previous sessions
  m_dsStats.Reset();

  if bBuildMonth = true then
  begin
    bRebuild := true;
    m_bBuildMonth       := bBuildMonth;
    m_iBuildMonth       := iMonth;
    m_iBuildMonthYear   := iYear;

    strArea := ToLower(strArea);

    if      strArea = 'invoices'        then m_iBuildMonthTableId       := tblInvoices
    else if strArea = 'vouchers'        then m_iBuildMonthTableId       := tblFrmrVouchers
    else if strArea = 'memos'           then m_iBuildMonthTableId       := tblMemos
    else if strArea = 'slips'           then m_iBuildMonthTableId       := tblSlips
    else if strArea = 'movement notes'  then m_iBuildMonthTableId       := tblMovNotes
    else if strArea = SAll1             then m_iBuildMonthTableId       := -1
    else Exit;
  end
  else
  begin
    m_bBuildMonth := false;
    m_iBuildMonth := 0;
    m_iBuildMonthYear := 0;
  end;

  frmDatastoreLogger.StartLogging(m_iCurrentSubId, bRebuild, m_Settings);
  ListErrors.Clear;

  m_dsStats.TimeStart := now;
  iStartTime := GetTickCount();
  if bRebuild then UpdateLog(SStartingARebuildAt + FormatDateTime('yyyy/mm/dd hh:mm:ssam/pm', now))
  else UpdateLog(SStartingAnUpdateAt + FormatDateTime('yyyy/mm/dd hh:mm:ssam/pm', now));

  UpdateLog(SVersion + GetAppVersion());

  UpdateLog('');
  UpdateLog(SOptionsSet);
  if bAutoRun then UpdateLog(SRunTypeAutomatic)
              else UpdateLog(SRunTypeManual);
  if m_bSuppressErrors then UpdateLog(SErrorMessagesAreBeingSuppres);
  if m_bBuildMonth     then UpdateLog(SMonthRebuildSetFor + IntToStr(m_iBuildMonthYear) + '/' + IntToStr(m_iBuildMonth));
  UpdateLog('Rpro Path: ''' + Settings.Rpro8Path + ''' Workstation: ''' + IntToStr(Settings.WS) + '''');
  UpdateLog('');

  // Connect to Retail Pro
  if ConnectRda(Settings.Rpro8Path, Settings.WS) = false then
  begin
    UpdateLog('Could not connect to Rda. Stopping update.');
    Exit;
  end;

  // Get Days to update
  if iDays >= 0 then iDaysToUpdate := iDays
  else iDaysToUpdate := m_Settings.DaysToUpdate;

  if bRebuild = true then
  begin
    iDaysToUpdate := 0;
    m_bRebuildMode := true;
    m_bCurrentBuildIsUpdate := false;
  end
  else
  begin
    if m_bAlwaysRebuild then
    begin
      m_bCurrentBuildIsUpdate := true;
      m_bRebuildMode := true;
    end
    else
    begin
      m_bCurrentBuildIsUpdate := false;
      m_bRebuildMode := false;
    end;
  end;

  // Check if the database exists
  // If It does not, do a full build with the settings provided
  // Do a full build or an update as required
  frmDatastore.ProgressBarMessage(SBuildingTables);
  Build(m_Settings, bRebuild);

  frmDatastore.ProgressBarMessage(SUpdatingTables);
  Update(iDaysToUpdate, m_Settings);

  if Settings.AlwaysRunDeltaQtyUpdate then
  begin
    if bRebuild then UpdateDeltaQtys(0, 0)
                else UpdateDeltaQtys(IncDay(date, -iDaysToUpdate), date);
  end;

  if m_bRunDBMaint then
  begin
    UpdateLog(SPerformingDatabaseMaintenance);
    MaintainDatabase(m_Settings);
    UpdateLog('');
  end;

  iEndTime := GetTickCount();
  m_dsStats.TimeEnd := now;
  fTimeTaken := GetSecondsPassed(iStartTime, iEndTime);

  frmDatastore.ProgressBarMessage(SFinished);

//  if ListErrors.Count > 0 then
//  begin
//    strFailedAreasDetail := 'Datastore encountered the following errors: ' + #13;
//    strFailedAreas := ListErrors[0] + '"';
//    for i := 1 to ListErrors.Count - 1 do
//    begin
//      strFailedAreas := strFailedAreas + ', "' + ListErrors[i];
//    end;
//
//    UpdateLog(strFailedAreasDetail + strFailedAreas);
//  end;

  UpdateLog(SRecordsProcessed1   + IntToStr(m_dsStats.RecordsProcessed) +
            SRecordsAdded      + IntToStr(m_dsStats.RecordsAdded) +
            SRecordsUpdated    + IntToStr(m_dsStats.RecordsUpdated) +
            SErrorsEncountered + IntToStr(m_dsStats.ErrorsEncountered));

  FileLastRun := TStringList.Create();
  FileLastRun.Clear;
  FileLastRun.Add(FormatDateTime('YYYY/MM/DD hh:mm:ss', now));
  FileLastRun.SaveToFile('LastRun.txt');
  FreeAndNil(FileLastRun);

  if bRebuild then
  begin
    UpdateLog(SFinishedRebuildTotalTimeTak + TimeTakenAsStr(fTimeTaken));
  end
  else UpdateLog(SFinishedUpdateTotalTimeTake + TimeTakenAsStr(fTimeTaken));


  // Datastore Summary
  UpdateLog('');
  if bRebuild then UpdateLog(SRebuildSummary)
  else             UpdateLog(SUpdateSummary);
                   UpdateLog('~~~~~~~~~~~~~~~');
  UpdateLog(SStartedAt + TimeToStr(m_dsStats.TimeStart));
  UpdateLog(SFinishedAt + TimeToStr(m_dsStats.TimeEnd));
  UpdateLog(SDuration + TimeTakenAsStr(fTimeTaken));
  UpdateLog(STotalRecordsProcessed + IntToStr(m_dsStats.RecordsProcessed));
  UpdateLog(STotalRecordsAdded + IntToStr(m_dsStats.RecordsAdded));
  UpdateLog(STotalRecordsUpdated + IntToStr(m_dsStats.RecordsUpdated));
  UpdateLog(STotalRecordsSkipped + IntToStr(m_dsStats.RecordsSkipped));
  UpdateLog(STotalErrorsEncountered + IntToStr(m_dsStats.ErrorsEncountered));


  frmDatastoreLogger.EndLogging;

//  if ListErrors.Count > 0 then
//  begin
//    ShowMessage(strFailedAreasDetail + strFailedAreas + '. Please check the log for further details.');
//  end;

  // Close RDA
  m_Rda2Server.Disconnect;

  m_bIsProcessing := false;
end;

function TDatastore.Build(Settings: TSettings; bRebuild: boolean): boolean;
begin
  // Check if the database exists. if it does, empty it
  // Run through each table required, building a table if required
  SetupPreferences();

  if TableExists(GetTableName(tblDepartments)) = false then
    CreateTable(tblDepartments);

  if TableExists(GetTableName(tblCustomers)) = false then
    CreateTable(tblCustomers);

  if TableExists(GetTableName(tblVendors)) = false then
    CreateTable(tblVendors);

  if TableExists(GetTableName(tblItems)) = false then
    CreateTable(tblItems);

  if TableExists(GetTableName(tblInvoices)) = false then
    CreateTable(tblInvoices);

  if TableExists(GetTableName(tblPOs)) = false then
    CreateTable(tblPOs);

  if TableExists(GetTableName(tblSOs)) = false then
    CreateTable(tblSOs);

  if TableExists(GetTableName(tblFrmrVouchers)) = false then
    CreateTable(tblFrmrVouchers);

  if TableExists(GetTableName(tblPendVouchers)) = false then
    CreateTable(tblPendVouchers);

  if TableExists(GetTableName(tblASNVouchers)) = false then
    CreateTable(tblASNVouchers);

  if TableExists(GetTableName(tblMemos)) = false then
    CreateTable(tblMemos);

  if TableExists(GetTableName(tblSlips)) = false then
    CreateTable(tblSlips);

  if TableExists(GetTableName(tblSubLocDefs)) = false then
    CreateTable(tblSubLocDefs);

  if TableExists(GetTableName(tblSublocs)) = false then
    CreateTable(tblSublocs);

  if TableExists(GetTableName(tblMovNotes)) = false then
    CreateTable(tblMovNotes);

  if TableExists(GetTableName(tblMovOrders)) = false then
    CreateTable(tblMovOrders);

  if TableExists(GetTableName(tblTOs)) = false then
    CreateTable(tblTOs);

  CreateSubTables();
  SetupInventoryQtys();
  SetupPriceLevels();
  SetupTenders();

  m_DeltaQtyUpdater.GenerateTables(DatabasePG);

  // Ensure the Indices are Setup
  //DropIndices();
  UpdateLog(SProcessingIndices);
  try
    CreateIndices();
  except on e: Exception do
    begin
      LogError('Failed to create indices', e.Message);
    end;
  end;

  UpdateLog('');

  // Clear tables if needed
  if m_bBuildMonth then
  begin
    // Delete data for month for area
    DeleteMonthRelatedData();
  end
  else if (bRebuild = true) and (m_bCurrentBuildIsUpdate = false) then
  begin
    UpdateLog('Clearing data from selected tables:');
    ClearSelectedTables(m_iCurrentSubId);
    UpdateLog('');
  end;

  Result := true;
end;

function TDatastore.Update(iDays: integer; Settings: TSettings): boolean;
var
  iStartTime: Int64;
  iEndTime:   Int64;
  fTimeTaken: double;

  bIncludeInventory: boolean;
  bIncludeCustomers: boolean;
  bIncludeInvoices: boolean;
  bIncludePOs: boolean;
  bIncludeSalesOrders: boolean;
  bIncludeVouchers: boolean;
  bIncludeMemos: boolean;
  bIncludeSlips: boolean;
  bIncludeMoveNotes: boolean;
  bIncludeMoveOrders: boolean;
  bIncludeTOs: boolean;
  bIncludeSubLocs: boolean;
begin
  //Run through each table and update it for the days required
  iStartTime := GetTickCount();
  UpdateLog(SStartingPreferences + FormatDateTime('hh:mm:ssam/pm', now) + ')');
  PopulatePreferences();
  iEndTime := GetTickCount();
  fTimeTaken := GetSecondsPassed(iStartTime, iEndTime);
  UpdateLog(SUpdatedPreferencesTimeTaken + TimeTakenAsStr(fTimeTaken));
  UpdateLog('');

  if not m_bBuildMonth then
  begin
    bIncludeInventory   := Settings.IncludeInventory;
    bIncludeCustomers   := Settings.IncludeCustomers;
    bIncludeInvoices    := Settings.IncludeInvoices;
    bIncludePOs         := Settings.IncludePOs;
    bIncludeSalesOrders := Settings.IncludeSalesOrders;
    bIncludeVouchers    := Settings.IncludeVouchers;
    bIncludeMemos       := Settings.IncludeMemos;
    bIncludeSlips       := Settings.IncludeSlips;
    bIncludeMoveNotes   := Settings.IncludeMoveNotes;
    bIncludeMoveOrders  := Settings.IncludeMoveOrders;
    bIncludeTOs         := Settings.IncludeTOs;
    bIncludeSubLocs     := Settings.IncludeSubLocs;
  end
  else if m_bBuildMonth then
  begin
    bIncludeInventory   := false;
    bIncludeCustomers   := false;
    bIncludeInvoices    := (m_iBuildMonthTableId = tblInvoices) or (m_iBuildMonthTableId = -1);
    bIncludePOs         := false;
    bIncludeSalesOrders := false;
    bIncludeVouchers    := (m_iBuildMonthTableId = tblFrmrVouchers) or (m_iBuildMonthTableId = -1);
    bIncludeMemos       := (m_iBuildMonthTableId = tblMemos) or (m_iBuildMonthTableId = -1);
    bIncludeSlips       := (m_iBuildMonthTableId = tblSlips) or (m_iBuildMonthTableId = -1);
    bIncludeMoveNotes   := (m_iBuildMonthTableId = tblMovNotes) or (m_iBuildMonthTableId = -1);
    bIncludeMoveOrders  := false;
    bIncludeTOs         := false;
    bIncludeSubLocs     := false;
  end;

  if bIncludeInventory = true then
  begin
    PrepareAndUpdateTable(iDays, 'Departments', tblDepartments);
    PrepareAndUpdateTable(iDays, 'Vendors', tblVendors);
    PrepareAndUpdateTable(iDays, 'Inventory', tblItems);
  end;

  if bIncludeCustomers = true then
  begin
    if m_bRebuildMode then
    begin
      PrepareAndUpdateTable(iDays, 'Customers', tblCustomers);
    end
    else
    begin
      m_bRebuildMode := true;
      DatabasePG.ClearTable('RP8Customers', m_iCurrentSubId);
      PrepareAndUpdateTable(iDays, 'Customers', tblCustomers);
      m_bRebuildMode := false;
    end;
  end;

  if bIncludeInvoices = true then
  begin
    PrepareAndUpdateTable(iDays, 'Invoices', tblInvoices);
  end;

  if bIncludePOs = true then
  begin
    PrepareAndUpdateTable(iDays, 'POs', tblPOs);
  end;

  if bIncludeSalesOrders = true then
  begin
    PrepareAndUpdateTable(iDays, 'SOs', tblSOs);
  end;

  if bIncludeVouchers = true then
  begin
    PrepareAndUpdateTable(iDays, 'Vouchers', tblFrmrVouchers);
    PrepareAndUpdateTable(iDays, 'Pending Vouchers', tblPendVouchers);
    PrepareAndUpdateTable(iDays, 'ASNs', tblASNVouchers);
  end;

  if bIncludeMemos = true then
  begin
    PrepareAndUpdateTable(iDays, 'Memos', tblMemos);
  end;

  if bIncludeSlips = true then
  begin
    PrepareAndUpdateTable(iDays, 'Slips', tblSlips);
  end;

  if bIncludeMoveNotes = true then
  begin
    PrepareAndUpdateTable(iDays, 'Movement Notes', tblMovNotes);
  end;

  if bIncludeMoveOrders = true then
  begin
    PrepareAndUpdateTable(iDays, 'Movement Orders', tblMovOrders);
  end;

  if bIncludeTOs = true then
  begin
    PrepareAndUpdateTable(iDays, 'TOs', tblTOs);
  end;

  if bIncludeSubLocs = true then
  begin
    PrepareAndUpdateTable(iDays, 'SubLocDefs', tblSubLocDefs);
    PrepareAndUpdateTable(iDays, 'SubLocs', tblSublocs);
  end;

  Result := false;
end;

function TDatastore.PrepareAndUpdateTable(iDays: integer; strSectionName: string; iTableId: integer): boolean;
var
  iStartTime: Int64;
  iEndTime:   Int64;
  fTimeTaken: double;

  iRecordsProcessed:  Int64;
  iRecordsAdded:      Int64;
  iRecordsUpdated:    Int64;
  iErrors:            Int64;

  iRecordsSkipped:    Int64;
  iInvnEmptyRows:     Int64;

  //strRecordsLine: string;
begin
  // Get Stats up to now
  iRecordsProcessed := m_dsStats.RecordsProcessed;
  iRecordsAdded     := m_dsStats.RecordsAdded;
  iRecordsUpdated   := m_dsStats.RecordsUpdated;
  iErrors           := m_dsStats.ErrorsEncountered;
  iRecordsSkipped   := m_dsStats.RecordsSkipped;
  iInvnEmptyRows    := m_dsStats.InvnEmptyRows;
  iStartTime := GetTickCount();

  // Continue the table update
  UpdateLog('Starting ' + strSectionName + ' (' + FormatDateTime('hh:mm:ssam/pm', now) + ')');
  UpdateTable(iTableId, iDays);

  // Update stats
  iEndTime := GetTickCount();
  fTimeTaken := GetSecondsPassed(iStartTime, iEndTime);
  iRecordsProcessed := m_dsStats.RecordsProcessed - iRecordsProcessed;
  iRecordsAdded     := m_dsStats.RecordsAdded - iRecordsAdded;
  iRecordsUpdated   := m_dsStats.RecordsUpdated - iRecordsUpdated;
  iErrors           := m_dsStats.ErrorsEncountered - iErrors;
  iRecordsSkipped   := m_dsStats.RecordsSkipped - iRecordsSkipped;
  iInvnEmptyRows    := m_dsStats.InvnEmptyRows - iInvnEmptyRows;

  UpdateLog(SRecordsProcessed2 + IntToStr(iRecordsProcessed));

  if iRecordsAdded > 0 then
  begin
    UpdateLog(SRecordsAdded1 + IntToStr(iRecordsAdded));
  end;

  if iRecordsUpdated > 0 then
  begin
    UpdateLog(SRecordsUpdated1 + IntToStr(iRecordsUpdated));
  end;

  if iRecordsSkipped > 0 then
  begin
    UpdateLog(SRecordsSkipped + IntToStr(iRecordsSkipped));
  end;

  if iInvnEmptyRows > 0 then
  begin
    UpdateLog(SEmptyRowsInInventory + IntToStr(iInvnEmptyRows));
  end;

  if iErrors > 0 then
  begin
    UpdateLog(SErrorsEncounted + IntToStr(iErrors));
  end;

  //UpdateLog(strRecordsLine);
  UpdateLog(SUpdated + strSectionName + STimeTaken + TimeTakenAsStr(fTimeTaken));
  UpdateLog('');
end;

function TDatastore.UpdateTable(iTableId: integer; iUpdateDays: integer): boolean;
var
  RdaTable: IRdaTable;
  RdaHistory: IRdaHistory;
  FieldList: IRdaCollection;

  strFilename: string;

  iCurrentYear: integer;
  iStartMonth: integer;

  iEndYear: integer;

  i: integer;
  bHistoryAvailable: boolean;

  iRecordCount: integer;

  strTableName: string;

  bFileError: boolean;
  strErrorMessage: string;

  bCopySuccessful: boolean;
begin
  bFileError := false;

  // Important: If table is SubLocQtys(tblSubLocs), do the following:
  //  Delete the contents of the table for the current sub
  //  Later we must ensure very line is updated into the table
  // This is due to the fact that all data in this table is non-unique
  if iTableId = tblSubLocs then
  begin
    DatabasePG.ClearTable(GetTableName(tblSublocs), m_iCurrentSubId);
  end;

  if not m_bRebuildMode then StartWrite();
  strTableName := StringReplace(GetTableName(iTableId), 'RP8', '', [rfReplaceAll, rfIgnoreCase]);
  m_bSubTable1Active  := false;
  m_bSubTable2Active  := false;
  m_bSubTable3Active  := false;

  // Rebuild Mode Setup
  if m_bRebuildMode then
  begin
    m_OutputFile.Clear;
    m_OutputFileSub1.Clear;
    m_OutputFileSub2.Clear;
    m_OutputFileSub3.Clear;
  end;

  // Get the Retail Pro data
  try
    RdaTable := m_Rda2Server.CreateTableById(iTableId);
    RdaTable.Open;
    RdaTable.First;
    FieldList := RdaTable.Document.AllFieldNames;
  except on e: exception do
    begin
      strErrorMessage := 'Could not open RDA Table: ' + GetTableName(iTableId);
      LogError(strErrorMessage, e.Message);
      Exit;
    end;
  end;

  strFilename := GetRproFilename(RdaTable, iTableId);

  iRecordCount := 0;
  iStartMonth := 1;

  // Check if History exists, setup how much needs to be updated
  RdaHistory := RdaTable.History;

  if (Assigned(RdaHistory)) and
     (iTableid <> tblPendVouchers) and
     (iTableId <> tblASNVouchers) then
  begin
    bHistoryAvailable := true;
    if m_bBuildMonth then
    begin
      iCurrentYear := m_iBuildMonthYear;
      iStartMonth  := m_iBuildMonth;
      iEndYear     := m_iBuildMonthYear;
    end
    else if iUpdateDays <= 0 then
    begin
      iCurrentYear := 1980;
      iStartMonth := 1;
      iEndYear     := YearOf(Date);
    end
    else
    begin
      iCurrentYear := YearOf(IncDay(Date, -iUpdateDays));
      iEndYear     := YearOf(Date);
      iStartMonth  := MonthOf(IncDay(Date, -iUpdateDays));
    end;
  end
  else
  begin
    bHistoryAvailable := false;
    iCurrentYear := 0;
  end;

  // Iterate through History and Update each document
  if bHistoryAvailable = true then
  begin
    while (iCurrentYear <= iEndYear) do
    begin
      for i := iStartMonth to 12 do
      begin
        if Rpro8HistoryExists(iTableId, iCurrentYear, i, m_Settings.Rpro8Path) then
        begin
          if m_bRebuildMode then
          begin
            m_OutputFile.Clear;
            m_OutputFileSub1.Clear;
            m_OutputFileSub2.Clear;
            m_OutputFileSub3.Clear;
          end;

          RdaTable.Close;
          bFileError := false;

          try
            RdaHistory.SetMonthYear(i, iCurrentYear);
            RdaTable.Open;
          except on e: exception do
            begin
              bFileError := true;
              strErrorMessage := 'Failed to open history file.' +
                                 ' Month: ' + IntToStr(i) +
                                 ' Year: ' + IntToStr(iCurrentYear) +
                                 ' File: ' + GetRproFilename(iTableId, iCurrentYear, i);
            end;
          end;

          if bFileError then
          begin
            Continue;
          end;

          if SetTable(frmDatastore.UniTable, GetTableName(iTableId), strFilename) = false then Exit;

          UpdateLog(SUpdating + strTableName + SHistory + FormatSettings.LongMonthNames[i] + ' ' + IntToStr(iCurrentYear));

          try
            UpdateTableFromRpro(RdaTable, iTableId, FieldList, iUpdateDays, iRecordCount);
          except on e: exception do
            begin
              LogError('Failed to update history (' + IntToStr(i) + '/' + IntToStr(iCurrentYear) + ')', e.Message);
            end;
          end;

          // Rebuild Mode
          if m_bRebuildMode then
          begin
            bCopySuccessful := RunDatastoreCopy(m_OutputFile, GetTableName(iTableId), iCurrentYear, i);

            if m_bSubTable1Active and bCopySuccessful then RunDatastoreCopy(m_OutputFileSub1, m_strSubTable1Name, iCurrentYear, i);
            if m_bSubTable2Active and bCopySuccessful then RunDatastoreCopy(m_OutputFileSub2, m_strSubTable2Name, iCurrentYear, i);
            if m_bSubTable3Active and bCopySuccessful then RunDatastoreCopy(m_OutputFileSub3, m_strSubTable3Name, iCurrentYear, i);
          end;
        end;

        if m_bBuildMonth then Break;
      end;

      iCurrentYear := iCurrentYear + 1;
      iStartMonth := 1;
    end;
  end
  else
  begin
     // Set the Table
    if SetTable(frmDatastore.UniTable, GetTableName(iTableId), strFilename) = false then
    begin
      Exit;
    end;

    try
      UpdateTableFromRpro(RdaTable, iTableId, FieldList, iUpdateDays, iRecordCount);
    except on e: exception do
      begin
        LogError('Failed to update table', e.Message);
      end;
    end;

    // Rebuild Mode
    if m_bRebuildMode then
    begin
      bCopySuccessful := RunDatastoreCopy(m_OutputFile, GetTableName(iTableId));

      if m_bSubTable1Active and bCopySuccessful then RunDatastoreCopy(m_OutputFileSub1, m_strSubTable1Name);
      if m_bSubTable2Active and bCopySuccessful then RunDatastoreCopy(m_OutputFileSub2, m_strSubTable2Name);
      if m_bSubTable3Active and bCopySuccessful then RunDatastoreCopy(m_OutputFileSub3, m_strSubTable3Name);
    end;
  end;

  // Setup Table for write
  if not m_bRebuildMode then
  begin
    if SetTable(frmDatastore.UniTable, GetTableName(iTableId), strFilename) = false then Exit;
  end;

  // Log Update Time
  WriteLastUpdate(GetTableName(iTableId));

  // Cleanup
  RdaTable.Close;
  if not m_bRebuildMode then EndWrite();

  Result := true;
end;

function TDatastore.UpdateTableFromRpro(RdaTable: IRdaTable; iTableId: integer; FieldList: IRdaCollection; iUpdateDays: integer; var iCurrentRecordCount: integer): boolean;
var
  RdaDocument: IRdaDocument;
  RdaField: IRdaField;

  iFieldType: integer;
  iFieldSize: integer;
  strFieldName: string;
  varValue: variant;
  strFilename: string;

  i: integer;
  bNewItem: boolean;

  dtUpdateFrom: TDateTime;

  // SID
  bFieldIsSid: boolean;
  strSIDAlpha: string;

  // Inventory Only Fields
  iPriceLevels: integer;
  iTotalRecordCount: integer;

  // Fields for Rebuild Mode
  strOutputLine: string;
  strOutputField: string;

  // Error Handling
  strErrorMessage: string;

  // Document Sequence Number
  iDocSeqNum: integer;

  // Database
  Field : TField;

begin
  iPriceLevels := 0;
  if m_bRebuildMode then
  begin
    dtUpdateFrom := 0
  end
  else dtUpdateFrom := IncDay(date, -iUpdateDays);

  // Ensure that the Progress Bar is set up
  RdaTable.Open;
  RdaTable.First;
  iTotalRecordCount := 0;

  frmDatastore.ProgressBarMessage(SCountingRecords);
  while not RdaTable.Eof do
  begin
    iTotalRecordCount := iTotalRecordCount + 1;
    RdaTable.Next;
  end;

  if iTotalRecordCount = 0 then
  begin
    RdaTable.Close;
    Result := true;
    Exit;
  end;

  frmDatastore.SetProgressBar(iTotalRecordCount);

  // Advance through each document from the table in Retail Pro
  RdaTable.First;
  SetupSubtables(RdaTable);

  // The filename is required
  strFilename := GetRproFilename(RdaTable, iTableId);

  // Delete Related Data on Update as Rebuild
  if m_bRebuildMode and m_bCurrentBuildIsUpdate then
  begin
    DeleteFileData(iTableId, strFilename, m_iCurrentSubId);
  end;

  // If this is the inventory table, we need to set up a few extra tables
  if iTableId = tblItems then
  begin
    frmDatastore.SubTable3.TableName := 'Stores'; // Table 3 = Stores
    frmDatastore.SubTable3.Open;

    if m_bRebuildMode then
    begin
      m_strSubTable1Name := 'RP8InventoryPriceLevels';
      m_bSubTable1Active := true;
      m_strSubTable2Name := 'RP8InventoryQtys';
      m_bSubTable2Active := true;
    end
    else
    begin
      frmDatastore.SubTable1.TableName := 'RP8InventoryPriceLevels'; // Table 1 = Inventory Price Levels
      frmDatastore.SubTable1.Open;
      frmDatastore.SubTable2.TableName := 'RP8InventoryQtys'; // Table 2 = Inventory Qtys
      frmDatastore.SubTable2.Open;
    end;

    iPriceLevels := StrToInt(m_Rda2Server.Preferences.documentElement.getElementsByTagName('INVENTORY')[0].attributes.getNamedItem(SNO_OF_PRICES).text);
  end;

  // if this is the Tenders table, we need to set up another table
  if iTableId = tblInvoices then
  begin
    if m_bRebuildMode then
    begin
      m_strSubTable2Name := 'RP8InvoiceTenders';
      m_bSubTable2Active := true;
    end
    else
    begin
      frmDatastore.SubTable2.TableName := 'RP8InvoiceTenders';
      frmDatastore.SubTable2.Open;
    end;
  end;

  iDocSeqNum := -1;

  // Parse each field and check if they exist, report them if they do not
  for i := 0 to FieldList.Length - 1 do
  begin
    RdaField := RdaTable.Document.FieldByName(FieldList.item(i));

    strFieldName := GetRproFieldName(RdaField);

    Field := frmDatastore.UniTable.Fields.FindField(strFieldName);

    if not Assigned(Field) then
    begin
      LogError('Could not parse Retail Pro field for Datastore.',
               'Field ''' + strFieldName + '''  for table '' ' + GetTableName(iTableId)
               + ''' does not exist in Postgres.');
    end;
  end;

  RdaTable.First;

  while not RdaTable.Eof do
  begin
    iDocSeqNum := iDocSeqNum + 1;

    // We are processing a new record
    m_dsStats.AddProcessedRecord();

    // Check if the Record Count is ready for a write
    if (not m_bRebuildMode) and (iCurrentRecordCount >= m_iRecordCutoff) then
    begin
      EndWrite();
      StartWrite();
      if SetTable(frmDatastore.UniTable, GetTableName(iTableId), GetRproFilename(RdaTable, iTableId)) = false then Exit;
    end
    else if m_bRebuildMode and (iCurrentRecordCount >= m_iRecordCutoff) then
    begin
      RunDatastoreCopy(m_OutputFile, GetTableName(iTableId), m_iBuildMonthYear, i);

      if m_bSubTable1Active then RunDatastoreCopy(m_OutputFileSub1, m_strSubTable1Name, m_iBuildMonthYear, m_iBuildMonth);
      if m_bSubTable2Active then RunDatastoreCopy(m_OutputFileSub2, m_strSubTable2Name, m_iBuildMonthYear, m_iBuildMonth);
      if m_bSubTable3Active then RunDatastoreCopy(m_OutputFileSub3, m_strSubTable3Name, m_iBuildMonthYear, m_iBuildMonth);

      FreeAndNil(m_OutputFile);
      FreeAndNil(m_OutputFileSub1);
      FreeAndNil(m_OutputFileSub2);
      FreeAndNil(m_OutputFileSub3);

      m_OutputFile     := TStringList.Create();
      m_OutputFileSub1 := TStringList.Create();
      m_OutputFileSub2 := TStringList.Create();
      m_OutputFileSub3 := TStringList.Create();

      iCurrentRecordCount := 0;
    end;



    RdaDocument := RdaTable.Document;

    frmDatastore.UpdateProgressBar(1);

    if not ValidRowForImport(RdaDocument, iTableId, dtUpdateFrom) then
    begin
      RdaTable.Next;
      m_dsStats.AddSkippedRecord();
      Continue;
    end;

    if (not m_bRebuildMode) and (not IsModified(RdaDocument, iTableId, iDocSeqNum, strFilename)) then
    begin
      RdaTable.Next;
      m_dsStats.AddSkippedRecord();
      Continue;
    end;

    if m_bRebuildMode then
    begin
      bNewItem := true;
    end
    else if iTableId = tblSubLocs then
    begin
      // SubLocs table must always insert items. This is due to the
      // inherant non-uniqueness of the data!
      bNewItem := true;
    end
    else
    begin
      bNewItem := not RecordExists(RdaDocument, iTableId, strFilename, iDocSeqNum);
    end;


    if (not m_bRebuildMode) and (bNewItem = true) then
    begin
      DatabasePG.BeginAddline;
    end
    else if (not m_bRebuildMode) then
    begin
      DatabasePG.EditCurrentLine;
    end;

    // Set Common Fields
    if not m_bRebuildMode then
    begin
      DatabasePG.SetFieldAsInteger('SubId', m_iCurrentSubId);
      DatabasePG.SetFieldAsString(SFilename, strFilename);
    end
    else
    begin
      strOutputLine := IntToStr(m_iCurrentSubId);
      strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(strFilename, 1) +
                       m_strOutputDelimiter + PrepareOutputField(iDocSeqNum, 2);
    end;

    // Advance through every field in the document
    for i := 0 to FieldList.Length - 1 do
    begin
      RdaField := RdaTable.Document.FieldByName(FieldList.item(i));

      iFieldType := RdaField.FieldType;
      strFieldName := GetRproFieldName(RdaField);

      Field := frmDatastore.UniTable.Fields.FindField(strFieldName);

      if Field <> nil then
      begin
        iFieldSize := frmDatastore.UniTable.Fields.FindField(strFieldName).Size;
      end
      else
      begin
        Continue;
      end;

      // is this field a SID?
      bFieldIsSid := Pos('sid', LowerCase(RdaField.Name)) > 0;

      if iFieldType = ftpEnum then
      begin
        varValue := RdaField.Text
      end
      else if (iFieldType = ftpstring) and
              (bFieldIsSid = false)    and
              (Length(VarToStr(RdaField.Value)) > iFieldSize) then
      begin
        LogError('Length of string field is greater than its size. Truncating field.',
                 'Field: ''' + strFieldName + '''' +
                 ' FieldSize: ''' + IntToStr(iFieldSize) +  '''' +
                 ' Length: ''' + IntToStr(Length(VarToStr(RdaField.Value))) + '''' +
                 ' Value: ''' + RdaField.Text + '''');

        varValue := Copy(VarToStr(RdaField.Value), 1, iFieldSize);
      end
      else varValue := RdaField.Value;

      if bFieldIsSid then
      begin
        // This is a SID
        // Because we may get the value as a string, ensure that it is converted
        if VarIsNull(varValue) then
        begin
          strSIDAlpha := GetSIDKey(0);
        end
        else if VarIsNumeric(varValue) then
        begin
          strSIDAlpha := GetSIDKey(varValue);
        end
        else if VarIsStr(varValue) then
        begin
          strSIDAlpha := GetSIDKey(GetSIDFromKey(varValue));
        end
        else strSIDAlpha := GetSIDKey(0);

        if iFieldType = 1 then
        begin
          varValue := GetSIDFromKey(varValue);
        end;

        // All SIDs taken from retail pro should be a BigInt (Type 2)
        iFieldType := 2;
      end;

      {~~~~~~~~~~~REBUILD MODE~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~}
      if m_bRebuildMode then
      begin
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(varValue, iFieldType);

        if bFieldIsSid then
        begin
          // We must add the Alpha SID
          strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(strSIDAlpha, iFieldType);
        end;
      end
      else
      {~~~~~~~~~~~REFRESH MODE~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~}
      begin
        case iFieldType of
          1:
            begin
              DatabasePG.SetFieldAsString(strFieldName, varValue);
            end;
          2:
            begin
              DatabasePG.SetFieldAsInteger(strFieldName, varValue);
            end;
          3:
            begin
              DatabasePG.SetFieldAsDouble(strFieldName, varValue);
            end;
          4:
            begin
              DatabasePG.SetFieldAsDate(strFieldName, varValue);
            end;
          5:
            begin
              DatabasePG.SetFieldAsBoolean(strFieldName, varValue);
            end;
          6:
            begin
              DatabasePG.SetFieldAsString(strFieldName, varValue);
            end;
        end;

        if bFieldIsSid then
        begin
          // We must add the Alpha SID
           DatabasePG.SetFieldAsString(strFieldName + '_alpha', strSIDAlpha);
        end;
      end;
      {~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~~}
     end;


    if m_bRebuildMode then m_OutputFile.Add(strOutputLine);

    UpdateSubTables(RdaDocument, iDocSeqNum, strFilename);

    // Inventory Only Section
    if iTableId = tblItems then
    begin
      PopulatePriceLevels(RdaDocument, iDocSeqNum, iCurrentRecordCount, iPriceLevels, strFilename);
      PopulateInventoryQtys(RdaDocument, iDocSeqNum, iCurrentRecordCount, strFilename);
    end;

    // Invoice Only Section
    if iTableId = tblInvoices then
    begin
      PopulateTenders(RdaDocument, iDocSeqNum, strFilename);
    end;

    RdaTable.Next;

    // Commit to the table
    try
      if (not m_bRebuildMode) and (bNewItem = true) then
      begin
        DatabasePG.EndAddLine;
        m_dsStats.AddRecord();
      end
      else if (not m_bRebuildMode)  then
      begin
        DatabasePG.EndEdit;
        m_dsStats.AddUpdatedRecord();
      end;
    except on e: exception do
      begin
        strErrorMessage := 'Could not update record into database in: ' + strFilename;
        DatabasePG.Rollback();
        LogError(strErrorMessage, e.Message);
      end;
    end;

    iCurrentRecordCount := iCurrentRecordCount + 1;
  end;

  //  Cleanup
  RdaTable.Close;
  CloseSubTables();

  if iTableId = tblItems then
  begin
    frmDatastore.SubTable1.Close;
    frmDatastore.SubTable2.Close;
    frmDatastore.SubTable3.Close;
  end;

  if iTableId = tblInvoices then
  begin
    frmDatastore.SubTable2.Close;
  end;

  Result := true;
end;

function TDatastore.CreateTable(iTableId: Integer): boolean;
var
  RdaTable: IRdaTable;
  strTableName: string;
begin
  // Find Table in Retail Pro
  RdaTable := m_Rda2Server.CreateTableByID(iTableId);
  RdaTable.Open;

  // Get Table Name
  strTableName := GetTableName(iTableId);

  // Create Table
  BuildTable(RdaTable.Document, strTableName, false);

  // Cleanup
  RdaTable.Close;

  // Write Update
  WriteLastUpdate(strTableName);

  Result := true;
end;

function TDatastore.CreateSubTables(): boolean;
var
  RdaTable: IRdaTable;
  RdaDocument: IRdaDocument;
begin
  // Create PO Items Table
  if TableExists(GetSubTableName(ntblPOItems)) = false then
  begin
    RdaTable := m_Rda2Server.CreateTableByID(tblPOs);
    RdaTable.Open;
    RdaDocument := RdaTable.Document.NestedDocByID[ntblPOItems];
    BuildTable(RdaDocument, GetSubTableName(ntblPOItems), true);
    RdaTable.Close;

    // Write Update
    WriteLastUpdate(GetSubTableName(ntblPOItems));
  end;

  // Create Receipt Items Table
  if TableExists(GetSubTableName(ntblInvoiceItems)) = false then
  begin
    RdaTable := m_Rda2Server.CreateTableByID(tblInvoices);
    RdaTable.Open;
    RdaDocument := RdaTable.Document.NestedDocByID[ntblInvoiceItems];
    BuildTable(RdaDocument, GetSubTableName(ntblInvoiceItems), true);
    RdaTable.Close;

    // Write Update
    WriteLastUpdate(GetSubTableName(ntblInvoiceItems));
  end;

  // Create Sales Orders Tables
  if TableExists(GetSubTableName(ntblSOItems)) = false then
  begin
    RdaTable := m_Rda2Server.CreateTableByID(tblSOs);
    RdaTable.Open;
    RdaDocument := RdaTable.Document.NestedDocByID[ntblSOItems];
    BuildTable(RdaDocument, GetSubTableName(ntblSOItems), true);
    RdaTable.Close;

    // Write Update
    WriteLastUpdate(GetSubTableName(ntblSOItems));
  end;

  if TableExists(GetSubTableName(ntblSODeposits)) = false then
  begin
    RdaTable := m_Rda2Server.CreateTableByID(tblSOs);
    RdaTable.Open;
    RdaDocument := RdaTable.Document.NestedDocByID[ntblSODeposits];
    BuildTable(RdaDocument, GetSubTableName(ntblSODeposits), true);
    RdaTable.Close;

    // Write Update
    WriteLastUpdate(GetSubTableName(ntblSODeposits));
  end;

  if TableExists(GetSubTableName(ntblSOHistory)) = false then
  begin
    RdaTable := m_Rda2Server.CreateTableByID(tblSOs);
    RdaTable.Open;
    RdaDocument := RdaTable.Document.NestedDocByID[ntblSOHistory];
    BuildTable(RdaDocument, GetSubTableName(ntblSOHistory), true);
    RdaTable.Close;

    // Write Update
    WriteLastUpdate(GetSubTableName(ntblSOHistory));
  end;

  // Create Voucher Items Table
  if TableExists(GetSubTableName(ntblVoucherItems)) = false then
  begin
    RdaTable := m_Rda2Server.CreateTableByID(tblFrmrVouchers);
    RdaTable.Open;
    RdaDocument := RdaTable.Document.NestedDocByID[ntblVoucherItems];
    BuildTable(RdaDocument, GetSubTableName(ntblVoucherItems), true);
    RdaTable.Close;

    // Write Update
    WriteLastUpdate(GetSubTableName(ntblVoucherItems));
  end;

  // Create Memo Items Table
  if TableExists(GetSubTableName(ntblMemoItems)) = false then
  begin
    RdaTable := m_Rda2Server.CreateTableByID(tblMemos);
    RdaTable.Open;
    RdaDocument := RdaTable.Document.NestedDocByID[ntblMemoItems];
    BuildTable(RdaDocument, GetSubTableName(ntblMemoItems), true);
    RdaTable.Close;

    // Write Update
    WriteLastUpdate(GetSubTableName(ntblMemoItems));
  end;

  // Create Slip Items Table
  if TableExists(GetSubTableName(ntblSlipItems)) = false then
  begin
    RdaTable := m_Rda2Server.CreateTableByID(tblSlips);
    RdaTable.Open;
    RdaDocument := RdaTable.Document.NestedDocByID[ntblSlipItems];
    BuildTable(RdaDocument, GetSubTableName(ntblSlipItems), true);
    RdaTable.Close;

    // Write Update
    WriteLastUpdate(GetSubTableName(ntblSlipItems));
  end;

  // Create Movement Note Items Table
  if TableExists(GetSubTableName(ntblMovNoteItems)) = false then
  begin
    RdaTable := m_Rda2Server.CreateTableByID(tblMovNotes);
    RdaTable.Open;
    RdaDocument := RdaTable.Document.NestedDocByID[ntblMovNoteItems];
    BuildTable(RdaDocument, GetSubTableName(ntblMovNoteItems), true);
    RdaTable.Close;

    // Write Update
    WriteLastUpdate(GetSubTableName(ntblMovNoteItems));
  end;

  // Create Movement Order Items Table
  if TableExists(GetSubTableName(ntblMovOrdItems)) = false then
  begin
    RdaTable := m_Rda2Server.CreateTableByID(tblMovOrders);
    RdaTable.Open;
    RdaDocument := RdaTable.Document.NestedDocByID[ntblMovOrdItems];
    BuildTable(RdaDocument, GetSubTableName(ntblMovOrdItems), true);
    RdaTable.Close;

    // Write Update
    WriteLastUpdate(GetSubTableName(ntblMovOrdItems));
  end;

  // Create Transfer Order Items Table
  if TableExists(GetSubTableName(ntblTOItems)) = false then
  begin
    RdaTable := m_Rda2Server.CreateTableByID(tblTOs);
    RdaTable.Open;
    RdaDocument := RdaTable.Document.NestedDocByID[ntblTOItems];
    BuildTable(RdaDocument, GetSubTableName(ntblTOItems), true);
    RdaTable.Close;

    // Write Update
    WriteLastUpdate(GetSubTableName(ntblTOItems));
  end;
end;

function TDatastore.BuildTable(RdaDocument: IRdaDocument; strTableName: string; bSubtable: boolean): boolean;
var
  NewTable: TTableOutline;
begin
  StartWrite();

  // Create Table Outline
  NewTable := TTableOutline.Create;

  PopulateTableOutline(NewTable, strTableName, RdaDocument, bSubtable);

  // Add the table to the database
  DatabasePG.CreateTable(NewTable);

  EndWrite();
end;

function TDatastore.ConnectRda(strRpro8Path: string; RPROWS: Integer = 1): boolean;
var
  bConnected: Boolean;
begin
  if m_Rda2Server.Connected then m_Rda2Server.Disconnect;

  // Connect to the Rpro8 Database
  try
    m_Rda2Server.Connect(strRpro8Path, RPROWS, '', '');
  except on e: exception do
    begin
      LogError('Could not connect to RDA.', e.Message);
    end;
  end;

  bConnected := m_Rda2Server.Connected;

  // Return the Result
  Result := bConnected;
end;

procedure TDatastore.WriteLastUpdate(strTableName: string);
var
  strEditSQL: string;
begin
  if frmDatastore.TableLastUpdate.Active = false then
  begin
    frmDatastore.TableLastUpdate.Open;
  end;

  try
    if TableExists(strTableName) then
    begin
       if frmDatastore.TableLastUpdate.Locate('SubId;TableName', VarArrayOf([m_iCurrentSubId, strTableName]), []) then
       begin
        frmDatastore.TableLastUpdate.Edit;
          frmDatastore.TableLastUpdate.FieldByName('LastUpdated').AsDateTime := Now;
        frmDatastore.TableLastUpdate.Post;
       end
       else
       begin
        frmDatastore.TableLastUpdate.Insert;
          frmDatastore.TableLastUpdate.FieldByName('SubId').AsInteger := m_iCurrentSubId;
          frmDatastore.TableLastUpdate.FieldByName('TableName').AsString := strTableName;
          frmDatastore.TableLastUpdate.FieldByName('LastUpdated').AsDateTime := Now;
        frmDatastore.TableLastUpdate.Post;
       end;

      //strEditSQL := 'UPDATE LastUpdate set LastUpdated = ''' + FormatDateTime('YYYY-MM-DD HH:MM:SS', Now) + ''' WHERE TableName = ''' + strTableName + '''' + ' AND SubId = ''' + IntToStr(m_iCurrentSubId) + '''';
      //frmDatastore.UniConnection.ExecSQL(strEditSQL, []);

    end
    else
    begin
      frmDatastore.TableLastUpdate.Insert;
        frmDatastore.TableLastUpdate.FieldByName('SubId').AsInteger := m_iCurrentSubId;
        frmDatastore.TableLastUpdate.FieldByName('TableName').AsString := strTableName;
        frmDatastore.TableLastUpdate.FieldByName('LastUpdated').AsDateTime := Now;
      frmDatastore.TableLastUpdate.Post;
    end;

    // Update the Last Update Time
    if frmDatastore.TableLastUpdate.Locate('SubId;TableName', VarArrayOf([-1, 'Datastore']), []) then
    begin
      frmDatastore.TableLastUpdate.Edit;
      frmDatastore.TableLastUpdate.FieldByName('LastUpdated').AsDateTime := Now;
      frmDatastore.TableLastUpdate.Post;
    end
    else
    begin
      frmDatastore.TableLastUpdate.First;
      frmDatastore.TableLastUpdate.Insert;
      frmDatastore.TableLastUpdate.FieldByName('SubId').AsInteger := -1;
      frmDatastore.TableLastUpdate.FieldByName('TableName').AsString := 'Datastore';
      frmDatastore.TableLastUpdate.FieldByName('LastUpdated').AsDateTime := Now;
      frmDatastore.TableLastUpdate.Post;
    end;
  except on e: exception do
    LogError('Could not write last update for table: ' + strTableName, e.Message);
  end;
end;

procedure TDatastore.ResetLastUpdate(strTableName: string);
var
  strEditSQL: string;
begin
  if frmDatastore.TableLastUpdate.Active = false then
  begin
    frmDatastore.TableLastUpdate.Open;
  end;

  if TableExists(strTableName) then
  begin
     if frmDatastore.TableLastUpdate.Locate('SubId;TableName', VarArrayOf([m_iCurrentSubId, strTableName]), []) then
     begin
      frmDatastore.TableLastUpdate.Edit;
        frmDatastore.TableLastUpdate.FieldByName('LastUpdated').AsDateTime := 0;
      frmDatastore.TableLastUpdate.Post;
     end
     else
     begin
      frmDatastore.TableLastUpdate.Insert;
        frmDatastore.TableLastUpdate.FieldByName('SubId').AsInteger := m_iCurrentSubId;
        frmDatastore.TableLastUpdate.FieldByName('TableName').AsString := strTableName;
        frmDatastore.TableLastUpdate.FieldByName('LastUpdated').AsDateTime := 0;
      frmDatastore.TableLastUpdate.Post;
     end;

    //strEditSQL := 'UPDATE LastUpdate set LastUpdated = ''' + FormatDateTime('YYYY-MM-DD HH:MM:SS', Now) + ''' WHERE TableName = ''' + strTableName + '''' + ' AND SubId = ''' + IntToStr(m_iCurrentSubId) + '''';
    //frmDatastore.UniConnection.ExecSQL(strEditSQL, []);
  end
  else
  begin
    frmDatastore.TableLastUpdate.Insert;
      frmDatastore.TableLastUpdate.FieldByName('SubId').AsInteger := m_iCurrentSubId;
      frmDatastore.TableLastUpdate.FieldByName('TableName').AsString := strTableName;
      frmDatastore.TableLastUpdate.FieldByName('LastUpdated').AsDateTime := 0;
    frmDatastore.TableLastUpdate.Post;
  end;

  // Update the Last Update Time
  if frmDatastore.TableLastUpdate.Locate('SubId;TableName', VarArrayOf([-1, 'Datastore']), []) then
  begin
    frmDatastore.TableLastUpdate.Edit;
    frmDatastore.TableLastUpdate.FieldByName('LastUpdated').AsDateTime := 0;
    frmDatastore.TableLastUpdate.Post;
  end
  else
  begin
    frmDatastore.TableLastUpdate.First;
    frmDatastore.TableLastUpdate.Insert;
    frmDatastore.TableLastUpdate.FieldByName('SubId').AsInteger := -1;
    frmDatastore.TableLastUpdate.FieldByName('TableName').AsString := 'Datastore';
    frmDatastore.TableLastUpdate.FieldByName('LastUpdated').AsDateTime := 0;
    frmDatastore.TableLastUpdate.Post;
  end;
end;

function TDatastore.SetupSubtables(RdaTable: IRdaTable): boolean;
begin
  // PO Items nested table:
  if Assigned(RdaTable.Document.NestedDocByID[ntblPOItems]) then
  begin
    m_strSubTable1Name := GetSubTableName(ntblPOItems);

    SetTable(frmDatastore.SubTable1, GetSubTableName(ntblPOItems), RdaTable.FileName);

    m_bSubTable1Active  := true;
    m_bSubTable2Active  := false;
    m_bSubTable3Active  := false;
  end
  // Receipt Items nested table:
  else if Assigned(RdaTable.Document.NestedDocByID[ntblInvoiceItems]) then
  begin
    m_strSubTable1Name := GetSubTableName(ntblInvoiceItems);

    SetTable(frmDatastore.SubTable1, GetSubTableName(ntblInvoiceItems), RdaTable.FileName);

    m_bSubTable1Active  := true;
    m_bSubTable2Active  := false;
    m_bSubTable3Active  := false;
  end
  // Sales Orders nested tables:
  else if Assigned(RdaTable.Document.NestedDocByID[ntblSOItems]) then
  begin
    m_strSubTable1Name := GetSubTableName(ntblSOItems);
    m_strSubTable2Name := GetSubTableName(ntblSODeposits);
    m_strSubTable3Name := GetSubTableName(ntblSOHistory);


    SetTable(frmDatastore.SubTable1, GetSubTableName(ntblSOItems),    RdaTable.FileName);
    SetTable(frmDatastore.SubTable2, GetSubTableName(ntblSODeposits), RdaTable.FileName);
    SetTable(frmDatastore.SubTable3, GetSubTableName(ntblSOHistory),  RdaTable.FileName);

    m_bSubTable1Active  := true;
    m_bSubTable2Active  := true;
    m_bSubTable3Active  := true;
  end
  // Voucher Items nested table:
  else if Assigned(RdaTable.Document.NestedDocByID[ntblVoucherItems]) then
  begin
    m_strSubTable1Name := GetSubTableName(ntblVoucherItems);

    SetTable(frmDatastore.SubTable1, GetSubTableName(ntblVoucherItems), RdaTable.FileName);

    m_bSubTable1Active  := true;
    m_bSubTable2Active  := false;
    m_bSubTable3Active  := false;
  end
  // Memo Items nested table:
  else if Assigned(RdaTable.Document.NestedDocByID[ntblMemoItems]) then
  begin
    m_strSubTable1Name := GetSubTableName(ntblMemoItems);

    SetTable(frmDatastore.SubTable1, GetSubTableName(ntblMemoItems), RdaTable.FileName);

    m_bSubTable1Active  := true;
    m_bSubTable2Active  := false;
    m_bSubTable3Active  := false;
  end
  // Slip Items nested table:
  else if Assigned(RdaTable.Document.NestedDocByID[ntblSlipItems]) then
  begin
    m_strSubTable1Name := GetSubTableName(ntblSlipItems);

    SetTable(frmDatastore.SubTable1, GetSubTableName(ntblSlipItems), RdaTable.FileName);

    m_bSubTable1Active  := true;
    m_bSubTable2Active  := false;
    m_bSubTable3Active  := false;
  end
  // Movement Note Items nested table:
  else if Assigned(RdaTable.Document.NestedDocByID[ntblMovNoteItems])then
  begin
    m_strSubTable1Name := GetSubTableName(ntblMovNoteItems);

    SetTable(frmDatastore.SubTable1, GetSubTableName(ntblMovNoteItems), RdaTable.FileName);

    m_bSubTable1Active  := true;
    m_bSubTable2Active  := false;
    m_bSubTable3Active  := false;
  end
  // Movement Order Items nested table:
  else if Assigned(RdaTable.Document.NestedDocByID[ntblMovOrdItems]) then
  begin
    m_strSubTable1Name := GetSubTableName(ntblMovOrdItems);

    SetTable(frmDatastore.SubTable1, GetSubTableName(ntblMovOrdItems), RdaTable.FileName);

    m_bSubTable1Active  := true;
    m_bSubTable2Active  := false;
    m_bSubTable3Active  := false;
  end
  // Transfer Orders Items nested table:
  else if Assigned(RdaTable.Document.NestedDocByID[ntblTOItems]) then
  begin
    m_strSubTable1Name := GetSubTableName(ntblTOItems);

    SetTable(frmDatastore.SubTable1, GetSubTableName(ntblTOItems), RdaTable.FileName);

    m_bSubTable1Active  := true;
    m_bSubTable2Active  := false;
    m_bSubTable3Active  := false;
  end
  else
  begin
    m_strSubTable1Name := '';

    m_bSubTable1Active  := false;
    m_bSubTable2Active  := false;
    m_bSubTable3Active  := false;
  end;
end;

function TDatastore.UpdateSubtables(RdaDocument: IRdaDocument; iDocSeqNum: integer; strFilename: string): boolean;
var
  SubDoc: IRdaDocument;
  SubDocSODeposits: IRdaDocument;
  SubDocSOHistory: IRdaDocument;
  strSID: string;

  bSOs: boolean;
begin
  bSOs := false;

  // Get the correct Nested Document
  if m_strSubTable1Name = GetSubTableName(ntblPOItems) then
  begin
    SubDoc := RdaDocument.NestedDocByID[ntblPOItems];
    strSID := RdaDocument.FieldByID(fidPONumber).Value;
  end
  else if m_strSubTable1Name = GetSubTableName(ntblInvoiceItems) then
  begin
    SubDoc := RdaDocument.NestedDocByID[ntblInvoiceItems];
    strSID := RdaDocument.FieldByID(fidDocSid).Value;
  end
  else if m_strSubTable1Name = GetSubTableName(ntblSOItems) then
  begin
    SubDoc := RdaDocument.NestedDocByID[ntblSOItems];
    SubDocSODeposits := RdaDocument.NestedDocByID[ntblSODeposits];
    SubDocSOHistory := RdaDocument.NestedDocByID[ntblSOHistory];
    strSID := RdaDocument.FieldByID(fidSoStNum).Value;

    bSOs := true;
  end
  else if m_strSubTable1Name = GetSubTableName(ntblVoucherItems) then
  begin
    SubDoc := RdaDocument.NestedDocByID[ntblVoucherItems];
    strSID := RdaDocument.FieldByID(fidDocSID).Value;
  end
  else if m_strSubTable1Name = GetSubTableName(ntblMemoItems)then
  begin
    SubDoc := RdaDocument.NestedDocByID[ntblMemoItems];
    strSID := RdaDocument.FieldByID(fidDocSID).Value;
  end
  else if m_strSubTable1Name = GetSubTableName(ntblSlipItems) then
  begin
    SubDoc := RdaDocument.NestedDocByID[ntblSlipItems];
    strSID := RdaDocument.FieldByID(fidDocSID).Value;
  end
  else if m_strSubTable1Name = GetSubTableName(ntblMovNoteItems) then
  begin
    SubDoc := RdaDocument.NestedDocByID[ntblMovNoteItems];
    strSID := RdaDocument.FieldByID(fidMovNoteNumber).Value;
  end
  else if m_strSubTable1Name= GetSubTableName(ntblMovOrdItems) then
  begin
    SubDoc := RdaDocument.NestedDocByID[ntblMovOrdItems];
    strSID := RdaDocument.FieldByID(fidMovNoteNumber).Value;
  end
  else if m_strSubTable1Name = GetSubTableName(ntblTOItems) then
  begin
    SubDoc := RdaDocument.NestedDocByID[ntblTOItems];
    strSID := RdaDocument.FieldByID(fidTONumber).Value;
  end
  else Exit;

  // Update the SubTable
  PopulateSubtable(frmDatastore.SubTable1, SubDoc, iDocSeqNum, strSID, m_OutputFileSub1, strFilename);

  if bSOs = true then
  begin
    PopulateSubTable(frmDatastore.SubTable2, SubDocSODeposits, iDocSeqNum, strSID, m_OutputFileSub2, strFilename);
    PopulateSubTable(frmDatastore.SubTable3, SubDocSOHistory, iDocSeqNum, strSID, m_OutputFileSub3, strFilename);
  end;

end;

function TDatastore.PopulateSubtable(Table: TUniTable; SubDoc: IRdaDocument; iDocSeqNum: integer; strId: string; OutputFile: TStringList; strFilename: string): boolean;
var
  SubDocField: IRdaField;
  SubDocFieldList: IRdaCollection;

  varFieldValue: variant;
  strFieldName: string;
  iFieldSize: integer;
  bFieldIsSid: boolean;

  i: integer;
  j: integer;

  // Rebuild Mode
  strOutputLine: string;
begin
  for i := 0 to SubDoc.Count - 1 do
  begin
    m_dsStats.AddProcessedRecord();
    SubDoc.SetPosition(i);
    SubDocField := SubDoc.FieldByID(fidDesc1);
    SubDocFieldList := SubDoc.AllFieldNames;

    if not m_bRebuildMode then
    begin
      // Setup Database for addition
      if Table.Locate('SubId;Filename;DocSeqNum;SubDocSeqNum', VarArrayOf([m_iCurrentSubId, strFilename, iDocSeqNum, i]), [])then
      begin
        Table.Edit;
      end
      else
      begin
        Table.Insert;
      end;

      Table.FieldByName('DocRef').AsVariant := strId;
      Table.FieldByName('Filename').AsString := strFilename;

      // Set Common Fields
      Table.FieldByName('SubId').AsInteger := m_iCurrentSubId;
      Table.FieldByName('DocSeqNum').AsInteger := iDocSeqNum;
      Table.FieldByName('SubDocSeqNum').AsInteger := i;
    end;

    if m_bRebuildMode then
    begin
      strOutputLine := IntToStr(m_iCurrentSubId);
      strOutputLine := strOutputLine + m_strOutputDelimiter + strFilename;
      strOutputLine := strOutputLine + m_strOutputDelimiter + IntToStr(iDocSeqNum);
      strOutputLine := strOutputLine + m_strOutputDelimiter + strId;
      strOutputLine := strOutputLine + m_strOutputDelimiter + IntToStr(i);
    end;

    // Advance through every field in the document
     for j := 0 to SubDocFieldList.length - 1 do
     begin
      SubDocField   := SubDoc.FieldByName(SubDocFieldList.item(j));
      varFieldValue := SubDocField.Value;
      strFieldName  := GetRproFieldName(SubDocField);
      bFieldIsSid   := Pos('sid', LowerCase(strFieldName)) > 0;
      iFieldSize    := Table.Fields.FindField(strFieldName).Size;

      if (SubDocField.FieldType = ftpstring) and
         (bFieldIsSid = false)    and
         (Length(VarToStr(varFieldValue)) > iFieldSize) then
      begin
        LogError('Length of string field is greater than its size. Truncating field.',
                 'DocRef: ''' + strId + '''' +
                 ' Field: ''' + strFieldName + '''' +
                 ' FieldSize: ''' + IntToStr(iFieldSize) +  '''' +
                 ' Length: ''' + IntToStr(Length(VarToStr(SubDocField.Value))) + '''' +
                 ' Value: ''' + SubDocField.Text + '''');

        varFieldValue := Copy(VarToStr(SubDocField.Value), 1, iFieldSize);
      end;

      if m_bRebuildMode then
      begin
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(varFieldValue, SubDocField.FieldType);
      end
      else
      begin
        if (VarIsNull(varFieldValue)) or (VarIsEmpty(varFieldValue)) then Continue;

        case SubDocField.FieldType of
          1: Table.FieldByName(GetRproFieldName(SubDocField)).AsString    := varFieldValue;
          2: Table.FieldByName(GetRproFieldName(SubDocField)).AsVariant   := varFieldValue;
          3: Table.FieldByName(GetRproFieldName(SubDocField)).AsFloat     := varFieldValue;
          4: Table.FieldByName(GetRproFieldName(SubDocField)).AsDateTime  := varFieldValue;
          5: Table.FieldByName(GetRproFieldName(SubDocField)).AsBoolean   := varFieldValue;
          6: Table.FieldByName(GetRproFieldName(SubDocField)).AsString    := varFieldValue;
        end;
      end;
     end;

    // Commit to the table
    if m_bRebuildMode then
    begin
      OutputFile.Add(strOutputLine);
    end
    else
    begin
      try
        Table.Post;
        m_dsStats.AddRecord();
      except on e: exception do
        begin
          LogError('Could not update record for table: ' + Table.TableName, e.Message);
        end;
      end;
    end;
  end;

  // Log Update Time
  WriteLastUpdate(Table.TableName);
end;

function TDatastore.CloseSubtables(): boolean;
begin
  frmDatastore.SubTable1.Close;
  frmDatastore.SubTable2.Close;
  frmDatastore.SubTable3.Close;
end;

procedure TDatastore.SetupPreferences();
begin
  StartWrite();
  // Setup the Stores Table
  //showmessage('g_DB: '+g_DB);
  StoreManager.GenerateStoresTable(DatabasePG);

  EndWrite();
  // Setup the Employees Table
  StartWrite();
  SetupEmployees();
  EndWrite();
end;

procedure TDatastore.PopulatePreferences();
var
  XMLPref: IXMLDOMDocument;
begin
  StartWrite();
  // Get the XML Document
  XMLPref := m_Rda2Server.Preferences;
  //XMLPref.save('Preferences.xml');

  // Populate Stores
  StoreManager.PopulateStores(DatabasePG, XMLPref, m_iCurrentSubId, m_strCurrentSubName);

  EndWrite();
  // Populate Employees
  StartWrite();
  PopulateEmployees(XMLPref);
  EndWrite();
end;

procedure TDatastore.SetupEmployees();
var
  NewTable: TTableOutline;
begin
  if TableExists('RP8Employees') then Exit;

  NewTable := TTableOutline.Create();

  PopulateTableEmployeesOutline(NewTable);

  DatabasePG.CreateTable(NewTable);

  FreeAndNil(NewTable);

  ///m_Rda2Server.Preferences.save(ExtractFilePath(paramstr(0)) + '\data\Rpro8Pref.xml');

  // Write Update
  WriteLastUpdate('RP8Employees');

end;

procedure TDatastore.PopulateEmployees(XMLPref: IXMLDOMDocument);
var
  XMLNodeList: IXMLDOMNodeList;
  XMLNode: IXMLDOMNode;

  i: integer;

  iEmployeeNo:  integer;
  strEmployee:  string;

  bInsertingRecord: boolean;
begin
//  if TableExists('RP8Employees') = false then
//    SetupEmployees;

  // Setup table for editing
  if SetTable(frmDatastore.UniTable, 'RP8Employees', '') = false then Exit;

  // Find the Clerk Node
  XMLNodeList := XMLPref.DocumentElement.getElementsByTagName('CLERK');

  if not Assigned(XMLNodeList) then Exit;

  // Get Employee Information
  for i := 0 to XMLNodeList.length - 1 do
  begin
    m_dsStats.AddProcessedRecord();
    XMLNode := XMLNodeList[i];

    iEmployeeNo := StrToInt(XMLNode.attributes.getNamedItem('CODE').text);
    strEmployee := XMLNode.attributes.getNamedItem('NAME').text;
    //if not frmDatastore.UniTable.active then frmDatastore.UniTable.open;
    if frmDatastore.UniTable.Locate('SubId;EmployeeNo', VarArrayOf([m_iCurrentSubId, iEmployeeNo]), []) then
    begin
      frmDatastore.UniTable.Edit;
      frmDatastore.UniTable.FieldByName('Employee').AsString := strEmployee;
      bInsertingRecord := false;
    end
    else
    begin
      frmDatastore.UniTable.Insert;
      frmDatastore.UniTable.FieldByName('SubId').AsInteger := m_iCurrentSubId;
      frmDatastore.UniTable.FieldByName('EmployeeNo').AsInteger := iEmployeeNo;
      frmDatastore.UniTable.FieldByName('Employee').AsString := strEmployee;
      bInsertingRecord := true;
    end;

    try
      frmDatastore.UniTable.Post;
      if bInsertingRecord then m_dsStats.AddRecord()
      else m_dsStats.AddUpdatedRecord();
    except on e: exception do
      begin
        LogError('Could not add employee to employees table', e.Message);
      end;
    end;
  end;

  // Log Last Update
  WriteLastUpdate('RP8Employees');
end;

procedure TDatastore.SetupInventoryQtys();
var
  NewTable: TTableOutline;
begin
  if TableExists('RP8InventoryQtys') then
    Exit;

  NewTable := TTableOutline.Create();

  PopulateTableInvnQtysOutline(NewTable);

  frmDatastore.SubTable2.Close;

  DatabasePG.CreateTable(NewTable);

  NewTable.Free;

  // Write Update
  WriteLastUpdate('RP8InventoryQtys');
end;

procedure TDatastore.PopulateInventoryQtys(RdaInvnDoc: IRdaDocument; iDocSeqNum: integer; var iRecordCutoffCount: integer; strFilename: string);
var
  iSubNo: integer;
  iStoreNo: integer;

  bIsNull: WordBool;

  varItemSid: variant;

  bInsertingRecord: boolean;

  // Fields for Rebuild Mode
  strOutputLine: string;
begin
  // IMPORTANT: The following tables should already be setup:
  // Subtable 2 = RP8InventoryQtys
  // Subtable 3 = Stores
  with frmDatastore do
  begin
    //Iterate over each store
    SubTable3.First;
    while not SubTable3.Eof do
    begin
      m_dsStats.AddProcessedRecord();
      iSubNo := SubTable3.FieldByName('SubId').AsInteger;
      iStoreNo := SubTable3.FieldByName('StoreNo').AsInteger;

      varItemSid := RdaInvnDoc.FieldByID(fidItemSID).Value;

      if m_bRebuildMode then
      begin
        strOutputLine := PrepareOutputField(iSubNo, 2);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(strFilename, 1);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(iDocSeqNum, 2);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(varItemSID, 2);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(iStoreNo, 2);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(RdaInvnDoc.GetSubDouble(fidQty, iStoreNo, bIsNull), 3);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(RdaInvnDoc.GetSubDouble(fidMin, iStoreNo, bIsNull), 3);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(RdaInvnDoc.GetSubDouble(fidMax, iStoreNo, bIsNull), 3);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(RdaInvnDoc.GetSubDouble(fidStrOrd, iStoreNo, bIsNull), 3);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(RdaInvnDoc.GetSubDouble(fidStrRcvd, iStoreNo, bIsNull), 3);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(RdaInvnDoc.GetSubDouble(fidStrSold, iStoreNo, bIsNull), 3);

        m_OutputFileSub2.Add(strOutputLine);
      end
      else
      begin
        if SubTable2.Locate('SubId;Filename;DocSeqNum;StoreNo', VarArrayOf([iSubNo, strFilename, iDocSeqNum, iStoreNo]), []) then
        begin
          SubTable2.Edit;
          bInsertingRecord := false;
        end
        else
        begin
          SubTable2.Insert;
          bInsertingRecord := true;
        end;

          SubTable2.FieldByName('ItemSID').AsVariant        := varItemSid;
          SubTable2.FieldByName('DocSeqNum').AsInteger      := iDocSeqNum;
          SubTable2.FieldByName('SubId').AsInteger          := iSubNo;
          SubTable2.FieldByName('Filename').AsString        := strFilename;
          SubTable2.FieldByName('StoreNo').AsInteger        := iStoreNo;
          SubTable2.FieldByName('OnHand').AsVariant         := RdaInvnDoc.GetSubDouble(fidQty, iStoreNo, bIsNull);
          //SubTable2.FieldByName('InTransitOut').AsVariant   := RdaInvnDoc.GetSubDouble(fidQty, iStoreNo, bIsNull);
          //SubTable2.FieldByName('InTransitIn').AsVariant    := RdaInvnDoc.GetSubDouble(fidQty, iStoreNo, bIsNull);
          SubTable2.FieldByName('Min').AsVariant            := RdaInvnDoc.GetSubDouble(fidMin, iStoreNo, bIsNull);
          SubTable2.FieldByName('Max').AsVariant            := RdaInvnDoc.GetSubDouble(fidMax, iStoreNo, bIsNull);
          SubTable2.FieldByName('OnOrder').AsVariant        := RdaInvnDoc.GetSubDouble(fidStrOrd, iStoreNo, bIsNull);
          SubTable2.FieldByName('Received').AsVariant       := RdaInvnDoc.GetSubDouble(fidStrRcvd, iStoreNo, bIsNull);
          SubTable2.FieldByName('Sold').AsVariant           := RdaInvnDoc.GetSubDouble(fidStrSold, iStoreNo, bIsNull);

        try
          SubTable2.Post;
          if bInsertingRecord then m_dsStats.AddRecord()
          else m_dsStats.AddUpdatedRecord();
        except on e: exception do
          begin
            LogError('Could not add record to table: ' + SubTable2.TableName, e.Message);
          end;
        end;

        iRecordCutoffCount := iRecordCutoffCount + 1;
      end;

      SubTable3.Next;
    end;
  end;
end;

procedure TDatastore.SetupPriceLevels();
var
  NewTable: TTableOutline;
begin
  if TableExists('RP8InventoryPriceLevels') then
    Exit;

  NewTable := TTableOutline.Create();

  PopulateTableInvnPriceOutline(NewTable);

  frmDatastore.SubTable2.Close;

  DatabasePG.CreateTable(NewTable);

  FreeAndNil(NewTable);

  // Write Update
  WriteLastUpdate('RP8InventoryPriceLevels');
end;

procedure TDatastore.PopulatePriceLevels(RdaInvnDoc: IRdaDocument; iDocSeqNum: integer; var iRecordCutoffCount: integer; iPriceLevels: integer; strFilename: string);
var
  bIsNull: WordBool;

  i: integer;

  varItemSID: variant;

  bRecordInserted: boolean;

  // Fields for Rebuild Mode
  strOutputLine: string;
begin
  // The following tables should already be setup:
  // Subtable 1: RP8InventoryPriceLevels

  with frmDatastore do
  begin
    // Iterate over each price level
    for i := 1 to iPriceLevels do
    begin
      m_dsStats.AddProcessedRecord();

      varItemSID := RdaInvnDoc.FieldByID(fidItemSID).Value;

      if m_bRebuildMode then
      begin
        strOutputLine := PrepareOutputField(m_iCurrentSubId, 2);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(strFilename, 1);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(iDocSeqNum, 1);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(varItemSID, 2);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(RdaInvnDoc.FieldByID(fidItemNo).Value, 2);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(i, 2);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(RdaInvnDoc.GetSubDouble(fidInvnPrc, i, bIsNull), 3);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(RdaInvnDoc.GetSubDouble(fidInvnPWT, i, bIsNull), 3);

        m_OutputFileSub1.Add(strOutputLine);
      end
      else
      begin
        if SubTable1.Locate('SubId;Filename;DocSeqNum;PriceLevel', VarArrayOf([m_iCurrentSubId, strFilename, iDocSeqNum, i]), []) then
        begin
          SubTable1.Edit;
          bRecordInserted := false;
        end
        else
        begin
          SubTable1.Insert;
          bRecordInserted := true;
        end;
          SubTable1.FieldByName('SubId').AsInteger          := m_iCurrentSubId;
          SubTable1.FieldByName('Filename').AsString        := strFilename;
          SubTable1.FieldByName('DocSeqNum').AsInteger      := iDocSeqNum;
          SubTable1.FieldByName('ItemSID').AsVariant        := varItemSID;
          SubTable1.FieldByName('ItemNo').AsVariant         := RdaInvnDoc.FieldByID(fidItemNo).Value;
          SubTable1.FieldByName('PriceLevel').AsVariant     := i;
          SubTable1.FieldByName('P$').AsVariant             := RdaInvnDoc.GetSubDouble(fidInvnPrc, i, bIsNull);
          SubTable1.FieldByName('P$T$').AsVariant           := RdaInvnDoc.GetSubDouble(fidInvnPWT, i, bIsNull);

        try
          SubTable1.Post;
          if bRecordInserted then m_dsStats.AddRecord()
          else m_dsStats.AddUpdatedRecord();
        except on e: exception do
          begin
            LogError('Could not update record for table: ' + SubTable1.TableName, e.Message);
          end;
        end;

        iRecordCutoffCount := iRecordCutoffCount + 1;
      end;
    end;
  end;
end;

procedure TDatastore.SetupTenders();
var
  NewTable: TTableOutline;
begin
  if TableExists('RP8InvoiceTenders') then
    Exit;

  NewTable := TTableOutline.Create();
  NewTable.TableName := 'RP8InvoiceTenders';

  NewTable.AddField('SubId', 2);
  NewTable.AddField(SFilename1, 1, 40);
  NewTable.AddField('DocSeqNum', 2);
  NewTable.AddField('DocRef', 2);
  NewTable.AddField('SubDocSeqNum', 2);
  NewTable.AddField('TenderType', 1, 20);
  NewTable.AddField('Amount', 3);
  NewTable.AddField('Description', 1, 50);
  NewTable.AddField('Info', 1, 200);


  frmDatastore.SubTable2.Close;

  DatabasePG.CreateTable(NewTable);

  NewTable.Free;

  // Write Update
  WriteLastUpdate('RP8InvoiceTenders');
end;

procedure TDatastore.PopulateTenders(RdaInvoiceDoc: IRdaDocument; iDocSeqNum: integer; strFilename: string);
var
  RdaTender: IRdaTender;
  TenderItemList: IRdaCollection;
  tempTenderItem: IUnknown;
  TenderItem: IRdaTenderItem;

  varDocSID: variant;

  i: integer;

  // Fields for Rebuild Mode
  strOutputLine: string;
begin
  // Open the Retail Pro 8 Invoices File
  with frmDatastore do
  begin
    // Get the Tender Items
    RdaTender := RdaInvoiceDoc.CustomInterface as IRdaTender;
    TenderItemList := RdaTender.TenderItems;
    RdaTender.XML;

    varDocSID := RdaInvoiceDoc.FieldByID(fidDocSID).Value;

    if m_bRebuildMode = false then
    begin
      while SubTable2.Locate('SubId;Filename;DocRef', VarArrayOf([m_iCurrentSubId, strFilename, varDocSID]), []) do
      begin
        SubTable2.Delete;
      end;
    end;

    for i := 0 to TenderItemList.length - 1 do
    begin
      m_dsStats.AddProcessedRecord();
      tempTenderItem := TenderItemList.item(i);
      TenderItem := tempTenderItem as IRdaTenderItem;

      if m_bRebuildMode then
      begin
        strOutputLine := PrepareOutputField(m_iCurrentSubId, 2);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(strFilename, 1);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(iDocSeqNum, 2);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(varDocSID, 2);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(i + 1, 2);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(TenderItem.TenderType, 1);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(TenderItem.Amount, 3);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(TenderItem.Desc, 1);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(TenderItem.Info, 1);

        m_OutputFileSub2.Add(strOutputLine);
      end
      else
      begin
        SubTable2.Insert;
          SubTable2.FieldByName('SubId').AsInteger := m_iCurrentSubId;
          SubTable2.FieldByName('Filename').AsString := strFilename;
          SubTable2.FieldByName('DocSeqNum').AsInteger :=  iDocSeqNum;
          SubTable2.FieldByName('DocRef').AsVariant :=  varDocSID;
          SubTable2.FieldByName('DocSeqNum').AsInteger :=  i;
          SubTable2.FieldByName('TenderType').AsVariant :=  TenderItem.TenderType;
          SubTable2.FieldByName('Amount').AsVariant :=  TenderItem.Amount;
          SubTable2.FieldByName('Description').AsVariant := TenderItem.Desc;
          SubTable2.FieldByName('Info').AsVariant := TenderItem.Info;

        try
          SubTable2.Post;
          m_dsStats.AddRecord();
        except on e: exception do
          begin
            LogError('Could not update record for table: ' + SubTable2.TableName, e.Message);
          end;
        end;
      end;
    end;

    if RdaTender.Undefined > 0 then
    begin
      if m_bRebuildMode then
      begin
        strOutputLine := PrepareOutputField(m_iCurrentSubId, 2);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(strFilename, 1);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(iDocSeqNum, 2);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(varDocSID, 2);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(0, 2);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(SUndefined, 1);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField(RdaTender.Undefined, 3);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField('', 1);
        strOutputLine := strOutputLine + m_strOutputDelimiter + PrepareOutputField('', 1);

        m_OutputFileSub2.Add(strOutputLine);
      end
      else
      begin
        SubTable2.Insert;
          SubTable2.FieldByName('SubId').AsInteger := m_iCurrentSubId;
          SubTable2.FieldByName('Filename').AsString := strFilename;
          SubTable2.FieldByName('DocSeqNum').AsInteger :=  i + 1;
          SubTable2.FieldByName('DocRef').AsVariant :=  varDocSID;
          SubTable2.FieldByName('DocSeqNum').AsInteger :=  0;
          SubTable2.FieldByName('TenderType').AsVariant :=  SUndefined1;
          SubTable2.FieldByName('Amount').AsVariant :=  RdaTender.Undefined;
          SubTable2.FieldByName('Description').AsVariant :=  '';
          SubTable2.FieldByName('Info').AsVariant :=  '';

        try
          SubTable2.Post;
         m_dsStats.AddRecord();
        except on e: exception do
          begin
            LogError('Could not update record for table: ' + SubTable2.TableName, e.Message);
          end; // End Exception
        end; // End try
      end; //and if Rebuild Mode
    end; // End if Tenders Undefined
  end;  // End With
end;

procedure TDatastore.SetupInternalTables();
begin
  SetupLastUpdateTable();
  SetupLogTable();
  SetupCommonTable();
end;

procedure TDatastore.SetupLastUpdateTable();
var
  TableLastUpdate: TTableOutline;

  TableList: TStringList;
begin
  StartWrite();
  // Check if the Last Update table exists
  TableList := TStringList.Create;
  frmDatastore.UniConnection.GetTableNames(TableList, false);

  if TableList.IndexOf('LastUpdate') > -1 then
  begin
    frmDatastore.TableLastUpdate.TableName := 'LastUpdate';
    frmDatastore.TableLastUpdate.Open;
    TableList.Free;
    EndWrite();
    Exit;
  end;

  TableList.Free;


  TableLastUpdate := TTableOutline.Create();

  PopulateTableLastUpdateOutline(TableLastUpdate);

  DatabasePG.CreateTable(TableLastUpdate);


  TableLastUpdate.Free;

  frmDatastore.TableLastUpdate.TableName := 'LastUpdate';

  frmDatastore.TableLastUpdate.Active := true;

  EndWrite();
end;

procedure TDatastore.SetupLogTable();
begin
  if TableExists('DatastoreLog') then
  begin
    // Nothing!
  end
  else
  begin
    frmDatastoreLogger.CreateLogTable(DatabasePG);
  end;
end;

procedure TDatastore.SetupCommonTable();
var
  TableCommon: TTableOutline;
begin
  if TableExists('DatastoreCommon') then
  begin
    // Nothing!
  end
  else
  begin
    TableCommon := TTableOutline.Create;

    PopulateTableCommonOutline(TableCommon);

    DatabasePG.CreateTable(TableCommon);

    FreeAndNil(TableCommon);

    UpdateDatabaseVersion();
  end;
end;

function TDatastore.ValidRowForImport(RdaDoc: IRdaDocument; iTableId: integer; dtUpdateFrom: TDateTime): boolean;
begin
  Result := true;

  case iTableId of
    tblDepartments:
      begin
        // All Departments should be valid
      end;
    tblCustomers:
      begin
        // All Customers should be valid
      end;
    tblVendors:
      begin
        // All Vendors should be valid
      end;
    tblItems:
      begin
        if RdaDoc.FieldByID(fidItemSID).Text = '' then // If this item row is blank, it is invalid
        begin
          m_dsStats.AddInvnEmptyRow();
          Result := false;
        end;
      end;
    tblInvoices:
      begin
        if CompareDate(RdaDoc.FieldByID(fidDocDate).Value, dtUpdateFrom) <= 0 then // If the date is not within the date range
          Result := false;
      end;
    tblPOs:
      begin
        // All POs should be valid
      end;
    tblSOs:
      begin
        // All SOs should be valid
      end;
    tblFrmrVouchers:
      begin
        if CompareDate(RdaDoc.FieldByID(fidDocDate).Value, dtUpdateFrom) <= 0 then // Date compare
          Result := false;
      end;
    tblPendVouchers:
      begin
        // All pending vouchers should be valid
      end;
    tblASNVouchers:
      begin
        // All ASN Vouchers should be valid
      end;
    tblMemos:
      begin
        if CompareDate(RdaDoc.FieldByID(fidDocDate).Value, dtUpdateFrom) <= 0 then // Date compare
          Result := false;
      end;
    tblSlips:
      begin
        if CompareDate(RdaDoc.FieldByID(fidDocDate).Value, dtUpdateFrom) <= 0 then  // Date compare
          Result := false;
      end;
    tblSubLocDefs:
      begin
        // All SubLocs should be valid
      end;
    tblSubLocs:
      begin
        // All SubLocs should be valid
      end;
    tblMovNotes:
      begin
        // All Movement Notes should be valid
      end;
    tblMovOrders:
      begin
        // All Movement Orders should be valid
      end;
    tblTOs:
      begin
        // All Transfer Orders should be valid
      end;
  end;

end;

function TDatastore.IsModified(RdaDoc: IRdaDocument; iTableId: integer; iDocSeqNum: integer; strFilename: string): boolean;
var
  dtTableLastModified: TDateTime;
begin
  Result := false;
  // This will compare the last modified date of a document compared to
  // The last modified date of the table

   if frmDatastore.TableLastUpdate.Locate('SubId;TableName', VarArrayOf([m_iCurrentSubId, GetTableName(iTableId)]), []) then
   begin
     dtTableLastModified := frmDatastore.TableLastUpdate.FieldByName('LastUpdated').AsDateTime;
   end
   else
   begin
     Result := true;
     Exit;
   end;

  case iTableId of
    tblDepartments:
      begin
        Result := true; // No Modified Date Available
      end;
    tblCustomers:
      begin
        Result := true; // No Modified Date Available
      end;
    tblVendors:
      begin
        Result := true; // No Modified Date Available
      end;
    tblItems:
      begin
        if CompareDateTime(RdaDoc.FieldByID(fidDocLastEdit).Value, dtTableLastModified) > 0 then // If the modified date is greater than the last updated date
          Result := true;
      end;
    tblInvoices:
      begin
        if CompareDateTime(RdaDoc.FieldByID(fidDocLastEdit).Value, dtTableLastModified) > 0 then // If the modified date is greater than the last updated date
        begin
          Result := true;
        end;
      end;
    tblPOs:
      begin
        if CompareDateTime(RdaDoc.FieldByID(fidDocLastEdit).Value, dtTableLastModified) > 0 then // If the modified date is greater than the last updated date
          Result := true;
      end;
    tblSOs:
      begin
        if CompareDateTime(RdaDoc.FieldByID(fidDocLastEdit).Value, dtTableLastModified) > 0 then // If the modified date is greater than the last updated date
          Result := true;
      end;
    tblFrmrVouchers:
      begin
        if CompareDateTime(RdaDoc.FieldByID(fidDocLastEdit).Value, dtTableLastModified) > 0 then // If the modified date is greater than the last updated date
          Result := true;
      end;
    tblPendVouchers:
      begin
        if CompareDateTime(RdaDoc.FieldByID(fidDocLastEdit).Value, dtTableLastModified) > 0 then // If the modified date is greater than the last updated date
          Result := true;
      end;
    tblASNVouchers:
      begin
        if CompareDateTime(RdaDoc.FieldByID(fidDocLastEdit).Value, dtTableLastModified) > 0 then // If the modified date is greater than the last updated date
          Result := true;
      end;
    tblMemos:
      begin
        if CompareDateTime(RdaDoc.FieldByID(fidDocLastEdit).Value, dtTableLastModified) > 0 then // If the modified date is greater than the last updated date
          Result := true;
      end;
    tblSlips:
      begin
        if CompareDateTime(RdaDoc.FieldByID(fidDocLastEdit).Value, dtTableLastModified) > 0 then // If the modified date is greater than the last updated date
          Result := true;
      end;
    tblSubLocDefs:
      begin
        Result := true; // No Modified Date Available
      end;
    tblSubLocs:
      begin
        Result := true; // No Modified Date Available
      end;
    tblMovNotes:
      begin
        if CompareDateTime(RdaDoc.FieldByID(fidDocLastEdit).Value, dtTableLastModified) > 0 then // If the modified date is greater than the last updated date
          Result := true;
      end;
    tblMovOrders:
      begin
       if CompareDateTime(RdaDoc.FieldByID(fidDocLastEdit).Value, dtTableLastModified) > 0 then // If the modified date is greater than the last updated date
          Result := true;
      end;
    tblTOs:
      begin
        if CompareDateTime(RdaDoc.FieldByID(fidDocLastEdit).Value, dtTableLastModified) > 0 then // If the modified date is greater than the last updated date
          Result := true;
      end;
  end;
end;

procedure TDatastore.ClearAllTables(iSubId: integer = -1);
begin
  DatabasePG.ClearTable('Stores', iSubId);
  DatabasePG.ClearTable('RP8InventoryDepartments', iSubId);
  DatabasePG.ClearTable('RP8Customers', iSubId);
  DatabasePG.ClearTable('RP8InventoryVendors', iSubId);
  DatabasePG.ClearTable('RP8InventoryItems, iSubId');
  DatabasePG.ClearTable('RP8Invoices', iSubId);
  DatabasePG.ClearTable('RP8POs', iSubId);
  DatabasePG.ClearTable('RP8SOs', iSubId);
  DatabasePG.ClearTable('RP8VouchersFormer', iSubId);
  DatabasePG.ClearTable('RP8VouchersPending', iSubId);
  DatabasePG.ClearTable('RP8VouchersASN', iSubId);
  DatabasePG.ClearTable('RP8Memos', iSubId);
  DatabasePG.ClearTable('RP8Slips', iSubId);
  DatabasePG.ClearTable('RP8SubLocDefs', iSubId);
  DatabasePG.ClearTable('RP8SubLocs', iSubId);
  DatabasePG.ClearTable('RP8MovementNotes', iSubId);
  DatabasePG.ClearTable('RP8MovementOrders', iSubId);
  DatabasePG.ClearTable('RP8TOs', iSubId);
  DatabasePG.ClearTable('RP8POItems', iSubId);
  DatabasePG.ClearTable('RP8InvoiceItem', iSubId);
  DatabasePG.ClearTable('RP8SOItems', iSubId);
  DatabasePG.ClearTable('RP8SODeposits', iSubId);
  DatabasePG.ClearTable('RP8SOHistory', iSubId);
  DatabasePG.ClearTable('RP8VoucherItems', iSubId);
  DatabasePG.ClearTable('RP8MemoItems', iSubId);
  DatabasePG.ClearTable('RP8SlipItems', iSubId);
  DatabasePG.ClearTable('RP8MovementNoteItems', iSubId);
  DatabasePG.ClearTable('RP8MovementOrderItems', iSubId);
  DatabasePG.ClearTable('RP8TOItems', iSubId);
  DatabasePG.ClearTable('RP8Employees', iSubId);
  DatabasePG.ClearTable('RP8InventoryPriceLevels', iSubId);
  DatabasePG.ClearTable('RP8InventoryQtys', iSubId);
  DatabasePG.ClearTable('RP8InvoiceTenders', iSubId);

  ResetLastUpdate('RP8InventoryDepartments');
  ResetLastUpdate('RP8Customers');
  ResetLastUpdate('RP8InventoryVendors');
  ResetLastUpdate('RP8InventoryItems');
  ResetLastUpdate('RP8Invoices');
  ResetLastUpdate('RP8POs');
  ResetLastUpdate('RP8SOs');
  ResetLastUpdate('RP8VouchersFormer');
  ResetLastUpdate('RP8VouchersPending');
  ResetLastUpdate('RP8VouchersASN');
  ResetLastUpdate('RP8Memos');
  ResetLastUpdate('RP8Slips');
  ResetLastUpdate('RP8SubLocDefs');
  ResetLastUpdate('RP8SubLocs');
  ResetLastUpdate('RP8MovementNotes');
  ResetLastUpdate('RP8MovementOrders');
  ResetLastUpdate('RP8TOs');
  ResetLastUpdate('RP8POItems');
  ResetLastUpdate('RP8InvoiceItem');
  ResetLastUpdate('RP8SOItems');
  ResetLastUpdate('RP8SODeposits');
  ResetLastUpdate('RP8SOHistory');
  ResetLastUpdate('RP8VoucherItems');
  ResetLastUpdate('RP8MemoItems');
  ResetLastUpdate('RP8SlipItems');
  ResetLastUpdate('RP8MovementNoteItems');
  ResetLastUpdate('RP8MovementOrderItems');
  ResetLastUpdate('RP8TOItems');
  ResetLastUpdate('RP8Employees');
  ResetLastUpdate('RP8InventoryPriceLevels');
  ResetLastUpdate('RP8InventoryQtys');
  ResetLastUpdate('RP8InvoiceTenders');
end;

procedure TDatastore.ClearSelectedTables(iSubId: integer = -1);
begin
  DatabasePG.ClearTable('Stores', iSubId);

  if m_Settings.IncludeInventory then
  begin
    UpdateLog('Clearing Inventory Tables');

    DatabasePG.ClearTable('RP8InventoryDepartments', iSubId);
    DatabasePG.ClearTable('RP8InventoryVendors', iSubId);
    DatabasePG.ClearTable('RP8InventoryItems', iSubId);
    DatabasePG.ClearTable('RP8InventoryPriceLevels', iSubId);
    DatabasePG.ClearTable('RP8InventoryQtys', iSubId);

    ResetLastUpdate('RP8InventoryDepartments');
    ResetLastUpdate('RP8InventoryVendors');
    ResetLastUpdate('RP8InventoryItems');
    ResetLastUpdate('RP8InventoryPriceLevels');
    ResetLastUpdate('RP8InventoryQtys');
  end;

  if m_Settings.IncludeCustomers then
  begin
    UpdateLog('Clearing Customer Table');

    DatabasePG.ClearTable('RP8Customers', iSubId);

    ResetLastUpdate('RP8Customers');
  end;

  if m_Settings.IncludeInvoices then
  begin
    UpdateLog('Clearing Invoice Tables');

    DatabasePG.ClearTable('RP8Invoices', iSubId);
    DatabasePG.ClearTable('RP8InvoiceItem', iSubId);
    DatabasePG.ClearTable('RP8InvoiceTenders', iSubId);

    ResetLastUpdate('RP8Invoices');
    ResetLastUpdate('RP8InvoiceItem');
    ResetLastUpdate('RP8InvoiceTenders');
  end;

  if m_Settings.IncludePOs then
  begin
    UpdateLog('Clearing Purchase Order Tables');

    DatabasePG.ClearTable('RP8POs', iSubId);
    DatabasePG.ClearTable('RP8POItems', iSubId);

    ResetLastUpdate('RP8POs');
    ResetLastUpdate('RP8POItems');
  end;

  if m_Settings.IncludeSalesOrders then
  begin
    UpdateLog('Clearing Sales Orders Tables');

    DatabasePG.ClearTable('RP8SOs', iSubId);
    DatabasePG.ClearTable('RP8SOItems', iSubId);
    DatabasePG.ClearTable('RP8SODeposits', iSubId);
    DatabasePG.ClearTable('RP8SOHistory', iSubId);

    ResetLastUpdate('RP8SOs');
    ResetLastUpdate('RP8SOItems');
    ResetLastUpdate('RP8SODeposits');
    ResetLastUpdate('RP8SOHistory');
  end;

  if m_Settings.IncludeVouchers then
  begin
    UpdateLog('Clearing Voucher Tables');

    DatabasePG.ClearTable('RP8VouchersFormer', iSubId);
    DatabasePG.ClearTable('RP8VouchersPending', iSubId);
    DatabasePG.ClearTable('RP8VouchersASN', iSubId);
    DatabasePG.ClearTable('RP8VoucherItems', iSubId);

    ResetLastUpdate('RP8VouchersFormer');
    ResetLastUpdate('RP8VouchersPending');
    ResetLastUpdate('RP8VouchersASN');
    ResetLastUpdate('RP8VoucherItems');
  end;

  if m_Settings.IncludeMemos then
  begin
    UpdateLog('Clearing Memo Tables');
    DatabasePG.ClearTable('RP8Memos', iSubId);
    DatabasePG.ClearTable('RP8MemoItems', iSubId);

    ResetLastUpdate('RP8Memos');
    ResetLastUpdate('RP8MemoItems');
  end;

  if m_Settings.IncludeSlips then
  begin
    UpdateLog('Clearing Slip Tables');
    DatabasePG.ClearTable('RP8Slips', iSubId);
    DatabasePG.ClearTable('RP8SlipItems', iSubId);

    ResetLastUpdate('RP8Slips');
    ResetLastUpdate('RP8SlipItems');
  end;

  if m_Settings.IncludeMoveNotes then
  begin
    UpdateLog('Clearing Movement Note Tables');
    DatabasePG.ClearTable('RP8MovementNotes', iSubId);
    DatabasePG.ClearTable('RP8MovementNoteItems', iSubId);

    ResetLastUpdate('RP8MovementNotes');
    ResetLastUpdate('RP8MovementNoteItems');
  end;

  if m_Settings.IncludeMoveOrders then
  begin
    UpdateLog('Clearing Movement Order Tables');
    DatabasePG.ClearTable('RP8MovementOrders', iSubId);
    DatabasePG.ClearTable('RP8MovementOrderItems', iSubId);

    ResetLastUpdate('RP8MovementOrders');
    ResetLastUpdate('RP8MovementOrderItems');
  end;

  if m_Settings.IncludeTOs then
  begin
    UpdateLog('Clearing Transfer Order Tables');
    DatabasePG.ClearTable('RP8TOs', iSubId);
    DatabasePG.ClearTable('RP8TOItems', iSubId);

    ResetLastUpdate('RP8TOs');
    ResetLastUpdate('RP8TOItems');
  end;

  if m_Settings.IncludeSubLocs then
  begin
    UpdateLog('Clearing SubLoc Tables');
    DatabasePG.ClearTable('RP8SubLocDefs', iSubId);
    DatabasePG.ClearTable('RP8SubLocs', iSubId);

    ResetLastUpdate('RP8SubLocDefs');
    ResetLastUpdate('RP8SubLocs');
  end;

  if m_Settings.IncludePreferences then
  begin
    UpdateLog('Clearing Employee Table');
    DatabasePG.ClearTable('RP8Employees', iSubId);

    ResetLastUpdate('RP8Employees');
  end;
end;

procedure TDatastore.StartWrite();
begin
  DatabasePG.StartWrite;
end;

procedure TDatastore.EndWrite();
begin
  DatabasePG.EndWrite;
end;

function TDatastore.RecordExists(RdaDocument: IRdaDocument; iTableId: integer; strFilename: string; iDocSeqNum: integer): boolean;
var
  iKeyFieldId: integer;
  strFieldName: string;
  varKeyValue: variant;

  RdaField: IRdaField;

  bExtendedId: boolean;
  iField2Id: integer;
  iField3Id: integer;
  strField2Name: string;
  strField3Name: string;
  varField2: variant;
  varField3: variant;
begin
  bExtendedId := false;
  iField2Id := -1;
  iField3Id := -1;

  case iTableId of
    tblDepartments:   iKeyFieldId := fidDC;
    tblCustomers:     iKeyFieldId := fidCustSID;
    tblVendors:       iKeyFieldId := fidVC;
    tblItems:         iKeyFieldId := fidItemSID;
    tblInvoices:
      begin
        iKeyFieldId := fidDocSID;

        bExtendedId := true;
        iField2Id := fidDocDate;
      end;
    tblPOs:
      begin
        iKeyFieldId := fidPONumber;

        bExtendedId := true;
        iField2Id := fidPODate;
        iField3Id := -1;
      end;
    tblSOs:
      begin
        iKeyFieldId := fidSONum;

        bExtendedId := true;
        iField2Id := fidSOTargetStore;
        iField3Id := fidSOOrderedDate;
      end;
    tblFrmrVouchers:
      begin
        iKeyFieldId := fidDocSID;

        bExtendedId := true;
        iField2Id := fidDocDate;
      end;
    tblPendVouchers:
      begin
        iKeyFieldId := fidDocSID;

        bExtendedId := true;
        iField2Id := fidDocDate;
      end;
    tblAsnVouchers:
      begin
        iKeyFieldId := fidDocSID;

        bExtendedId := true;
        iField2Id := fidDocDate;
      end;
    tblMemos:
      begin
        iKeyFieldId := fidDocSID;

        bExtendedId := true;
        iField2Id := fidDocDate;
      end;
    tblSlips:
      begin
        iKeyFieldId := fidDocSID;

        bExtendedId := true;
        iField2Id := fidDocDate;
      end;
    tblSubLocDefs:    iKeyFieldId := fidSubLocSID;
    tblSubLocs:       iKeyFieldId := fidSubLocId;
    tblMovNotes:
      begin
        iKeyFieldId := fidMovNoteNumber;

        bExtendedId := true;
        iField2Id := fidStore;
        iField3Id := fidDocDate;
      end;
    tblMovOrders:
      begin
        iKeyFieldId := fidMONumber;

        bExtendedId := true;
        iField2Id := fidStore;
        iField3Id := fidDocDate;
      end;
    tblTOs:
      begin
        iKeyFieldId := fidTONumber;

        bExtendedId := true;
        iField2Id := fidTOTransferFrom;
        iField3Id := fidTODate;
      end;
  end;

  RdaField := RdaDocument.FieldByID(iKeyFieldId);
  varKeyValue := RdaField.Value;
  varKeyValue := Trim(varKeyValue);
  strFieldName := GetRproFieldName(RdaField);

  // The following assumes that the correct table has already been set
  // If it has not, this function should not have been called
  if bExtendedID = true then
  begin
    RdaField := RdaDocument.FieldByID(iField2Id);
    varField2 := RdaField.Value;
    strField2Name := GetRproFieldName(RdaField);

    if iField3ID > -1 then
    begin
      RdaField := RdaDocument.FieldByID(iField3Id);
      varField3 := RdaField.Value;
      strField3Name := GetRproFieldName(RdaField);

      Result := frmDataStore.UniTable.Locate('SubId;Filename;DocSeqNum;' + strFieldName + ';' + strField2Name + ';' + strField3Name, VarArrayOf([m_iCurrentSubId, strFilename, iDocSeqNum, varKeyValue, varField2, varField3]), []);
    end
    else Result := frmDataStore.UniTable.Locate('SubId;Filename;DocSeqNum;' + strFieldName + ';' + strField2Name, VarArrayOf([m_iCurrentSubId, strFilename, iDocSeqNum, varKeyValue, varField2]), []);
  end
  else Result := frmDataStore.UniTable.Locate('SubId;Filename;DocSeqNum;' + strFieldName, VarArrayOf([m_iCurrentSubId, strFilename, iDocSeqNum, varKeyValue]), []);
end;

function TDatastore.GetRproSubId(): integer;
begin
  Result := StrToInt(m_Rda2Server.Preferences.documentElement.getElementsByTagName(SSTORES_AND_REGIONS4)[0].attributes.getNamedItem('SBS_NO').text);
end;

function TDatastore.RunDatastoreCopy(OutputFile: TStringList; strTablename: string; iYear: integer = -1; iMonth: integer = -1): boolean;
var
  strExceptionMessage: string;
  strErrorMessage: string;

  bErrorFound: boolean;
  bRetry: boolean;
  frmPGDatastoreCopy : TfrmPGDatastoreCopy;
begin
  frmPGDatastoreCopy := TfrmPGDatastoreCopy.Create(nil);

  try
    frmPGDatastoreCopy.CopyIntoDatastore(OutputFile, strTablename, iYear, iMonth, true);
    bErrorFound := false;
    Result := true;
  except on e: exception do
    begin
      // First check if we should retry this problem
      if e.Message = SExtraDataAfterLastExpectedC then bRetry := true
      else bRetry := false;

      strExceptionMessage := e.Message;
      bErrorFound := true;
    end;
  end;

//  if bErrorFound then
//  begin
//    FreeAndNil(frmPGDatastoreCopy);
//    Application.CreateForm(TfrmPGDatastoreCopy, frmPGDatastoreCopy);
//  end;

  if bRetry then
  begin
    try
      frmPGDatastoreCopy.CopyIntoDatastore(OutputFile, strTablename, iYear, iMonth, true);
      bErrorFound := false;
      Result := true;
    except on e: exception do
      begin
        strExceptionMessage := e.Message;
        bErrorFound := true;
      end;
    end;

  end;

  if bErrorFound then
  begin
    strErrorMessage := 'Could not update ' + strTablename;
      if iYear >= 0 then
      begin
        strErrorMessage := strErrorMessage + ' for ' + FormatSettings.LongMonthNames[iMonth] + ' ' + IntToStr(iYear);
      end;

      ListErrors.Add(strErrorMessage);
      LogError(strErrorMessage, strExceptionMessage);

      OutputFile.Clear;
      Result := false;
  end;

  // Finish
  FreeAndNil(frmPGDatastoreCopy);
end;

procedure TDatastore.UpdateLog(strMessage: string);
begin
  frmDatastoreLogger.UpdateLog(strMessage);
end;

procedure TDatastore.LogError(strDetails: string; strError: string);
begin
  m_dsStats.AddErrorCount();

  frmDatastoreLogger.LogError(strDetails, strError);

  if m_bSuppressErrors = false then ShowMessage(strDetails + '. Error: ' + strError);
end;

procedure TDatastore.DeleteFileData(iTableId: integer; strRproFilename: string; iSubId: integer);
begin
  case iTableId of
    tblItems:
      begin
        DeleteMonth('RP8InventoryDepartments', strRproFilename, m_iCurrentSubId);
        DeleteMonth('RP8InventoryVendors', strRproFilename, m_iCurrentSubId);
        DeleteMonth('RP8InventoryItems', strRproFilename, m_iCurrentSubId);
        DeleteMonth('RP8InventoryPriceLevels', strRproFilename, m_iCurrentSubId);
        DeleteMonth('RP8InventoryQtys', strRproFilename, m_iCurrentSubId);
      end;
    tblInvoices:
      begin
        DeleteMonth('RP8Invoices', strRproFilename, m_iCurrentSubId);
        DeleteMonth('RP8InvoiceItem', strRproFilename, m_iCurrentSubId);
        DeleteMonth('RP8InvoiceTenders', strRproFilename, m_iCurrentSubId);
      end;
    tblFrmrVouchers:
      begin
        DeleteMonth('RP8VouchersFormer', strRproFilename, m_iCurrentSubId);
        DeleteMonth('RP8VoucherItems', strRproFilename, m_iCurrentSubId);
      end;
    tblAsnVouchers:
      begin
        DatabasePG.ClearTable('RP8VouchersASN', m_iCurrentSubId);
        DeleteMonth('RP8VoucherItems', strRproFilename, m_iCurrentSubId);
      end;
    tblPendVouchers:
      begin
        DatabasePG.ClearTable('RP8VouchersPending', m_iCurrentSubId);
        DeleteMonth('RP8VoucherItems', strRproFilename, m_iCurrentSubId);
      end;
    tblMemos:
      begin
        DeleteMonth('RP8Memos', strRproFilename, m_iCurrentSubId);
        DeleteMonth('RP8MemoItems', strRproFilename, m_iCurrentSubId);
      end;
    tblSlips:
      begin
        DeleteMonth('RP8Slips', strRproFilename, m_iCurrentSubId);
        DeleteMonth('RP8SlipItems', strRproFilename, m_iCurrentSubId);
      end;
    tblMovOrders:
      begin
        DeleteMonth('RP8MovementOrders', strRproFilename, m_iCurrentSubId);
        DeleteMonth('RP8MovementOrderItems', strRproFilename, m_iCurrentSubId);
      end;
    tblMovNotes:
      begin
        DeleteMonth('RP8MovementNotes', strRproFilename, m_iCurrentSubId);
        DeleteMonth('RP8MovementNoteItems', strRproFilename, m_iCurrentSubId);
      end;
    tblSOs:
      begin
        DeleteMonth('RP8SOs', strRproFilename, m_iCurrentSubId);
        DeleteMonth('RP8SOItems', strRproFilename, m_iCurrentSubId);
        DeleteMonth('RP8SODeposits', strRproFilename, m_iCurrentSubId);
        DeleteMonth('RP8SOHistory', strRproFilename, m_iCurrentSubId);
      end;
    tblPOs:
      begin
        DeleteMonth('RP8POs', strRproFilename, m_iCurrentSubId);
        DeleteMonth('RP8POItems', strRproFilename, m_iCurrentSubId);
      end;
    tblTOs:
      begin
        DeleteMonth('RP8TOs', strRproFilename, m_iCurrentSubId);
        DeleteMonth('RP8TOItems', strRproFilename, m_iCurrentSubId);
      end
    else DeleteMonth(GetTableName(iTableId), strRproFilename, iSubId);
  end;
end;

procedure TDatastore.DeleteMonthRelatedData();
var
  strFilename: string;
begin
  if not m_bBuildMonth then Exit;

  if (m_iBuildMonthTableId = -1) or (m_iBuildMonthTableId = tblInvoices) then
  begin
    strFilename := GetRproFilename(tblInvoices, m_iBuildMonthYear, m_iBuildMonth);
    DeleteMonth('RP8Invoices', strFilename, m_iCurrentSubId);
    DeleteMonth('RP8InvoiceItem', strFilename, m_iCurrentSubId);
    DeleteMonth('RP8InvoiceTenders', strFilename, m_iCurrentSubId);
  end;

  if (m_iBuildMonthTableId = -1) or (m_iBuildMonthTableId = tblFrmrVouchers) then
  begin
    strFilename := GetRproFilename(tblFrmrVouchers, m_iBuildMonthYear, m_iBuildMonth);
    DeleteMonth('RP8VouchersFormer', strFilename, m_iCurrentSubId);
    DeleteMonth('RP8VoucherItems', strFilename, m_iCurrentSubId);

    strFilename := GetRproFilename(tblPendVouchers, m_iBuildMonthYear, m_iBuildMonth);
    DatabasePG.ClearTable('RP8VouchersPending', m_iCurrentSubId);
    DeleteMonth('RP8VoucherItems', strFilename, m_iCurrentSubId);

    strFilename := GetRproFilename(tblAsnVouchers, m_iBuildMonthYear, m_iBuildMonth);
    DatabasePG.ClearTable('RP8VouchersASN', m_iCurrentSubId);
    DeleteMonth('RP8VoucherItems', strFilename, m_iCurrentSubId);
  end;

  if (m_iBuildMonthTableId = -1) or (m_iBuildMonthTableId = tblMemos) then
  begin
    strFilename := GetRproFilename(tblMemos, m_iBuildMonthYear, m_iBuildMonth);
    DeleteMonth('RP8Memos', strFilename, m_iCurrentSubId);
    DeleteMonth('RP8MemoItems', strFilename, m_iCurrentSubId);
  end;

  if (m_iBuildMonthTableId = -1) or (m_iBuildMonthTableId = tblSlips) then
  begin
    strFilename := GetRproFilename(tblSlips, m_iBuildMonthYear, m_iBuildMonth);
    DeleteMonth('RP8Slips', strFilename, m_iCurrentSubId);
    DeleteMonth('RP8SlipItems', strFilename, m_iCurrentSubId);
  end;

  if (m_iBuildMonthTableId = -1) or (m_iBuildMonthTableId = tblMovNotes) then
  begin
    strFilename := GetRproFilename(tblMovNotes, m_iBuildMonthYear, m_iBuildMonth);
    DeleteMonth('RP8MovementNotes', strFilename, m_iCurrentSubId);
    DeleteMonth('RP8MovementNoteItems', strFilename, m_iCurrentSubId);
  end;
end;

procedure TDatastore.DeleteMonth(strTablename: string; strRproFilename: string; iSubId: integer);
begin
//  strSQL := 'DELETE FROM rp8datastore.' + ToLower(strTablename);
//  //strSQL := strSQL + ' WHERE subid = :SubId AND filename = ''' + strRproFilename + ''';';
//  strSQL := strSQL + ' WHERE subid = ' + IntToStr(iSubId) + ' AND filename = ' + #39 + strRproFilename + #39 + ';';
//
//  frmDatastore.UniConnection.ExecSQL(strSQL, []);

  with frmDatastore.uniSQLDeleteMonth do
  begin
    SQL[0] := 'DELETE FROM rp8datastore.' + strTablename;
    ParamByName('SubId').AsInteger := iSubId;
    ParamByName(SFilename2).AsString := strRproFilename;

    Execute;
  end;
end;

function TDatastore.SetTable(Table: TUniTable; strTablename: string; strFilename: string): boolean;
begin
  if (Table.Active) and (ToLower(strTablename) = ToLower(Table.TableName)) then
  begin
    if (strFilename = '') and (Pos(strFilename, Table.FilterSQL) > 0) then
    begin
      // Table is already setup and open
      Result := true;
      Exit;
    end;
  end;

  try
    Table.Active := false;
    Table.TableName := strTablename;

    if strFilename <> '' then
    begin
      Table.FilterSQL := 'filename = ''' + strFilename + '''';
    end
    else Table.FilterSQL := '';

    Table.Active := true;
  except on e: exception do
    begin
      LogError('Could not set table: ' + strTablename, e.Message);
      Result := false;
      Exit;
    end;
  end;

  Result := true;
end;

procedure TDatastore.UpdateDeltaQtys(dtStart: TDateTime; dtEnd: TDateTime);
begin
  PrepareAndUpdateDeltaQtys(dtStart, dtEnd);
end;

procedure TDatastore.PrepareAndUpdateDeltaQtys(dtStart: TDateTime; dtEnd: TDateTime);
var
  iStartTime: Int64;
  iEndTime:   Int64;
  fTimeTaken: double;

  bHandleLogging: boolean;
begin
  iStartTime := GetTickCount();

  if frmDatastoreLogger.IsLogging = false then
  begin
    bHandleLogging := true;
    frmDatastoreLogger.StartDeltaLog(0);
  end
  else bHandleLogging := false;


  UpdateLog(SStartingADeltaQtyUpdate + FormatDateTime('hh:mm:ssam/pm', now) + ')');

  if dtStart = 0 then
  begin
     UpdateLog(SForAllOfTime);
  end
  else
  begin
    UpdateLog(SDateRange +  FormatDateTime('dd/mm/yy', dtStart) + STo + FormatDateTime('dd/mm/yy', dtEnd));
  end;
  m_DeltaQtyUpdater.GenerateDeltaQtys(m_Rda2Server, dtStart, dtEnd);

  iEndTime := GetTickCount();
  fTimeTaken := GetSecondsPassed(iStartTime, iEndTime);

  UpdateLog(SFinishedDeltaQtyUpdateTime + TimeTakenAsStr(fTimeTaken));
  UpdateLog('');

  if bHandleLogging then frmDatastoreLogger.EndDeltaLog();
end;

end.
