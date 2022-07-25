program R8DataStore;



uses
  BigBrainUltra,
  BrainWashUltra,
  LocOnFly,
  Forms,
  Windows,
  uFrmDatastore in 'uFrmDatastore.pas' {frmDatastore},
  uDmDeltaQty in 'DeltaQty\uDmDeltaQty.pas' {dmDeltaQty: TDataModule},
  uDsDailyQuantityProcessor in 'DeltaQty\uDsDailyQuantityProcessor.pas',
  uVIQBrowser in '..\..\..\viqUtils\Source\vIQing Utilities\uVIQBrowser.pas' {frmVIQBrowser},
  uFrmDsAdmin in 'Dialogs\uFrmDsAdmin.pas' {frmDsAdmin},
  uFrmDatastoreLogger in 'Dialogs\uFrmDatastoreLogger.pas' {frmDatastoreLogger},
  uFrmDeltaQtyUpdater in 'Dialogs\uFrmDeltaQtyUpdater.pas' {frmDeltaQtyUpdater},
  uFrmPassword in 'Dialogs\uFrmPassword.pas' {frmPassword},
  uFrmPgConnectDialog in 'Dialogs\uFrmPgConnectDialog.pas' {frmPgConnectDialog},
  uFrmPGDatastoreCopy in 'Dialogs\uFrmPGDatastoreCopy.pas' {frmPGDatastoreCopy},
  uFrmRebuildMonth in 'Dialogs\uFrmRebuildMonth.pas' {frmRebuildMonth},
  uFrmSelectRetailPath in 'Dialogs\uFrmSelectRetailPath.pas' {frmSelectRetailPath},
  uFrmSettings in 'Dialogs\uFrmSettings.pas' {frmDsSettings},
  uDatabaseHandler in 'Database\uDatabaseHandler.pas',
  uDatabasePG in 'Database\uDatabasePG.pas',
  uIndices in 'Database\uIndices.pas',
  uCheckPrevious in 'Startup\uCheckPrevious.pas',
  uCommandLine in 'Startup\uCommandLine.pas',
  PrjConst in 'Common\PrjConst.pas',
  uDatastoreCommon in 'Common\uDatastoreCommon.pas',
  uDBMaintenance in 'Database\uDBMaintenance.pas',
  uDatastore in 'Datastore\uDatastore.pas',
  uDatastoreStatistics in 'Datastore\uDatastoreStatistics.pas',
  uDsLicense in 'Licensing\uDsLicense.pas',
  uEdition in 'Licensing\uEdition.pas',
  uTable in 'Database\uTable.pas',
  uTableBuilder in 'Database\uTableBuilder.pas',
  uTableFunctions in 'Database\uTableFunctions.pas',
  uRiqLogger in 'Log\uRiqLogger.pas',
  uSettings in 'Settings\uSettings.pas',
  uDeltaQtyUpdater in 'RetailPro\uDeltaQtyUpdater.pas',
  uRpro in 'RetailPro\uRpro.pas',
  uRproHelper in 'RetailPro\uRproHelper.pas',
  uStoreManager in 'RetailPro\uStoreManager.pas',
  uDatastoreMainFormUpdater in 'Datastore\uDatastoreMainFormUpdater.pas',
  uDsEventLog in 'Log\uDsEventLog.pas',
  uVersioning in 'Common\uVersioning.pas';

{$R R8DataStore.KLR}

{$R *.res}
var
  DSMutex: THandle;

begin
   DSMutex := CreateMutex (nil, False, 'DSRunOnce');
  if WaitForSingleObject (DSMutex, 0) <> wait_TimeOut then
  begin
    LocalizerOnFly.InitReg;

    Application.Initialize;
    Application.MainFormOnTaskbar := True;
    Application.Title := 'FlexQuery Datastore for Retail Pro 8';
    Application.CreateForm(TfrmDatastore, frmDatastore);
    if  frmDataStore.Initialise() then
    begin
      frmDataStore.TrayIconDatastore.Visible := true;
    end;

    if frmDatastore.Initialised = false then
    begin
      Application.Terminate;
    end;

    Application.Run;
  end;

end.


