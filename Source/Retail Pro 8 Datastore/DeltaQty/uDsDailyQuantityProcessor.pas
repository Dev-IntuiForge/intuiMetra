unit uDsDailyQuantityProcessor;

interface

uses
  { Event Logging }
  uDsEventLog,

  { Local }
  uDmDeltaQty,
  uFrmDatastoreLogger,
  PrjConst,
  uDatastoreCommon,
  uRproHelper,
  uDatastoreMainFormUpdater,

  { RDA }
  RDA2_TLB,

  { UniDac }
  Uni,

  { VCL }
  DateUtils,
  Dialogs,
  SysUtils,
  Variants,
  Windows;

type
  TDsDailyQuantityProcessor = class
  { Private Variables }
  private
    m_MainFormUpdater : TDatastoreMainFormUpdater;

    m_dmDeltaQty      : TDmDeltaQty;
    m_Rda2Server      : IRdaDB;

    m_bAutoPrune      : Boolean;
    m_iAutoPruneDays  : Integer;

  { Private Methods }
  private
    function ConnectRda(strRpro8Path: string; iWorkstation: Integer = 1): Boolean;

    function ProcessDailyQuantities(docItem     : IRdaDocument;
                                    qDailyQtys  : TUniQuery;
                                    iSubNo      : Integer;
                                    iStoreNo    : Integer;
                                    dtToProcess : TDateTime): Boolean;

  { Constructors and Destructors }
  public
    constructor Create(DsMainFormUpdater: TDatastoreMainFormUpdater);
    destructor  Destroy(); Override;

  { Public Methods }
  public
    function Initialise(Connection: TUniConnection;
                        strRpro8Path: string; iWorkstation: Integer;
                        bAutoPrune: Boolean; iPruneDays: Integer): Boolean;

    function Update(iSubNo: Integer): Boolean;

    procedure AutoPrune();
  end;

implementation

{ TDsDailyQuantityProcessor }

function TDsDailyQuantityProcessor.ConnectRda(strRpro8Path: string; iWorkstation: Integer = 1): Boolean;
begin
  try
    m_Rda2Server := CoRda2Server.Create;
    m_Rda2Server.Connect(strRpro8Path, iWorkstation, '', '');
    Result := true
  except on E: exception do
    begin
      //strErrorMessage := SCouldNotInitializeRetailPro;
      //frmDatastoreLogger.LogError(strErrorMessage, E.Message);
      //ShowMessage(strErrorMessage + E.Message);
      Result := false;
    end;
  end;
end;

constructor TDsDailyQuantityProcessor.Create(DsMainFormUpdater: TDatastoreMainFormUpdater);
begin
  m_MainFormUpdater := DsMainFormUpdater;
end;

destructor TDsDailyQuantityProcessor.Destroy();
begin
  FreeAndNil(m_dmDeltaQty);

  if Assigned(m_Rda2Server) and m_Rda2Server.Connected then
  begin
    m_Rda2Server.Disconnect;
  end;

  m_Rda2Server      := nil;
  m_MainFormUpdater := nil; // Do not delete this object

  inherited;
end;

function TDsDailyQuantityProcessor.Initialise(Connection: TUniConnection;
                                              strRpro8Path: string; iWorkstation: Integer;
                                              bAutoPrune: Boolean; iPruneDays: Integer): Boolean;
begin
  if ConnectRda(strRpro8Path, iWorkstation) = false then
  begin
    Result := false;
    Exit;
  end;

  if not Assigned(m_dmDeltaQty) then
  begin
    m_dmDeltaQty := TdmDeltaQty.Create(nil);
  end;

  if m_dmDeltaQty.CreateInvnDailyQtyTable(Connection) then
  begin
    Result := true;
  end
  else Result := false;

  m_bAutoPrune      := bAutoPrune;
  m_iAutoPruneDays  := iPruneDays;

  if m_bAutoPrune then
  begin
    AutoPrune();
  end;
end;

