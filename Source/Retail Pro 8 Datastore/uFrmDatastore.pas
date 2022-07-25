unit uFrmDatastore;

interface

uses
  { Event Logging }
  uDsEventLog,

  { Local }
  PrjConst,

  uFrmSettings,
  DateUtils,
  uIndices,
  uFrmPGDatastoreCopy,
  uDatastoreCommon,
  uFrmSelectRetailPath,
  uFrmDsAdmin,
  uFrmPassword,
  uTableFunctions,
  uFrmDatastoreLogger,
  uFrmRebuildMonth,
  uDbMaintenance,
  uEdition,
  uFrmvIQingUtils,
  uFrmPgConnectDialog,
  uDsDailyQuantityProcessor,
  uDatastoreMainFormUpdater,

  uDsLicense,

  { vIQing Licensing }
  uVIQLicenseCheck,
  uVIQUtils,
  { vIQing Utils }
  uVIQBrowser,

  { VCL Auto-Gen }
  Windows, Messages, SysUtils, Variants, Classes, Graphics, Controls, Forms,
  Dialogs, uDatastore, uCommandLine, uSettings, DB, DBAccess, Uni,
  UniProvider, SQLiteUniProvider, MemDS, PostgreSQLUniProvider, cxGraphics,
  cxControls, cxLookAndFeels, cxLookAndFeelPainters, cxContainer, cxEdit,
  cxTextEdit, cxMemo, dxSkinsCore, dxSkinBlack, dxSkinBlue, dxSkinCaramel,
  dxSkinCoffee, dxSkinDarkRoom, dxSkinDarkSide, dxSkinFoggy, dxSkinGlassOceans,
  dxSkiniMaginary, dxSkinLilian, dxSkinLiquidSky, dxSkinLondonLiquidSky,
  dxSkinMcSkin, dxSkinMoneyTwins, dxSkinOffice2007Black, dxSkinOffice2007Blue,
  dxSkinOffice2007Green, dxSkinOffice2007Pink, dxSkinOffice2007Silver,
  dxSkinOffice2010Black, dxSkinOffice2010Blue, dxSkinOffice2010Silver,
  dxSkinPumpkin, dxSkinSeven, dxSkinSharp, dxSkinSilver, dxSkinSpringTime,
  dxSkinStardust, dxSkinSummer2008, dxSkinsDefaultPainters, dxSkinValentine,
  dxSkinXmas2008Blue, dxSkinsForm, dxSkinsdxStatusBarPainter,
  dxSkinsdxBarPainter, cxClasses, dxBar, dxStatusBar, cxGroupBox, Menus,
  StdCtrls, cxButtons, cxLabel, cxProgressBar, DALoader, UniLoader,
  IdBaseComponent, IdThreadComponent, cxCheckListBox, cxCheckGroup, cxRichEdit,
  cxShellBrowserDialog, dxSkinBlueprint, dxSkinDevExpressDarkStyle,
  dxSkinDevExpressStyle, dxSkinHighContrast, dxSkinSevenClassic,
  dxSkinSharpPlus, dxSkinTheAsphaltWorld, dxSkinVS2010, dxSkinWhiteprint,
  ExtCtrls,  cxImage, cxDBEdit, ABSMain, shellapi, dxSkinOffice2013White, AppEvnts,
  dxSkinMetropolis, dxSkinMetropolisDark, dxSkinOffice2013DarkGray,
  dxSkinOffice2013LightGray, dxSkinVisualStudio2013Blue, dxSkinVisualStudio2013Dark, dxSkinVisualStudio2013Light,
  dxSkinOffice2016Colorful, dxSkinOffice2016Dark, dxSkinscxPCPainter, dxSkinBasic, dxSkinOffice2019Black,
  dxSkinOffice2019Colorful, dxSkinOffice2019DarkGray, dxSkinOffice2019White, dxSkinTheBezier, cxCheckBox,
  cxCustomListBox;

