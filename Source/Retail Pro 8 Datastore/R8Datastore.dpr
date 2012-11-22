program R8Datastore;



uses
  ExceptionLog,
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
  uFrmDeltaQtyUpdater in 'uFrmDeltaQtyUpdater.pas' {Form1},
  uEdition in 'uEdition.pas',
  uLicensechecking in 'uLicensechecking.pas',
  uVIQLicenseFunctions in '..\..\..\Licensing\Source\uVIQLicenseFunctions.pas',
  ufrmOffline in '..\..\..\Licensing\Source\ufrmOffline.pas' {frmOffline},
  ufrmvIQingUtils in '..\..\..\Licensing\Source\ufrmvIQingUtils.pas' {frmXMLDoc},
  uVIQBrowser in '..\..\..\Licensing\Source\uVIQBrowser.pas' {frmVIQBrowser},
  Unlock_Screen in '..\..\..\Licensing (Tags)\V1.6\Unlock_Screen.pas' {frmUnlockScreen},
  ONLINE in '..\..\..\Licensing (Tags)\V1.6\ONLINE.pas' {frmOnline},
  SKCA32 in '..\..\..\Licensing (Tags)\V1.6\SKCA32.PAS',
  ufrmRIQLicensing in '..\..\..\Licensing (Tags)\V1.6\ufrmRIQLicensing.pas' {frmRIQLicensing},
  ufrmDeclarations in 'ufrmDeclarations.pas' {frmDeclarations},
  ufrmLicenseInfo in '..\..\..\Licensing (Tags)\V1.6\ufrmLicenseInfo.pas' {frmLicenseInfo},
  uLicenseCheck in 'uLicenseCheck.pas';

{$R *.res}

begin
  if uCheckPrevious.RestoreIfRunning(Application.Handle, 1) then exit;

  Application.Initialize;
  Application.MainFormOnTaskbar := True;
  Application.CreateForm(TfrmDatastore, frmDatastore);
  Application.CreateForm(TfrmSettings, frmSettings);
  Application.CreateForm(TfrmPGDatastoreCopy, frmPGDatastoreCopy);
  Application.CreateForm(TfrmAdmin, frmAdmin);
  Application.CreateForm(TForm1, Form1);
  Application.CreateForm(TfrmOffline, frmOffline);
  Application.CreateForm(TfrmXMLDoc, frmXMLDoc);
  Application.CreateForm(TfrmVIQBrowser, frmVIQBrowser);
  Application.CreateForm(TfrmUnlockScreen, frmUnlockScreen);
  Application.CreateForm(TfrmOnline, frmOnline);
  Application.CreateForm(TfrmRIQLicensing, frmRIQLicensing);
  Application.CreateForm(TfrmDeclarations, frmDeclarations);
  Application.CreateForm(TfrmLicenseInfo, frmLicenseInfo);
  Application.Run;
end.