function TDsDailyQuantityProcessor.Update(iSubNo: Integer): Boolean;
var
  qDailyQtys        : TUniQuery;
  qLastEdit         : TUniQuery;
  qStores           : TUniQuery;
  docItem           : IRdaDocument;

  dtToProcess       : TDateTime;

  tblInvn           : IRdaTable;

  iTotalRecordCount : Integer;

  iStoreNo          : Integer;

  varSubId          : Variant;
  bIsNull           : WordBool;

  // Logging
  strLogStores      : string;

  iStartTime        : Int64;
  iEndTime          : Int64;
  fTimeTaken        : Double;

  iRecordsProcessed : Int64;
  iRecordsUpdated   : Int64;
  iRecordsSkipped   : Int64;
  iBlankInvnRows    : Int64;
begin
  // Start Timer
  iStartTime := GetTickCount();

  // Start Logging
  frmDatastoreLogger.StartLogging(iSubNo, dsltDailyQty);
  frmDatastoreLogger.UpdateLog('Starting Inventory Daily Quantity Update at: ' + FormatDateTime('yyyy/mm/dd hh:mm:ssam/pm', now)) ;
  frmDatastoreLogger.UpdateLog(SVersion + GetAppVersion());
  frmDatastoreLogger.UpdateLog('');

  // Setup
  dtToProcess := Date();

  m_dmDeltaQty.DeleteInvnDailyQtys(dtToProcess, dtToProcess);

  qDailyQtys := m_dmDeltaQty.LoadInvnDailyQty(dtToProcess, iSubNo);

  if (Assigned(qDailyQtys) = false) or (qDailyQtys.Active = false) then
  begin
    frmDatastoreLogger.EndLogging();
    Result := false;
    Exit;
  end;

  qLastEdit := m_dmDeltaQty.LoadInvnDailyQtyLastEdit(iSubNo);

  if (Assigned(qLastEdit) = false) or (qLastEdit.Active = false) then
  begin
    frmDatastoreLogger.EndLogging();
    Result := false;
    Exit;
  end;

  qStores := m_dmDeltaQty.LoadStores(iSubNo);

  if (Assigned(qStores) = false) or (qStores.Active = false) then
  begin
    frmDatastoreLogger.EndLogging();
    Result := false;
    Exit;
  end;

  // If things already exist for this date, delete them