type
  { Enumerations }
  TDsActionType = ( atNormal      = 1,
                    atBuild       = 2,
                    atUpdate      = 3,
                    atBuildMonth  = 4,
                    atDailyQty    = 5 );

  TfrmDatastore = class(TForm)
    UniConnection: TUniConnection;
    SQLiteUniProvider: TSQLiteUniProvider;
    UniSQL1: TUniSQL;
    TableLastUpdate: TUniTable;
    PostgreSQLUniProvider1: TPostgreSQLUniProvider;
    cxMemoLog: TcxMemo;
    dxSkinController: TdxSkinController;
    dxBarManager: TdxBarManager;
    dxBarManagerBar1: TdxBar;
    gbDatastoreMain: TcxGroupBox;
    BarSubItemFile: TdxBarSubItem;
    barButExit: TdxBarButton;
    BarSubItemHelp: TdxBarSubItem;
    barButCommandLine: TdxBarButton;
    cxProgressBar: TcxProgressBar;
    barButSettings: TdxBarButton;
    uniSQLCreateDB: TUniSQL;
    uniSQLCreateUserDsAdmin: TUniSQL;
    uniSQLCreateSchema: TUniSQL;
    uniSQLChangePostgresPW: TUniSQL;
    uniSQLCreateUserReport: TUniSQL;
    uniSQLDBAccess: TUniSQL;
    uniSQLCreateIndices: TUniSQL;
    uniSQLDropIndices: TUniSQL;
    uniSQLCopy: TUniSQL;
    UniTable: TUniTable;
    SubTable1: TUniTable;
    SubTable2: TUniTable;
    SubTable3: TUniTable;
    uniSQLVacuum: TUniSQL;
    barButAdmin: TdxBarButton;
    queryUserList: TUniQuery;
    queryRiqDb: TUniQuery;
    querySchemaExists: TUniQuery;
    barButViewLog: TdxBarButton;
    dxBarSubItem1: TdxBarSubItem;
    barButtonRebuildMonth: TdxBarButton;
    uniSQLDeleteMonth: TUniSQL;
    queryFindIndex: TUniQuery;
    queryCommon: TUniQuery;
    UniQuery: TUniQuery;
    barButDbMaint: TdxBarButton;
    dxbarbuttonHelp: TdxBarButton;
    qPvtLabel: TABSQuery;
    dsPL: TDataSource;
    dbDefaults: TABSDatabase;
    cxGroupBox1: TcxGroupBox;
    gbCommands: TcxGroupBox;
    labelLastUpdate: TcxLabel;
    textLastUpdate: TcxLabel;
    textRproPath: TcxLabel;
    labelRproPath: TcxLabel;
    labelSubName: TcxLabel;
    textSubName: TcxLabel;
    textSubNo: TcxLabel;
    labelSubNo: TcxLabel;
    textDB: TcxLabel;
    labelDB: TcxLabel;
    labelDaysToRefresh: TcxLabel;
    textDaysToRefresh: TcxLabel;
    gbDetails: TcxGroupBox;
    clbAreas: TcxCheckListBox;
    cxMemo1: TcxMemo;
    butUpdateDeltaQty: TcxButton;
    butBuildDeltaQty: TcxButton;
    butUpdate: TcxButton;
    butRebuild: TcxButton;
    dxBarButtonLicensing: TdxBarButton;
    dxBarButtonLiveSupport: TdxBarButton;
    cxdbiPLBrand: TcxDBImage;
    TrayIconDatastore: TTrayIcon;
    PopupMenuTray: TPopupMenu;
    btnRestore: TMenuItem;
    btnExit: TMenuItem;
    ApplicationEvents1: TApplicationEvents;
    TimerDsRun: TTimer;
    btnUpdateDailyQtys: TcxButton;
    labelIniFile: TcxLabel;
    textIniFile: TcxLabel;
    textServerAddress: TcxLabel;
    labelServerAddress: TcxLabel;
    labelServerPort: TcxLabel;
    textServerPort: TcxLabel;
    qCreateReportUser: TUniQuery;
    UniSQLalterReport: TUniSQL;

    procedure FormClose(Sender: TObject; var Action: TCloseAction);
    procedure FormShow(Sender: TObject);
    procedure UniTableAPostError(DataSet: TDataSet; E: EDatabaseError;
      var Action: TDataAction);
    procedure barButExitClick(Sender: TObject);
    procedure butRebuildClick(Sender: TObject);
    procedure butUpdateClick(Sender: TObject);
    procedure FormCreate(Sender: TObject);
    procedure barButSettingsClick(Sender: TObject);
    procedure barButAdminClick(Sender: TObject);
    procedure FormDestroy(Sender: TObject);
    procedure barButViewLogClick(Sender: TObject);
    procedure barButtonRebuildMonthClick(Sender: TObject);
    procedure UniConnectionError(Sender: TObject; E: EDAError;
      var Fail: Boolean);
    procedure barButDbMaintClick(Sender: TObject);
    procedure butBuildDeltaQtyClick(Sender: TObject);
    procedure butUpdateDeltaQtyClick(Sender: TObject);
    procedure dxbarbuttonHelpClick(Sender: TObject);
    procedure dxBarButtonLicensingClick(Sender: TObject);
    procedure dxBarButtonLiveSupportClick(Sender: TObject);
    procedure FormCloseQuery(Sender: TObject; var CanClose: Boolean);
    procedure TrayIconDatastoreDblClick(Sender: TObject);
    procedure btnExitClick(Sender: TObject);
    procedure btnRestoreClick(Sender: TObject);
    procedure ApplicationEvents1Minimize(Sender: TObject);
    procedure btnUpdateDailyQtysClick(Sender: TObject);
    procedure UniTableBeforePost(DataSet: TDataSet);
    procedure UniTableAfterPost(DataSet: TDataSet);
    procedure TableLastUpdateBeforePost(DataSet: TDataSet);
    procedure TableLastUpdatePostError(DataSet: TDataSet; E: EDatabaseError;
      var Action: TDataAction);
    procedure TableLastUpdateUpdateError(DataSet: TDataSet; E: EDatabaseError;
      UpdateKind: TUpdateKind; var UpdateAction: TUpdateAction);
  private
    m_RP8Datastore        : TDatastore;
    m_Settings            : TSettings;

    CommandLine           : TCommandLine;
    m_OutputFile          : TStringList;
    m_bExecuteRebuild     : boolean;

    m_ActionType          : TDsActionType;

    m_bInitialised        : Boolean;

    function ValidateRetailProPath(var strRetailPath: string): boolean;



  public
    { Public declarations }
    function Initialise(): boolean;
    procedure RebuildDatastore();
    procedure UpdateDatastore();
    procedure Shutdown();

    procedure RefreshDetails();

    procedure SetProgressBar(iTotalRecords: integer);
    procedure UpdateProgressBar(iRecordsProcessed: integer);
    procedure ProgressBarMessage(strMessage: string);

    function ConnectDatabase(): boolean;
    function ConnectDatabaseAsPostgres(): boolean;
    function PerformDatabaseClean(): boolean;

    // Properties
    property RP8Datastore: TDatastore read m_RP8Datastore;
    property Settings:     TSettings  read m_Settings;
    property Initialised : Boolean    read m_bInitialised;

    // Database Creation
    function CreateUserDsAdmin(): boolean;
    function CreateUserReportUser(): boolean;

    function CreateRiqDatabase(): boolean;
    function CreateDatastoreSchema(): boolean;

    function GenerateDatabase(): Boolean;

    property LoaderOutputFile: TStringList read m_OutputFile write m_OutputFile;

    procedure RunActionType();

    procedure BeginProcessing();
    procedure EndProcessing();

    // Daily Qtys
    procedure UpdateDailyQtys();
  end;

