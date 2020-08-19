unit uFrmDatastoreLogger;

interface

uses
  { Event Logging }
  uDsEventLog,

  uTable,
  uDatabaseHandler,
  uDatabasePG,
  uRiqLogger,
  uSettings,
  uTableFunctions,
  uTableBuilder,

  Windows, Messages, SysUtils, Variants, Classes, Graphics, Controls, Forms,
  Dialogs, DB, MemDS, DBAccess, Uni, DateUtils, cxGraphics, cxControls,
  cxLookAndFeels, cxLookAndFeelPainters, cxStyles, dxSkinsCore, dxSkinBlack,
  dxSkinBlue, dxSkinCaramel, dxSkinCoffee, dxSkinDarkRoom, dxSkinDarkSide,
  dxSkinFoggy, dxSkinGlassOceans, dxSkiniMaginary, dxSkinLilian,
  dxSkinLiquidSky, dxSkinLondonLiquidSky, dxSkinMcSkin, dxSkinMoneyTwins,
  dxSkinOffice2007Black, dxSkinOffice2007Blue, dxSkinOffice2007Green,
  dxSkinOffice2007Pink, dxSkinOffice2007Silver, dxSkinOffice2010Black,
  dxSkinOffice2010Blue, dxSkinOffice2010Silver, dxSkinPumpkin, dxSkinSeven,
  dxSkinSharp, dxSkinSilver, dxSkinSpringTime, dxSkinStardust, dxSkinSummer2008,
  dxSkinsDefaultPainters, dxSkinValentine, dxSkinXmas2008Blue,
  dxSkinscxPCPainter, cxCustomData, cxFilter, cxData, cxDataStorage, cxEdit,
  cxDBData, cxContainer, cxTextEdit, cxMemo, cxGroupBox, cxGridLevel, cxClasses,
  cxGridCustomView, cxGridCustomTableView, cxGridTableView, cxGridDBTableView,
  cxGrid, cxRichEdit, cxDropDownEdit, dxSkinBlueprint,
  dxSkinDevExpressDarkStyle, dxSkinDevExpressStyle, dxSkinHighContrast,
  dxSkinSevenClassic, dxSkinSharpPlus, dxSkinTheAsphaltWorld, dxSkinVS2010,
  dxSkinWhiteprint, Menus, ComCtrls, dxCore, cxLabel, cxMaskEdit, cxCalendar,
  StdCtrls, cxButtons, UniProvider, PostgreSQLUniProvider, cxNavigator,
  cxDateUtils, PrjConst, dxSkinOffice2013White, dxSkinMetropolis, dxSkinMetropolisDark, dxSkinOffice2013DarkGray,
  dxSkinOffice2013LightGray, dxSkinVisualStudio2013Blue, dxSkinVisualStudio2013Dark, dxSkinVisualStudio2013Light,
  dxSkinBasic, dxSkinOffice2019Black, dxSkinOffice2019Colorful, dxSkinOffice2019DarkGray, dxSkinOffice2019White,
  dxSkinTheBezier, dxDateRanges, dxScrollbarAnnotations;