//  if qDailyQtys.RecordCount > 0 then
//  begin
//    qDailyQtys.First;
//
//    while not qDailyQtys.Eof do
//    begin
//      qDailyQtys.Delete;
//    end;
//  end;

  // Setup the Table
  tblInvn := m_Rda2Server.CreateTableByID(tblItems);

  tblInvn.Open;

  // Count Records
  iTotalRecordCount := 0;

  m_MainFormUpdater.ProgressBarMessage(SCountingRecords);

  tblInvn.First;
  while not tblInvn.Eof do
  begin
    iTotalRecordCount := iTotalRecordCount + 1;
    tblInvn.Next;
  end;

  m_MainFormUpdater.SetProgressBar(iTotalRecordCount);

  // Update Log
  strLogStores := '';

  qStores.First;

  while not qStores.Eof do
  begin
    if strLogStores <> '' then strLogStores := strLogStores + ', ';

    strLogStores := strLogStores +
                    qStores.FieldByName('storeno').AsString +
                    ' - ' +
                    qStores.FieldByName('storename').AsString;

    qStores.Next;
  end;

  frmDatastoreLogger.UpdateLog('Updating the following stores:');
  frmDatastoreLogger.UpdateLog(strLogStores);
  frmDatastoreLogger.UpdateLog('');

  // Update Daily Quantities
  tblInvn.First;

  iRecordsProcessed := 0;
  iRecordsUpdated   := 0;
  iRecordsSkipped   := 0;
  iBlankInvnRows    := 0;

  while not tblInvn.Eof do
  begin
    iRecordsProcessed := iRecordsProcessed + 1;
    docItem := tblInvn.Document;


    if docItem.FieldByID(fidItemSID).Text = '' then // If this item row is blank, it is invalid
    begin
      iBlankInvnRows := iBlankInvnRows + 1;
    end
    else if (qLastEdit.Locate('subid;itemsid', VarArrayOf([iSubNo, docItem.FieldByID(fidItemSID).Value]), [])) and
            (CompareDateTime(qLastEdit.FieldByName('doclastedit').AsDateTime, docItem.GetDateTime(fidDocLastEdit, bIsNull)) >= 0) then
    begin
      iRecordsSkipped := iRecordsSkipped + 1;
    end
    else
    begin
      qStores.First;

      while not qStores.Eof do
      begin
        iStoreNo := qStores.FieldByName('storeno').AsInteger;

        ProcessDailyQuantities(docItem, qDailyQtys,
                               iSubNo,  iStoreNo,
                               dtToProcess);


        qStores.Next;
      end;

      iRecordsUpdated := iRecordsUpdated + 1;
    end;


    tblInvn.Next;

    m_MainFormUpdater.UpdateProgressBar(1);

  end;

  // End Logging
  iEndTime   := GetTickCount();
  fTimeTaken := GetSecondsPassed(iStartTime, iEndTime);

  frmDatastoreLogger.UpdateLog(SFinishedAt + FormatDateTime('yyyy/mm/dd hh:mm:ssam/pm', now));
  frmDatastoreLogger.UpdateLog(SDuration + TimeTakenAsStr(fTimeTaken));
  frmDatastoreLogger.UpdateLog(STotalRecordsProcessed + IntToStr(iRecordsProcessed));
  frmDatastoreLogger.UpdateLog(STotalRecordsUpdated + IntToStr(iRecordsUpdated) + ' (per store. ' + IntToStr(iRecordsUpdated * qStores.RecordCount) + ' total)');
  frmDatastoreLogger.UpdateLog(STotalRecordsSkipped + IntToStr(iRecordsSkipped));
  frmDatastoreLogger.UpdateLog(SEmptyRowsInInventory + IntToStr(iBlankInvnRows));

  frmDatastoreLogger.EndLogging();

  // Cleanup
  m_MainFormUpdater.ProgressBarMessage(SFinished);
  tblInvn.Close;
  qDailyQtys.Close;
  qLastEdit.Close;
  qStores.Close;

  Result := true;
end;

function TDsDailyQuantityProcessor.ProcessDailyQuantities(docItem     : IRdaDocument;
                                                          qDailyQtys  : TUniQuery;
                                                          iSubNo      : Integer;
                                                          iStoreNo    : Integer;
                                                          dtToProcess : TDateTime): Boolean;
var
  bIsNull           : WordBool;

  varSid            : Variant;
  strSidAlpha       : string;