var
  frmDatastore: TfrmDatastore;
  g_DB: String;

implementation

{$R *.dfm}


procedure TfrmDatastore.ApplicationEvents1Minimize(Sender: TObject);
begin
  Hide();
  WindowState := wsMinimized;
end;

procedure TfrmDatastore.barButAdminClick(Sender: TObject);
var
  frmAdmin: TFrmDsAdmin;
begin
  try
    frmAdmin := TFrmDsAdmin.Create(nil);
    frmAdmin.ShowModal;
  finally
    FreeAndNil(frmAdmin);
  end;
end;

procedure TfrmDatastore.barButDbMaintClick(Sender: TObject);
begin
  MaintainDatabase(m_Settings);
  ShowMessage('Database Maintenance Complete');
end;

procedure TfrmDatastore.barButExitClick(Sender: TObject);
begin
  Shutdown();
end;

procedure TfrmDatastore.barButSettingsClick(Sender: TObject);
var
  frmSettings : TfrmDsSettings;
begin
  try
    frmSettings := TfrmDsSettings.Create(nil);
    frmSettings.ShowModal;
  finally
    FreeAndNil(frmSettings);
  end;
  RefreshDetails();
end;

procedure TfrmDatastore.barButtonRebuildMonthClick(Sender: TObject);
begin
  frmRebuildMonth := TFrmRebuildMonth.Create(nil);

  if frmRebuildMonth.ShowModal = mrYes then
  begin
    BeginProcessing();
    m_RP8Datastore.Run(true, 0, m_Settings, -1, '', false, true, frmRebuildMonth.Area, frmRebuildMonth.Year, frmRebuildMonth.Month);
    EndProcessing();
  end;

  FreeAndNil(frmRebuildMonth);
end;

procedure TfrmDatastore.barButViewLogClick(Sender: TObject);
begin
  frmDatastoreLogger.ShowModal;
end;

procedure TfrmDatastore.btnExitClick(Sender: TObject);
begin
  Application.MainForm.Close;
end;

procedure TfrmDatastore.btnRestoreClick(Sender: TObject);
begin
  Show();
  WindowState := wsNormal;
  Application.BringToFront;
end;

procedure TfrmDatastore.btnUpdateDailyQtysClick(Sender: TObject);
begin
  UpdateDailyQtys();
end;

procedure TfrmDatastore.TableLastUpdateBeforePost(DataSet: TDataSet);
begin
  Self.TableLastUpdate.FieldByName('riqlastedit').AsDateTime := now;
end;

procedure TfrmDatastore.TableLastUpdatePostError(DataSet: TDataSet;
  E: EDatabaseError; var Action: TDataAction);
begin

 // LogDsEvent(True, 'DBAccess','Post Error: '+ E.Message);
 // Action := daRetry;
end;

procedure TfrmDatastore.TableLastUpdateUpdateError(DataSet: TDataSet;
  E: EDatabaseError; UpdateKind: TUpdateKind; var UpdateAction: TUpdateAction);
begin
   showmessage('Update Error: '+ E.Message);
end;

procedure TfrmDatastore.TrayIconDatastoreDblClick(Sender: TObject);
begin
  Application.MainForm.Show();
  WindowState := wsNormal;
  Application.BringToFront;
end;


procedure TfrmDatastore.butBuildDeltaQtyClick(Sender: TObject);
begin
  m_RP8Datastore.UpdateDeltaQtys(0, 0);
end;

procedure TfrmDatastore.butRebuildClick(Sender: TObject);
var
  iMessageResult: integer;
begin
  iMessageResult := MessageDlg(SWarningPerformingARebuildWi,
                                mtWarning, [mbYes, mbNo], 0);

  if iMessageResult = mrNo then Exit;

  TimerDsRun.Enabled := True;
  RebuildDatastore();
  RefreshDetails();
  TimerDsRun.Enabled := False;
end;

procedure TfrmDatastore.butUpdateClick(Sender: TObject);
begin
  TimerDsRun.Enabled := True;
  UpdateDatastore();
  RefreshDetails();
  TimerDsRun.Enabled := False;
end;

procedure TfrmDatastore.butUpdateDeltaQtyClick(Sender: TObject);
begin
  BeginProcessing();
  m_RP8Datastore.UpdateDeltaQtys(date, date);
  EndProcessing();
end;

procedure TfrmDatastore.FormClose(Sender: TObject; var Action: TCloseAction);
begin
  m_RP8Datastore.Shutdown();
  Shutdown();
end;

procedure TfrmDatastore.FormCloseQuery(Sender: TObject; var CanClose: Boolean);
begin
  CanClose := not m_RP8Datastore.IsProcessing;
end;

procedure TfrmDatastore.FormCreate(Sender: TObject);
begin
  frmDatastoreLogger := TFrmDatastoreLogger.Create(nil);
  SetProgressBar(0);
  m_bExecuteRebuild := false;

  if isWin64 then Self.Caption := Self.Caption + ' (64bit)'
             else Self.Caption := Self.Caption + ' (32bit)';
  Self.Caption := Self.Caption + ' Ver: ' + GetVIQVersion(Paramstr(0));
end;

procedure TfrmDatastore.FormDestroy(Sender: TObject);
begin
  Shutdown();
end;

procedure TfrmDatastore.FormShow(Sender: TObject);
begin
  RunActionType();
  RefreshDetails();
end;