type
  TDsLogType = (dsltError, dsltRebuild, dsltUpdate, dsltDailyQty);

  TfrmDatastoreLogger = class(TForm)
    TableLog: TUniTable;
    SQLTruncateLog: TUniSQL;
    cxGrid1DBTableView1: TcxGridDBTableView;
    cxGrid1Level1: TcxGridLevel;
    cxGrid1: TcxGrid;
    gbMemo: TcxGroupBox;
    memoLog: TcxMemo;
    dsLog: TUniDataSource;
    cxGrid1DBTableView1subid: TcxGridDBColumn;
    cxGrid1DBTableView1event: TcxGridDBColumn;
    cxGrid1DBTableView1logtime: TcxGridDBColumn;
    cxGrid1DBTableView1log: TcxGridDBColumn;
    cxGroupBox1: TcxGroupBox;
    btnDump: TcxButton;
    dateStart: TcxDateEdit;
    dateEnd: TcxDateEdit;
    cxLabel1: TcxLabel;
    cxLabel2: TcxLabel;
    UniConnectionLog: TUniConnection;
    PostgreSQLUniProvider1: TPostgreSQLUniProvider;
    procedure cxGrid1DBTableView1FocusedRecordChanged(
      Sender: TcxCustomGridTableView; APrevFocusedRecord,
      AFocusedRecord: TcxCustomGridRecord;
      ANewItemRecordFocusingChanged: Boolean);
    procedure FormCreate(Sender: TObject);
    procedure btnDumpClick(Sender: TObject);
    procedure FormClose(Sender: TObject; var Action: TCloseAction);
  private
    { Private declarations }
    m_DatastoreLog: TRiqLogger;
    m_bLogging: boolean;
    m_iSubId: integer;

    m_LogType : TDsLogType;

    m_iDaysToKeepLog: integer;


    procedure TruncateLog();

    function GetLogTypeName(LogType: TDsLogType): string;

  public
    { Public declarations }
    property IsLogging: boolean read m_bLogging;

    function CreateLogTable(Database: TDatabasePG): boolean;
    procedure OpenLog();

    procedure SetupLogging(Memo           : TStrings;
                           strUserName    : string;
                           strPGPass      : string;
                           iDaysToKeepLog : integer;
                           strServer      : string;
                           iPort          : Integer);

    procedure StartLogging(iSubId: integer; bRebuild: boolean; Settings: TSettings); Overload;
    procedure StartLogging(iSubId: Integer; LogType: TDsLogType); Overload;
    procedure StartDeltaLog(iSubId: integer);
    procedure EndLogging();
    procedure EndDeltaLog();

    procedure LogEvent(strEventType: string; strLogMessage: string);
    procedure LogError(strDetails: string; strError: string);

    procedure UpdateLog(strMessage: String);

    procedure RunLogMaintenance();

    procedure ExportLogToText();
  end;

var
  frmDatastoreLogger: TfrmDatastoreLogger;

implementation

{$R *.dfm}

uses uDatastore;

procedure TfrmDatastoreLogger.btnDumpClick(Sender: TObject);
begin
  try
    ExportLogToText();
  except on e: exception do
    begin
      ShowMessage('Could not export log due to error: ' + e.Message);
    end;
  end;
end;

function TfrmDatastoreLogger.CreateLogTable(Database: TDatabasePG): boolean;
var
  strTableName: string;
  LogTable: TTableOutline;
begin
  strTableName := 'DatastoreLog';

  if TableExists(strTableName) then Exit;

  LogTable := TTableOutline.Create();

  PopulateTableLog(LogTable);

  Database.CreateTable(LogTable);
  OpenLog();

  FreeAndNil(LogTable);
end;

procedure TfrmDatastoreLogger.OpenLog();
begin
  if (UniConnectionLog.Connected = false) or
     (TableExists('DatastoreLog') = false) or
     (TableLog.Active = true) then
  begin
    Exit;
  end;

  TableLog.TableName := 'DatastoreLog';
  TableLog.Active := true;
  TableLog.Open;
end;

procedure TfrmDatastoreLogger.SetupLogging(Memo           : TStrings;
                                           strUserName    : string;
                                           strPGPass      : string;
                                           iDaysToKeepLog : integer;
                                           strServer      : string;
                                           iPort          : Integer);
begin
  m_DatastoreLog := TRiqLogger.Create;
  m_DatastoreLog.Memo := Memo; //frmDatastore.cxMemoLog.Lines;

  m_iDaysToKeepLog := iDaysToKeepLog;

  // Open the Postgres Database
  UniConnectionLog.UserName := strUserName;
  UniConnectionLog.Password := strPGPass;
  UniConnectionLog.Server   := strServer;
  UniConnectionLog.Port     := iPort;

  try
    UniConnectionLog.Connect;
  except on e: exception do
    begin
      ShowMessage('Could not connect to Log: ' + e.Message);
    end;
  end;

  OpenLog();
end;

procedure TfrmDatastoreLogger.StartLogging(iSubId: integer; bRebuild: boolean; Settings: TSettings);
var
  strEvent: string;
  strMessage: string;
