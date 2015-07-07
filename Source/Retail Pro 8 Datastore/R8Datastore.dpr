program R8DataStore;



uses
  LocOnFly,
  Forms,
  uFrmDatastore in 'uFrmDatastore.pas' {frmDatastore},
  uSettings in 'uSettings.pas',
  uDatabaseHandler in 'uDatabaseHandler.pas',
  uStoreManager in 'uStoreManager.pas',
  uCommandLine in 'uCommandLine.pas',
  uDatastore in 'uDatastore.pas',
  uTable in 'uTable.pas',
  uDatabaseSQL in 'uDatabaseSQL.pas',
  uDatabasePG in 'uDatabasePG.pas',
  uFrmSettings in 'uFrmSettings.pas' {frmSettings},
  uCommon in 'uCommon.pas',
  uIndices in 'uIndices.pas',
  uDBMaintenance in 'uDBMaintenance.pas',
  uFrmPGDatastoreCopy in 'uFrmPGDatastoreCopy.pas' {ufrmPGDatastoreCopy},
  uRproHelper in 'uRproHelper.pas',
  uRiqLogger in 'uRiqLogger.pas',
  uFrmSelectRetailPath in 'uFrmSelectRetailPath.pas' {frmSelectRetailPath},
  uRpro in 'uRpro.pas',
  uFrmAdmin in 'uFrmAdmin.pas' {frmAdmin},
  uTableFunctions in 'uTableFunctions.pas',
  uFrmPassword in 'uFrmPassword.pas' {frmPassword},
  uFrmDatastoreLogger in 'uFrmDatastoreLogger.pas' {frmDatastoreLogger},
  uFrmRebuildMonth in 'uFrmRebuildMonth.pas' {frmRebuildMonth},
  uCheckPrevious in 'uCheckPrevious.pas',
  uTableBuilder in 'uTableBuilder.pas',
  uDatastoreStatistics in 'uDatastoreStatistics.pas',
  uDeltaQtyUpdater in 'uDeltaQtyUpdater.pas',
  uFrmDeltaQtyUpdater in 'uFrmDeltaQtyUpdater.pas' {frmDeltaQtyUpdater},
  uEdition in 'uEdition.pas',
  PrjConst in 'PrjConst.pas',
  uFrmPgConnectDialog in 'uFrmPgConnectDialog.pas' {frmPgConnectDialog},
  uDmDeltaQty in 'DeltaQty\uDmDeltaQty.pas' {dmDeltaQty: TDataModule},
  uDsDailyQuantityProcessor in 'DeltaQty\uDsDailyQuantityProcessor.pas',
  uDatastoreMainFormUpdater in 'uDatastoreMainFormUpdater.pas',
  uDsLicense in 'uDsLicense.pas',
  uVIQBrowser in '..\..\..\viqUtils\Source\vIQing Utilities\uVIQBrowser.pas' {frmVIQBrowser};

{$R R8DataStore.KLR}

{$R *.res}

begin
  LocalizerOnFly.InitReg;
  if uCheckPrevious.RestoreIfRunning(Application.Handle, 1) then Exit;

  Application.Initialize;
  Application.MainFormOnTaskbar := True;
  Application.Title := 'FlexQuery Datastore for Retail Pro 8';
  Application.CreateForm(TfrmDatastore, frmDatastore);
  Application.CreateForm(TfrmSettings, frmSettings);
  Application.CreateForm(TfrmPGDatastoreCopy, frmPGDatastoreCopy);
  Application.CreateForm(TfrmAdmin, frmAdmin);
  Application.CreateForm(TfrmPgConnectDialog, frmPgConnectDialog);

  if frmDatastore.Initialised = false then
  begin
    Application.Terminate;
  end;

  Application.Run;
end.