function TfrmDatastore.Initialise(): boolean;
var
  strIniFileName: string;
  TempKillDate: TDateTime;

  strRpro8Path: string;

  bSuppressMessages: boolean;
begin
  Result := false;
  m_bInitialised := False;
  bSuppressMessages := false;
  m_ActionType := atNormal;

  if not dbDefaults.Connected then dbDefaults.Open;
  if not qPvtLabel.Active then qPvtLabel.Open;

  // Create Objects
  CommandLine           := TCommandLine.Create;
  m_Settings            := TSettings.Create;

  // Parse the Command Line
  CommandLine.Parse();
  if CommandLine.BuildDatastore then
  begin
    m_ActionType := atBuild;
    bSuppressMessages := true;
  end
  else if CommandLine.UpdateDatastore then
  begin
    m_ActionType := atUpdate;
    bSuppressMessages := true;
  end
  else if CommandLine.RebuildMonth then
  begin
    m_ActionType := atBuildMonth;
    bSuppressMessages := true;
  end
  else if CommandLine.RunDailyQty then
  begin
    m_ActionType := atDailyQty;
    bSuppressMessages := true;
  end;

  if CommandLine.RunDbMaint then
  begin
    MaintainDatabase(m_Settings);
    bSuppressMessages := true;
  end;

  qpvtLabel.Locate('InternalName;PrivateLabelID', vararrayof(['DataStore',0]),[]);

  { Run Licensing }
  if RunLicensing(bSuppressMessages) = false then
  begin
    Result := False;
    Exit;
  end;

  { Continue Operations }
  // Load Settings
  if CommandLine.IniFile = '' then strIniFileName := ChangeFileExt(Application.ExeName,'.ini')
  else strIniFileName := ExtractFilePath(Application.ExeName) + CommandLine.IniFile;

  m_Settings.LoadSettings(strIniFileName);
  g_DB := m_Settings.DB;

  // Update the Form's title bar
  Caption := SRetailPro8DataStore + GetAppVersion() + ' -- ' + ExtractFilePath(ParamStr(0));

  case vIQLicense.VersionID of
     0: m_Settings.Edition := deSingleSub;
     1: m_Settings.Edition := deMultiSub;
  end;

  if m_Settings.Edition = deSingleSub then
  begin
    Caption := Caption + SSingleSubsidiary1;
  end
  else if m_Settings.Edition = deMultiSub then
  begin
    Caption := Caption + SMultiSubsidiary1;
  end;

  if ConnectDatabase() = false then
  begin
    ShowMessage(SCouldNotConnectToDatabase);
    Result := false;
    Exit;
  end;

  UniConnection.Username := 'dsadmin';
  UniConnection.Password := 'FQ2' + '0111' + '114';

  // Start Logging
  frmDatastoreLogger.SetupLogging(cxMemoLog.Lines,
                                  'dsadmin',
                                  'FQ2' + '0111' + '114',
                                  m_Settings.LogDays,
                                  UniConnection.Server,
                                  UniConnection.Port);

  frmDatastoreLogger.RunLogMaintenance();

  // Validate the Retail Pro Path
  strRpro8Path := m_Settings.Rpro8Path;
  if ValidateRetailProPath(strRpro8Path) = false then
  begin
    ShowMessage(SCouldNotFindRetailPro8Shu);
  end
  else
  begin
    m_Settings.Rpro8Path := strRpro8Path;
    m_Settings.WriteSettings;
  end;

  m_RP8Datastore  := TDatastore.Create;
  m_RP8Datastore.Initialise(m_Settings);

  Result := true;
  m_bInitialised := true;
end;

procedure TfrmDatastore.RebuildDatastore();
begin
  BeginProcessing();
  m_RP8Datastore.Run(true, -1, m_Settings, -1, '', false);
  EndProcessing();
end;

procedure TfrmDatastore.UpdateDatastore();
begin
  BeginProcessing();
  m_RP8Datastore.Run(false, -1, m_Settings, -1, '', false);
  EndProcessing();
end;

procedure TfrmDatastore.Shutdown();
begin
  // Free Objects
  FreeAndNil(frmDatastoreLogger);
  FreeAndNil(m_RP8Datastore);
  FreeAndNil(CommandLine);
  FreeAndNil(m_Settings);

  FreeAndNil(vIQLicense);

  // Close Application
  Application.Terminate;
end;

procedure TfrmDatastore.UniConnectionError(Sender: TObject; E: EDAError;
  var Fail: Boolean);
begin
  if UniConnection.Connected then Fail := false // The Uni Connection will not evoke any errors beyond here
  else Fail := true;

  if (UniConnection.Connected) and (Fail = false) then
  begin
    m_RP8Datastore.LogError('', e.Message);
  end;
end;

procedure TfrmDatastore.UniTableAfterPost(DataSet: TDataSet);
begin
  if frmDataStore.UniTable.tablename = 'Rp8Invoices' then showmessage('Invoice Record Posted');
end;

procedure TfrmDatastore.UniTableAPostError(DataSet: TDataSet; E: EDatabaseError;
  var Action: TDataAction);
begin
  ShowMessage('Error: ' + E.Message);
end;

procedure TfrmDatastore.UniTableBeforePost(DataSet: TDataSet);
begin
  if Self.UniTable.tablename = 'Rp8Invoices' then showmessage('About to post Invoice Record');
end;

procedure TfrmDatastore.RefreshDetails();
var
  strIniFileName : String;