begin
  varSid := docItem.FieldByID(fidItemSID).Value;

  if VarIsNull(varSid) then
  begin
    strSidAlpha := GetSIDKey(0);
  end
  else if VarIsNumeric(varSid) then
  begin
    strSidAlpha := GetSIDKey(varSid);
  end
  else if VarIsStr(varSid) then
  begin
    strSidAlpha := GetSIDKey(GetSIDFromKey(varSid));
  end
  else strSidAlpha := GetSIDKey(0);

  qDailyQtys.Append;
  qDailyQtys.FieldByName('dailyqtydate').AsDateTime := dtToProcess;
  qDailyQtys.FieldByName('postdatetime').AsDateTime := now;
  qDailyQtys.FieldByName('doclastedit').AsDateTime  := docItem.GetDateTime(fidDocLastEdit, bIsNull);
  qDailyQtys.FieldByName('subid').AsInteger         := iSubNo;
  qDailyQtys.FieldByName('storeno').AsInteger       := iStoreNo;
  qDailyQtys.FieldByName('itemsid').AsVariant       := varSid;
  qDailyQtys.FieldByName('itemsid_alpha').AsString  := strSidAlpha;
  qDailyQtys.FieldByName('itemnum').AsLargeInt      := docItem.GetInt64(fidItemNo, bIsNull);
  qDailyQtys.FieldByName('qtyonhand').AsFloat       := docItem.GetSubDouble(fidQty, iStoreNo, bIsNull);
  qDailyQtys.FieldByName('cost').AsFloat            := docItem.GetDouble(fidInvnCost,    bIsNull);
  qDailyQtys.FieldByName('vndrlistcst').AsFloat     := docItem.GetDouble(fidVndrListCst, bIsNull);
  qDailyQtys.FieldByName('pl1p$').AsFloat           := docItem.GetSubDouble(fidInvnPrc, 1, bIsNull);
  qDailyQtys.FieldByName('pl2p$').AsFloat           := docItem.GetSubDouble(fidInvnPrc, 2, bIsNull);
  qDailyQtys.FieldByName('pl3p$').AsFloat           := docItem.GetSubDouble(fidInvnPrc, 3, bIsNull);
  qDailyQtys.FieldByName('pl4p$').AsFloat           := docItem.GetSubDouble(fidInvnPrc, 4, bIsNull);
  qDailyQtys.FieldByName('pl5p$').AsFloat           := docItem.GetSubDouble(fidInvnPrc, 5, bIsNull);
  qDailyQtys.FieldByName('pl6p$').AsFloat           := docItem.GetSubDouble(fidInvnPrc, 6, bIsNull);
  qDailyQtys.FieldByName('pl7p$').AsFloat           := docItem.GetSubDouble(fidInvnPrc, 7, bIsNull);
  qDailyQtys.FieldByName('pl8p$').AsFloat           := docItem.GetSubDouble(fidInvnPrc, 8, bIsNull);
  qDailyQtys.FieldByName('pl9p$').AsFloat           := docItem.GetSubDouble(fidInvnPrc, 9, bIsNull);
  qDailyQtys.FieldByName('pl10p$').AsFloat          := docItem.GetSubDouble(fidInvnPrc, 10, bIsNull);
  qDailyQtys.FieldByName('pl1p$t$').AsFloat         := docItem.GetSubDouble(fidInvnPWT, 1, bIsNull);
  qDailyQtys.FieldByName('pl2p$t$').AsFloat         := docItem.GetSubDouble(fidInvnPWT, 2, bIsNull);
  qDailyQtys.FieldByName('pl3p$t$').AsFloat         := docItem.GetSubDouble(fidInvnPWT, 3, bIsNull);
  qDailyQtys.FieldByName('pl4p$t$').AsFloat         := docItem.GetSubDouble(fidInvnPWT, 4, bIsNull);
  qDailyQtys.FieldByName('pl5p$t$').AsFloat         := docItem.GetSubDouble(fidInvnPWT, 5, bIsNull);
  qDailyQtys.FieldByName('pl6p$t$').AsFloat         := docItem.GetSubDouble(fidInvnPWT, 6, bIsNull);
  qDailyQtys.FieldByName('pl7p$t$').AsFloat         := docItem.GetSubDouble(fidInvnPWT, 7, bIsNull);
  qDailyQtys.FieldByName('pl8p$t$').AsFloat         := docItem.GetSubDouble(fidInvnPWT, 8, bIsNull);
  qDailyQtys.FieldByName('pl9p$t$').AsFloat         := docItem.GetSubDouble(fidInvnPWT, 9, bIsNull);
  qDailyQtys.FieldByName('pl10p$t$').AsFloat        := docItem.GetSubDouble(fidInvnPWT, 10, bIsNull);
  qDailyQtys.FieldByName('riqlastedit').AsDateTime  := now;
  try
    qDailyQtys.Post;
    Result := true;
  except on e: exception do
    begin
      Result := false;
      LogDsEvent(True, 'Daily Quantities', 'Could not update daily quantities: ' +  e.Message);
      qDailyQtys.Cancel;
    end;
  end;
end;

procedure TDsDailyQuantityProcessor.AutoPrune();
var
  dtPruneTo : TDateTime;
begin
  dtPruneTo := IncDay(date, -m_iAutoPruneDays);

  m_dmDeltaQty.DeleteInvnDailyQtys(0, dtPruneTo);
end;

end.