begin
  if TableLog.Active = false then Exit;

  m_DatastoreLog.Clear;
  m_bLogging := true;
  m_iSubId := iSubId;

  if bRebuild then m_LogType := dsltRebuild
  else m_LogType := dsltUpdate;

  // ~~~~~~~~~ Create Log Message ~~~~~~~~//
  if bRebuild then
  begin
    strMessage := '';
  end
  else
  begin
    strMessage := SDaysToUpdate2;

    if Settings.DaysToUpdate = 0 then
    begin
      strMessage := strMessage + SAllOfTime1;
    end
    else strMessage := strMessage + IntToStr(Settings.DaysToUpdate) + '" ';
  end;

  strMessage := strMessage + '"Rpro8Path: ' + Settings.Rpro8Path + '"';

  strMessage := strMessage + ' "Inventory: ' + BoolToStr(Settings.IncludeInventory, true)   + '"';
  strMessage := strMessage + ' "Customers: ' + BoolToStr(Settings.IncludeCustomers, true)   + '"';
  strMessage := strMessage + ' "Invoices: '  + BoolToStr(Settings.IncludeInvoices, true)    + '"';
  strMessage := strMessage + ' "POs: '       + BoolToStr(Settings.IncludePOs, true)         + '"';
  strMessage := strMessage + ' "SOs: '       + BoolToStr(Settings.IncludeSalesOrders, true) + '"';
  strMessage := strMessage + ' "Vouchers: '  + BoolToStr(Settings.IncludeVouchers, true)    + '"';
  strMessage := strMessage + ' "Memos: '     + BoolToStr(Settings.IncludeMemos, true)       + '"';
  strMessage := strMessage + ' "Slips: '     + BoolToStr(Settings.IncludeSlips, true)       + '"';
  strMessage := strMessage + ' "MoveNotes: ' + BoolToStr(Settings.IncludeMoveNotes, true)   + '"';
  strMessage := strMessage + ' "MOs: '       + BoolToStr(Settings.IncludeMoveOrders, true)  + '"';
  strMessage := strMessage + ' "TOs: '       + BoolToStr(Settings.IncludeTOs, true)         + '"';
  strMessage := strMessage + ' "SubLocs: '   + BoolToStr(Settings.IncludeSubLocs, true)     + '"';
  // ~~~~~~~~~ Stop Log Message ~~~~~~~~//

  if bRebuild then strEvent := SStartRebuild
  else strEvent := SStartUpdate;

  LogEvent(strEvent, strMessage);
end;

procedure TfrmDatastoreLogger.StartLogging(iSubId: Integer; LogType: TDsLogType);
var
  strEvent: string;
  strMessage: string;
begin
  if TableLog.Active = false then Exit;

  m_DatastoreLog.Clear;
  m_bLogging := true;
  m_iSubId := iSubId;
  m_LogType := LogType;

  strEvent := GetLogTypeName(m_LogType);

  LogEvent(strEvent, strMessage);
end;

procedure TfrmDatastoreLogger.cxGrid1DBTableView1FocusedRecordChanged(Sender: TcxCustomGridTableView;
                                                                      APrevFocusedRecord,
                                                                      AFocusedRecord: TcxCustomGridRecord;
                                                                      ANewItemRecordFocusingChanged: Boolean);
begin
  memoLog.Clear;
  memoLog.Lines.Text := TableLog.FieldByName('log').AsString;
end;

procedure TfrmDatastoreLogger.EndLogging();
var
  strEvent: string;