begin
  if g_DB = 'SL' then textDB.Caption := 'SQLite'
  else if g_DB = 'PG' then textDB.Caption := 'PostgreSQL';

  if m_Settings.UseRproSubId then
  begin
    textSubNo.Caption := IntToStr(m_RP8Datastore.GetRproSubId());
  end
  else textSubNo.Caption := IntToStr(m_Settings.SubID);
  textSubName.Caption := m_Settings.SubName;
  textRproPath.Caption := m_Settings.Rpro8Path;

  if m_Settings.DaysToUpdate = 0 then
  begin
    textDaysToRefresh.Caption := SAllOfTime;
  end
  else textDaysToRefresh.Caption := IntToStr(m_Settings.DaysToUpdate);

  try
    if (TableLastUpdate.Active) and (TableLastUpdate.Locate('SubId;TableName', VarArrayOf([-1, SDatastore2]), [])) then
    begin
      textLastUpdate.Caption := DateTimeToStr(TableLastUpdate.FieldByName('LastUpdated').AsDateTime);
    end
    else textLastUpdate.Caption := SDatabaseNotBuilt;
  except on e: exception do
    begin
      textLastUpdate.Caption := SDatabaseNotBuilt1;
    end;
  end;

  clbAreas.Items[1].Checked       := m_Settings.IncludePreferences;
  clbAreas.Items[1].Checked       := m_Settings.IncludeInventory;
  clbAreas.Items[2].Checked       := m_Settings.IncludeCustomers;
  clbAreas.Items[3].Checked       := m_Settings.IncludeInvoices;
  clbAreas.Items[4].Checked       := m_Settings.IncludePOs;
  clbAreas.Items[5].Checked       := m_Settings.IncludeSalesOrders;
  clbAreas.Items[6].Checked       := m_Settings.IncludeVouchers;
  clbAreas.Items[7].Checked       := m_Settings.IncludeMemos;
  clbAreas.Items[8].Checked       := m_Settings.IncludeSlips;
  clbAreas.Items[9].Checked       := m_Settings.IncludeMoveNotes;
  clbAreas.Items[10].Checked      := m_Settings.IncludeMoveOrders;
  clbAreas.Items[11].Checked      := m_Settings.IncludeTOs;
  clbAreas.Items[12].Checked      := m_Settings.IncludeSubLocs;

  // New Information - 31/01/2017
  strIniFileName            := m_Settings.IniFile;
  Delete(strIniFileName, 1, Length(ExtractFilePath(ParamStr(0))));

  textIniFile.Caption       := strIniFileName;
  textServerAddress.Caption := m_Settings.ServerAddress;
  textServerPort.Caption    := IntToStr(m_Settings.ServerPort);
end;

procedure TfrmDatastore.SetProgressBar(iTotalRecords: integer);
begin
  cxProgressBar.Position := 0;
  cxProgressBar.Properties.Max := iTotalRecords;
  UpdateProgressBar(0);

  Application.ProcessMessages;
end;

procedure TfrmDatastore.UpdateProgressBar(iRecordsProcessed: integer);
begin
  cxProgressBar.Position := cxProgressBar.Position + iRecordsProcessed;
  cxProgressBar.Properties.Text := SRecordsProcessed + FloatToStr(cxProgressBar.Position) + '/' + FloatToStr(cxProgressBar.Properties.Max);

  Application.ProcessMessages;
end;

procedure TfrmDatastore.ProgressBarMessage(strMessage: string);
begin
  cxProgressBar.Properties.Text := strMessage;
//  frmDatastore.Refresh;
Application.ProcessMessages;
end;

function TfrmDatastore.ConnectDatabase(): boolean;
var
  frmConnectDialog  : TfrmPgConnectDialog;
  bPostgresExists   : Boolean;
  bGenerateDatabase : Boolean;
