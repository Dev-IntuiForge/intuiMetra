unit uLicenseChecking;

interface

uses Windows, Messages, SysUtils, Classes, Graphics, Controls, Forms, Dialogs;


Function LicenseCheck: Boolean;

implementation

Function LicenseCheck: Boolean;
var
  bShownLicense: Boolean;
  TempDateTime: TDateTime;
  TempYear, TempMonth, TempDay, TempInt: Integer;
  Tempstr: String;




  ExtraInfo: pchar;
//
//  AppExpired: Boolean;
//
//  CheckSoloCount: Integer;
//  LicenseFileName: String;
//
//  strApplication: string;
begin
   //open defaults for declarations
//     if not assigned (frmDeclarations) then frmDeclarations :=tfrmDeclarations.Create(nil);
//
//      with frmDeclarations do
//      begin
//        if not dbDefaults.Connected then dbDefaults.Open;
//        if not tPrivateLabel.Active then tPrivateLabel.Open;
//
//
//      end;
//
//
//  bShownLicense := False;
//  CheckSoloCount := 0;
//  Result := False;
//
//  if (PluginLaunched) then
//  begin
//    if not tSettingsApps.Active then tSettingsApps.Open;
//    tSettingsApps.Locate('ID', m_QuerySourceMain.AppName,[]);
//    try
//      PDRPath := includeTrailingPathDelimiter(tSettingsApps.FieldByName('PDR').asString);
//    except on e: exception do
//      qRestructureAppSettings.ExecSQL;
//
//    end;
//  end;
//  if PDRPath='' then PDRPath := includeTrailingPathDelimiter(extractFilePath(Paramstr(0)));
//
//    //showmessage('PDRPath is: '+ PDRPath);
//  try
//    if not qLicensedApps.Active then qLicensedApps.Open;
//
//    PDRPath := qLicensedApps.FieldByName('PDR').asString;
//  except on E: Exception do
//    begin
//      qLicensedApps.Close;
//      tSettingsApps.Close;
//      qRestructureAppSettings.ExecSQL;
//      try
//        qLicensedApps.Open;
//        tSettingsApps.Open;
//        PDRPath := qLicensedApps.FieldByName('PDR').asString;
//      Except on e: Exception do
//        begin
//          showmessage('Cannot modify the Settings database (Apps). Contact your dealer.');
//          application.Terminate;
//        end;
//
//      end;
//    end;
//
//  end;
//
//    if PDRPath = '' then
//  begin
//    PDRPath := IncludeTrailingPathDelimiter(extractfilepath(paramstr(0)));
//
//  end;
//  //showmessage('PDRPath is: '+ PDRPath);
//  if PluginLaunched then
//
//    LicenseFileName := 'FQViewer.vlf'
//  else
//    LicenseFileName := 'FlexQuery.vlf';
//
//  if not fileexists(LicenseFileName) then
//  begin
//    showmessage('No License information. Please contact your dealer');
//    Application.Terminate;
//  end;
//
//  if not assigned(frmRIQLicensing) then
//    frmRIQLicensing := TfrmRIQLicensing.Create(self);
//
//  frmRIQLicensing.cxteProduct.Text := GetFQName;
//  if not assigned(VersionNames) then
//    VersionNames := TStringList.Create;
//  VersionNames.Clear;
//  VersionNames.Add('Viewer');
//  VersionNames.Add('Viewer Plus');
//  VersionNames.Add('Standard');
//  VersionNames.Add('Professional');
//
//  // Connect to Solo if available
//  if StrToInt(ReadSettings('Flexquery', 'CheckSolo', '2')) = 2 then
//    WriteSettings('FlexQuery', 'CheckSolo', '1');
//  if StrToInt(ReadSettings('Flexquery', 'CheckSolo', '2')) = 1 then
//  begin
//    SoloOnline := frmRIQLicensing.CheckSolo;
//  end
//  else
//  begin
//
//  end;
//
//  if not SoloOnline then
//  begin
//    CheckSoloCount := StrToInt(ReadSettings('Flexquery', 'CheckSoloCount', '0')) + 1;
//    if CheckSoloCount > 3 then
//    begin
//      WriteSettings('FlexQuery', 'CheckSolo', '0');
//      WriteSettings('Flexquery', 'CheckSoloCount', '0');
//    end
//    else
//      WriteSettings('Flexquery', 'CheckSoloCount', IntToStr(CheckSoloCount));
//  end;
//
//  with frmRIQLicensing do
//  begin
//    cxteProduct.Text := GetFQName;
//    PPPLicFn := PChar(extractfilepath(paramstr(0)) + LicenseFileName);
//    { Set some properties relevant for trigger codes }
//
//    LFile1.TCSeed := 27695;
//
//    LFile1.TCRegKey2Seed := 155;
//
//    { Since we are using aliases, turn off our StatusChanged event until the alias has been opened. }
//    LFile1.enabled := False;
//
//    LFile1.LFPassword := '{62dbb309' + '-b297' + '-4752' + '-85f0' + '-88aeca5a840e}';
//    readLF; // open the licensefile
//    if LFile1.IsDemo then DemoLicense := True;
//    LFile1.GetVarDate(2, TempMonth, TempDay, TempYear);
//    // showmessage(inttostr(TempDay)+'/'+inttostr(TempMonth)+'/'+inttostr(tempyear)+#13#10+
//    // 'Path to License File: '+Lfile1.LFName);
//    if TempYear = 0 then tempyear := 2012;
//    if TempMonth = 0 then tempMonth := 1;
//    if TempDay = 0 then tempDay := 1;
//
//      TempDateTime := EncodeDate(TempYear, TempMonth, TempDay);
//   // if (Date-TempDateTime<8) and (not LFile1.IsDemo) then
//   // begin
//   //   AlwaysShowLicensing := True;
//
//   // end;
//
//   // if (LFile1.IsExpired) or (LFile1.IsDemo) or (AlwaysShowLicensing) then
//   // begin
//
//      showmodal;
//      bShownLicense := True;
//   // end;
//    AlwaysShowLicensing := true;
//    if LFile1.IsExpired then
//    begin
//      Result := False;
//      showmessage('License is expired -please contact your business partner');
//      Application.Terminate;
//    end;
//    LFile1.GetVarDate(2, TempMonth, TempDay, TempYear);
//    if now <= EncodeDate(TempYear, TempMonth, TempDay) then
//      AppExpired := False
//    else
//      AppExpired := true;
//    if AppExpired then
//    begin
//
//      if (LFile1.GetVarNum(9) > 100) then
//        showmessage('Your Dealer License has expired. Please contact Retail IQ to renew')
//      else
//        showmessage('Your License has expired. Please contact your business partner');
//      Application.Terminate;
//    end;
//    // check assurance
//    LFile1.GetVarDate(6, TempMonth, TempDay, TempYear);
//    if TempYear = 0 then tempyear := 2012;
//    if TempMonth = 0 then tempMonth := 1;
//    if TempDay = 0 then tempDay := 1;
//    if (TempMonth = 0) and (TempDay = 0) and (TempYear = 0) then // no assurance
//    begin
//      if (not LFile1.IsDemo) then
//      begin
//        // showmessage('You cannot run this version as you do not have software assurance.'+#13#10+' Please contact your business partner');
//        // Application.Terminate;
//      end;
//    end
//    else
//    begin
//      // showmessage(datetimetostr(EncodeDate(TempYear, TempMonth, TempDay)));
//      if (now > EncodeDate(TempYear, TempMonth, TempDay)) then // assurance is not current
//      begin
//        if (not LFile1.IsDemo) then
//        begin
//          if (LFile1.getvarchar(16) < GetVersion(paramstr(0))) then
//          begin
//            showmessage('You cannot run this version as your software assurance is not current.' +
//              #13#10 + ' Please contact your business partner or update your license');
//             showmodal;
//             Showmessage('The program will need to be restarted');
//            Application.Terminate;
//          end;
//        end;
//      end
//      else // software Assurance IS current, so update the version if necessary
//      begin
//        if (LFile1.getvarchar(16) < GetVersion(paramstr(0))) then
//        begin
//          LFile1.Setvarchar(16, GetVersion(paramstr(0)));
//        end;
//      end;
//    end;
//
//
//
//    MaxInstances := 1;
//    if MaxInstances < LFile1.GetVarNum(5) then
//      MaxInstances := LFile1.GetVarNum(5);
//    // showmessage('Users: '+inttostr(maxinstances));
//
//    LicenseVersion := Enablebit (LicenseVersion,0,readbit(LFile1.GetVarNum(9),0));
//    LicenseVersion := Enablebit(LicenseVersion,1,readbit(LFile1.GetVarNum(9),1));
//
//    PrivateLabelID := Enablebit (PrivateLabelID,0,readbit(LFile1.GetVarNum(9),10));
//    PrivateLabelID := Enablebit(PrivateLabelID,1,readbit(LFile1.GetVarNum(9),11));
//
//
//
//
//
//
//
//    if not bShownLicense  then ShowasSplash;
//
//    freeandnil(frmRIQLicensing);
//
//
//  end;

end;

end.