begin
  if TableLog.Active = false then Exit;

  m_bLogging := false;


  strEvent := GetLogTypeName(m_LogType);

  LogEvent('End ' + strEvent,
           SProcessLog + #13 + m_DatastoreLog.Text);
end;

procedure TfrmDatastoreLogger.FormClose(Sender: TObject;
                                        var Action: TCloseAction);
begin
  if TableLog.State = dsEdit then
  begin
    TableLog.FieldByName('riqlastedit').AsDateTime := now;

    try
      TableLog.Post;
    except on e: exception do
      begin
        TableLog.Cancel;
        LogDsEvent(true, 'Datastore Logger', 'Failed to post to log table: ' + e.Message);
      end;
    end;
  end;
end;

procedure TfrmDatastoreLogger.FormCreate(Sender: TObject);
begin
  dateStart.Date := date;
  dateEnd.Date   := date;
end;

procedure TfrmDatastoreLogger.LogEvent(strEventType: string; strLogMessage: string);
begin
  if TableLog.Active = false then Exit;

  try
    TableLog.Append;
      TableLog.FieldByName('SubId').AsInteger := m_iSubId;
      TableLog.FieldByName('Event').AsString := strEventType;
      TableLog.FieldByName('LogTime').AsDateTime := Now;
      TableLog.FieldByName('Log').AsString := strLogMessage;
      TableLog.FieldByName('riqlastedit').AsDateTime := now;
    TableLog.Post;
  except on e: exception do
    begin
      ShowMessage('Unable to log event: ''' + strEventType + ''' message: ''' + strLogMessage + ''' due to error: ''' + e.Message + '''');
      TableLog.Cancel;
    end;
  end;
end;

procedure TfrmDatastoreLogger.LogError(strDetails: string; strError: string);
var
  strLog: string;
begin
  strLog := 'Error in ';

  strLog := strLog + GetLogTypeName(m_LogType);

  strLog := strLog + ': "' + strDetails + '" Error Message: "' + strError + '"';

  LogEvent('Error', strLog);
  UpdateLog(strLog);
end;


procedure TfrmDatastoreLogger.UpdateLog(strMessage: string);
begin
  if TableLog.Active = false then Exit;

  if m_bLogging then m_DatastoreLog.Log(strMessage);
end;

procedure TfrmDatastoreLogger.TruncateLog();
begin
  if TableLog.Active = false then Exit;

  SQLTruncateLog.ParamByName('DateCutoff').AsDateTime := IncDay(date, -(m_iDaysToKeepLog));
  
  try
    SQLTruncateLog.Execute;
  except on E: exception do
    begin
      // Nothing
    end;
  end;
end;

procedure TfrmDatastoreLogger.RunLogMaintenance();
begin
  TruncateLog();
end;

procedure TfrmDatastoreLogger.StartDeltaLog(iSubId: integer);
begin
  if TableLog.Active = false then Exit;

  m_DatastoreLog.Clear;
  m_bLogging := true;
  m_iSubId := iSubId;

end;

procedure TfrmDatastoreLogger.EndDeltaLog();
begin
  if TableLog.Active = false then Exit;

  m_bLogging := false;
end;

procedure TfrmDatastoreLogger.ExportLogToText();
var
  LogExport: TStringList;

  LogDate: TDateTime;
  LogDateStart: TDateTime;
  LogDateEnd: TDateTime;

  iSubId: integer;
  strEvent: string;
  strLog: string;

  strLogLine: string;

  strLogFile: string;

begin
  if CompareDate(dateStart.Date, dateEnd.Date) > 0 then
  begin
    ShowMessage(SStartDateIsLessThanEndDate);
    Exit;
  end;

  LogExport := TStringList.Create();

  LogDateStart := EncodeDateTime(YearOf(dateStart.Date), MonthOf(dateStart.Date), DayOf(dateStart.Date),
                                 0, 0, 0, 0);
  LogDateEnd   := EncodeDateTime(YearOf(dateEnd.Date),   MonthOf(dateEnd.Date),   DayOf(dateEnd.Date),
                                 23, 59, 59, 999);;

  cxGrid1.BeginUpdate();

  TableLog.First;
  while not TableLog.Eof do
  begin
    LogDate := TableLog.FieldByName('logtime').AsDateTime;
    if (CompareDate(LogDate, LogDateStart) >= 0) and
       (CompareDate(LogDate, LogDateEnd)   <= 0) then
    begin
      iSubId := TableLog.FieldByName('subid').AsInteger;
      strEvent := TableLog.FieldByName('event').AsString;
      strLog := TableLog.FieldByName('log').AsString;

      strLogLine := FormatDateTime('YYYY-MM-DD HH:MM:SS', LogDate) + ', ' +
                    IntToStr(iSubId) + ', ' +
                    strEvent + ', ' +
                    strLog;

      LogExport.Add(strLogLine);
    end;

    TableLog.Next;
  end;

  cxGrid1.EndUpdate();

  strLogFile := IncludeTrailingPathDelimiter(ExtractFilePath(ParamStr(0))) + 'DSLog.txt';
  LogExport.SaveToFile(strLogFile);
  FreeAndNil(LogExport);

  ShowMessage(SSavingLogToTextCompleteSav + strLogFile);
end;

function TfrmDatastoreLogger.GetLogTypeName(LogType: TDsLogType): string;
begin
  case m_LogType of
    dsltError     : Result := 'Error';
    dsltRebuild   : Result := 'Rebuild';
    dsltUpdate    : Result := 'Update';
    dsltDailyQty  : Result := 'InvnDailyQty';
    else Result := '';
  end;
end;

end.