begin
  // Setup Database connection
  bGenerateDatabase    := false;
  bPostgresExists      := true;
  UniConnection.Server := m_Settings.ServerAddress;
  frmConnectDialog     := nil;

  // Try to Connect
  try
    UniConnection.Connect;
  except on E1: EUniError do
    begin

        if E1.ErrorCode = 0 then // Timed out
        begin
           if m_bInitialised then
           begin
            ShowMessage('Could not connect database to ''' + UniConnection.Server + ''': Connection timed out');
            Result := False;
            Exit;
           end
           else
           begin
             bGenerateDatabase := true;
           end;
        end
        else if E1.ErrorCode = 10061 then    // Connection Refused
        begin
          // Connection Refused
          bPostgresExists := false;
        end
        else if E1.ErrorCode = 28000 then
        begin
          ShowMessage('Postgres server is not configured for multi-user access.');
          bPostgresExists := false;
        end
        else bGenerateDatabase := true;

    end;
  end;

  // If the postgres install fails to connect at all
  if bPostgresExists = false then
  begin
    frmConnectDialog := TfrmPgConnectDialog.Create(nil);
    frmConnectDialog.UpdateDefaultDeatails(m_Settings.ServerAddress,
                                           m_Settings.ServerPort);
  end;

  while bPostgresExists = false do
  begin
    if frmConnectDialog.ShowModal = mrOk then
    begin
      UniConnection.Server := frmConnectDialog.IPAddress;
      UniConnection.Port   := frmConnectDialog.Port;

      try
        UniConnection.Connect;
        bPostgresExists := true;
      except on E1: EUniError do
        begin
          if E1.ErrorCode = 10061 then
          begin
            bPostgresExists := false;
          end
          else if E1.ErrorCode = 28000 then
          begin
            ShowMessage('Postgres server is not configured for multi-user access.');
            bPostgresExists := false;
          end
          else
          begin
            bPostgresExists   := true;
            bGenerateDatabase := true;
          end;
        end;
      end;

      if (bPostgresExists) or (bGenerateDatabase) then
      begin
        // We must update the settings in the program
        m_Settings.ServerAddress     := frmConnectDialog.IpAddress;
        m_Settings.ServerPort        := frmConnectDialog.Port;

        m_Settings.WriteSettings();
      end;
    end
    else
    begin
      bGenerateDatabase := false;
      bPostgresExists   := false;
      Break;
    end;
  end;

  FreeAndNil(frmConnectDialog);

  // If the postgres install exists but the database needs to be updated
  if bGenerateDatabase then
  begin
    if GenerateDatabase() = false then
    begin
      Result := false;
      Exit;
    end;
  end;
  uniConnection.OnError := UniConnectionError;
  Result := UniConnection.Connected;
end;

function TfrmDatastore.GenerateDatabase(): Boolean;
begin
  if ConnectDatabaseAsPostgres() = false then
  begin
    ShowMessage(SCouldNotConnectToTheDatabas);
    Result := false;
    Exit;
  end;

  if PerformDatabaseClean() = false then
  begin
    Result := false;
    Exit;
  end;

  if CreateUserDsAdmin() = false then
  begin
    ShowMessage('Could not create user DsAdmin.');
    Result := false;
    Exit;
  end;

  try
    UniConnection.Disconnect;
    UniConnection.Username := 'dsadmin';
    UniConnection.Password := 'FQ2'+'0111'+'114';
    UniConnection.Connect;
  except on E2: exception do
    begin
      ShowMessage('Unable to log in as dsadmin');
      Result := false;
      Exit;
    end;
  end;

  try
    uniSQLChangePostgresPW.Execute;
  except on E3: exception do
    begin
      ShowMessage('Unable to change Postgres password.');
      Result := false;
      Exit;
    end;
  end;

  if CreateUserReportUser() = false then
  begin
    ShowMessage('Could not create user ReportUser.');
    Result := false;
    Exit;
  end;


  if CreateRiqDatabase() = false then
  begin
    ShowMessage('Could not create RIQ Database.');
    Result := false;
    Exit;
  end;

  try
    UniConnection.Disconnect;
    UniConnection.Database := 'RIQ';
    UniConnection.Connect;
  except on E4: exception do
    begin
      ShowMessage('Could not connect to the newly created RIQ Database');
      Result := false;
      Exit;
    end;
  end;

  try
    UniConnection.Disconnect;
    UniConnection.Username := 'dsadmin';
    UniConnection.Password := 'FQ20111114';
    UniConnection.Connect;
  except on E5: exception do
    begin
      ShowMessage('Unable to log in as dsadmin');
      Result := false;
      Exit;
    end;
  end;

  try
    uniSQLDBAccess.SQL.Clear;
    uniSQLDBAccess.SQL.Add('GRANT CONNECT, TEMPORARY ON DATABASE "RIQ" TO public;');
    uniSQLDBAccess.Execute;

    uniSQLDBAccess.SQL.Clear;
    uniSQLDBAccess.SQL.Add('GRANT CONNECT, TEMPORARY ON DATABASE "RIQ" TO reportuser;');
    uniSQLDBAccess.Execute;

    uniSQLDBAccess.SQL.Clear;
    uniSQLDBAccess.SQL.Add('GRANT ALL ON DATABASE "RIQ" TO dsadmin;');
    uniSQLDBAccess.Execute;

    uniSQLDBAccess.SQL.Clear;
    uniSQLDBAccess.SQL.Add('ALTER DEFAULT PRIVILEGES');
    uniSQLDBAccess.SQL.Add('    GRANT SELECT ON TABLES');
    uniSQLDBAccess.SQL.Add('    TO public;');
    uniSQLDBAccess.Execute;

    uniSQLDBAccess.SQL.Clear;
    uniSQLDBAccess.SQL.Add('ALTER DEFAULT PRIVILEGES');
    uniSQLDBAccess.SQL.Add('    GRANT INSERT, SELECT, UPDATE, DELETE, TRUNCATE, REFERENCES, TRIGGER ON TABLES');
    uniSQLDBAccess.SQL.Add('    TO dsadmin;');
    uniSQLDBAccess.Execute;
  except on E6: exception do
    begin
      ShowMessage('Could not change database access rights.');
      Result := false;
      Exit;
    end;
  end;

  try
    CreateDatastoreSchema();

    uniSQLDBAccess.SQL.Clear;
    uniSQLDBAccess.SQL.Add('GRANT USAGE ON SCHEMA rp8datastore TO reportuser;');
    uniSQLDBAccess.Execute;

    //uniSQLDBAccess.SQL.Clear;
    //uniSQLDBAccess.SQL.Add('ALTER ROLE fq SET search_path=rp8datastore;');
    //uniSQLDBAccess.Execute;

    uniSQLDBAccess.SQL.Clear;
    uniSQLDBAccess.SQL.Add('ALTER ROLE reportuser SET search_path=rp8datastore;');
    uniSQLDBAccess.Execute;

    uniSQLDBAccess.SQL.Clear;
    uniSQLDBAccess.SQL.Add('ALTER DEFAULT PRIVILEGES IN SCHEMA rp8datastore');
    uniSQLDBAccess.SQL.Add('  GRANT SELECT ON TABLES');
    uniSQLDBAccess.SQL.Add('  TO public;');
    uniSQLDBAccess.Execute;

    uniSQLDBAccess.SQL.Clear;
    uniSQLDBAccess.SQL.Add('ALTER DEFAULT PRIVILEGES IN SCHEMA rp8datastore');
    uniSQLDBAccess.SQL.Add('  GRANT SELECT ON TABLES');
    uniSQLDBAccess.SQL.Add('  TO reportuser;');
    uniSQLDBAccess.Execute;

  except on E7: exception do
    begin
      ShowMessage('Could not create rp8datastore schema.');
      Result := false;
      Exit;
    end;
  end;

  try
    UniConnection.Disconnect;
    UniConnection.SpecificOptions.Values['PostgreSQL.Schema'] := 'rp8datastore';
    UniConnection.Connect;
  except on E8: exception do
    begin
      ShowMessage('Could not set the rp8datastore schema.');
      Result := false;
      Exit;
    end;
  end;
end;

function TfrmDatastore.ValidateRetailProPath(var strRetailPath: string): boolean;
begin
  strRetailPath := IncludeTrailingPathDelimiter(strRetailPath);

  if FileExists(strRetailPath + 'Rpro8.exe') then
  begin
    Result := true;
  end
  else
  begin
    frmSelectRetailPath := TFrmSelectRetailPath.Create(nil);

    frmSelectRetailPath.shellCBRpro8Path.AbsolutePath := strRetailPath;
    if frmSelectRetailPath.ShowModal = mrOk then
    begin
      strRetailPath := frmSelectRetailPath.shellCBRpro8Path.AbsolutePath;
      Result := true;
    end
    else Result := false;

    FreeAndNil(frmSelectRetailPath);
  end;
end;

function TfrmDatastore.ConnectDatabaseAsPostgres(): boolean;
begin
  UniConnection.Disconnect;
    // First try the simple password
  if UniConnection.Connected = false then
  begin
    try
      UniConnection.Database := 'postgres';
      UniConnection.Username := 'postgres';
      UniConnection.Password := 'postgres';
      UniConnection.SpecificOptions.Values['PostgreSQL.Schema'] := '';
      UniConnection.Connect;
    except on E: exception do
      begin
        // Nothing
      end;
    end;
  end;

  // Now try the slightly more secure password
  if UniConnection.Connected = false then
  begin
    try
      UniConnection.Database := 'postgres';
      UniConnection.Username := 'postgres';
      UniConnection.Password := 'p0stg3es';
      UniConnection.SpecificOptions.Values['PostgreSQL.Schema'] := '';
      UniConnection.Connect;
    except on E: exception do
      begin
        // Nothing
      end;
    end;
  end;
  // Now try the original base password
  if UniConnection.Connected = false then
  begin
    try
      UniConnection.Database := 'postgres';
      UniConnection.Username := 'postgres';
      UniConnection.Password := 'u[N=6w;N~0"AB=nj$2n$s-[M~/-EWL_>0+~sxVek#G<]=cjO=6}kTjR>F?@-%';
      UniConnection.SpecificOptions.Values['PostgreSQL.Schema'] := '';
      UniConnection.Connect;
    except on E: exception do
      begin
        // Nothing
      end;
    end;
  end;


  if UniConnection.Connected = false then
    ShowMessage('Could not connect to the postgres database - password has been changed.');

//  // If we are STILL not connected, ask the user
//  if UniConnection.Connected = false then
//  begin
//    frmPassword := TFrmPassword.Create(nil);
//    ShowMessage('Could not connect to the postgres database. Please enter the postgres password.');
//
//    if frmPassword.ShowModal = mrOk then
//    begin
//      try
//        UniConnection.Database := 'postgres';
//        UniConnection.Username := 'postgres';
//        UniConnection.Password := frmPassword.Password;
//        UniConnection.SpecificOptions.Values['PostgreSQL.Schema'] := '';
//        UniConnection.Connect;
//      except on E: exception do
//        begin
//          // Nothing
//        end;
//      end;
//    end;
//
//    FreeAndNil(frmPassword);
//  end;

  Result := UniConnection.Connected;
end;

function TfrmDatastore.PerformDatabaseClean(): boolean;
var
  strSQL: string;
begin
  Result := true;
  try
    // Drop all tables
    //DropAllTables();

    // Drop the schema
    strSQL := 'DROP SCHEMA IF EXISTS rp8datastore CASCADE;';
    UniConnection.ExecSQL(strSQL, []);

    // Drop the ds admin user
    //strSQL := 'DROP USER IF EXISTS dsadmin;';
    //UniConnection.ExecSQL(strSQL, []);

  except on e: exception do
    begin
      Result := false;
      ShowMessage('Unable to clean database. Error: ' + e.Message);
    end;
  end;
end;

function TfrmDatastore.CreateUserDsAdmin(): boolean;
begin
  // Figure out if the user exists
  queryUserList.Close;
  queryUserList.ParamByName('user').AsString := 'dsadmin';
  queryUserList.Execute;

  if queryUserList.RecordCount > 0 then
  begin
    Result := true;
    Exit;
  end;

  try
    uniSQLCreateUserDsAdmin.Execute;
  except on E: exception do
    begin
      Result := false;
    end;
  end;

  Result := true;
end;

function TfrmDatastore.CreateUserReportUser(): boolean;
begin
  // Figure out if the user exists
  queryUserList.Close;
  queryUserList.ParamByName('user').AsString := 'reportuser';
  queryUserList.Execute;

  if queryUserList.RecordCount > 0 then
  begin
    queryUserList.Close;
    Result := true;
    Exit;
  end;

  queryUserList.Close;

  if vIQLicense.VersionID < 2 then
  begin
    uniSQLCreateUserReport.SQL[1] := '  ENCRYPTED PASSWORD ''md5435640e593ba6d60afc93f6509061802''';
  end
  else
  begin
    uniSQLCreateUserReport.SQL[1] := '  ENCRYPTED PASSWORD ''md5583b7f34fbf3891acd49d6c88e310fd7''';
  end;


  try
    uniSQLCreateUserReport.Execute;
  except on E: exception do
    begin
      Result := false;
      Exit;
    end;
  end;

  Result := true;
end;

procedure TfrmDatastore.dxBarButtonLiveSupportClick(Sender: TObject);
begin
  //access web-based Live Support
  ShellExecute(Handle,
              'open',
              PChar('http://support.retailiq.co.nz/?techniciangroup=<osr>'),
              '',
              '',
              SW_SHOWNORMAL);
end;

procedure TfrmDatastore.dxbarbuttonHelpClick(Sender: TObject);
var
  frmVIQBrowser: TfrmVIQBrowser;
begin
  // Access web-based help
  frmVIQBrowser := TfrmVIQBrowser.Create(nil);
  URLHome := 'www.flexquery.com/help';
  frmVIQBrowser.ShowModal;
  FreeAndNil(frmVIQBrowser);
end;

procedure TfrmDatastore.dxBarButtonLicensingClick(Sender: TObject);
begin
  // ViewLicensing
  vIQLicense.LicenseCheck(False);
end;

function TfrmDatastore.CreateRiqDatabase(): boolean;
begin
  // Figure out if the database exists
  queryRiqDb.Close;
  queryRiqDb.Execute;

  if queryRiqDb.RecordCount > 0 then
  begin
    queryRiqDb.Close;
    Result := true;
    Exit;
  end;

  queryRiqDb.Close;

  try
    uniSQLCreateDB.Execute;
  except on E: exception do
    begin
      // This most likely failed because the RIQ Database already exists
      Result := true;
      Exit;
    end;
  end;

  queryRiqDb.Close;
  queryRiqDb.Execute;

  if queryRiqDb.RecordCount > 0 then
  begin
    queryRiqDb.Close;
    Result := true;
  end
  else
  begin
    queryRiqDb.Close;
    Result := false;
  end;
end;

function TfrmDatastore.CreateDatastoreSchema(): boolean;
begin
  querySchemaExists.Close;
  querySchemaExists.Execute;

  if querySchemaExists.RecordCount > 0 then
  begin
    Result := true;
    Exit;
  end
  else
  begin
    uniSQLCreateSchema.Execute;
  end;

  querySchemaExists.Close;
end;

procedure TfrmDatastore.RunActionType();
begin
  if m_ActionType = atBuild then
  begin
    m_RP8Datastore.SuppressErrors := true;
    RebuildDatastore();
    Application.Terminate;
  end
  else if m_ActionType = atUpdate then
  begin
    m_RP8Datastore.SuppressErrors := true;
    m_RP8Datastore.Run(false, CommandLine.DaysToUpdate, m_Settings, -1, '', true);
    Application.Terminate;
  end
  else if m_ActionType = atBuildMonth then
  begin
    m_RP8Datastore.SuppressErrors := true;
    m_RP8Datastore.Run(true, -1, m_Settings, -1, '', true,
                       true,
                       CommandLine.RebuildMonthArea,
                       CommandLine.RebuildMonthYear, CommandLine.RebuildMonthNo);
    Application.Terminate;
  end
  else if m_ActionType = atDailyQty then
  begin
    UpdateDailyQtys();
    Application.Terminate;
  end;
end;

procedure TfrmDatastore.BeginProcessing();
begin
  butUpdateDeltaQty.Enabled   := false;
  butBuildDeltaQty.Enabled    := false;
  butUpdate.Enabled           := false;
  butRebuild.Enabled          := false;
  btnUpdateDailyQtys.Enabled  := false;

  barButExit.Enabled             := false;
  barButCommandLine.Enabled      := false;
  barButSettings.Enabled         := false;
  barButAdmin.Enabled            := false;
  barButViewLog.Enabled          := false;
  barButtonRebuildMonth.Enabled  := false;
  barButDbMaint.Enabled          := false;
  dxBarSubItem1.Enabled          := false;
  dxBarButtonLicensing.Enabled   := false;
  dxBarButtonHelp.Enabled        := false;
  dxBarButtonLiveSupport.Enabled := false;
end;

procedure TfrmDatastore.EndProcessing();
begin
  butUpdateDeltaQty.Enabled   := true;
  butBuildDeltaQty.Enabled    := true;
  butUpdate.Enabled           := true;
  butRebuild.Enabled          := true;
  btnUpdateDailyQtys.Enabled  := true;

  barButExit.Enabled             := true;
  barButCommandLine.Enabled      := true;
  barButSettings.Enabled         := true;
  barButAdmin.Enabled            := true;
  barButViewLog.Enabled          := true;
  barButtonRebuildMonth.Enabled  := true;
  barButDbMaint.Enabled          := true;
  dxBarSubItem1.Enabled          := true;
  dxBarButtonLicensing.Enabled   := true;
  dxBarButtonHelp.Enabled        := true;
  dxBarButtonLiveSupport.Enabled := true;
end;

procedure TfrmDatastore.UpdateDailyQtys();
var
  dsMainFormUpdater   : TDatastoreMainFormUpdater;
  dsDailyQtyProcessor : TDsDailyQuantityProcessor;
begin
  BeginProcessing();

  dsMainFormUpdater   := TDatastoreMainFormUpdater.Create(cxProgressBar);
  dsDailyQtyProcessor := TDsDailyQuantityProcessor.Create(dsMainFormUpdater);

  if dsDailyQtyProcessor.Initialise(UniConnection,
                                    Settings.Rpro8Path, Settings.WS,
                                    Settings.InvnDailyQtyAutoPrune, Settings.InvnDailyQtyPruneDays) then
  begin
    dsDailyQtyProcessor.Update(Settings.SubID);
  end;

  FreeAndNil(dsDailyQtyProcessor);
  FreeAndNil(dsMainFormUpdater);

  EndProcessing();
end;

initialization
  StartupEventLogging('Retail Pro 8 Datastore');
  LogDsEventAppStart(Now());

finalization
  LogDsEventAppClose(Now());
  ShutdownEventLogging();


end.

