unit uLicenseChecking;

interface

uses Windows, Messages, SysUtils, Classes, Graphics, Controls, Forms, Dialogs,
     SKCLLib_TLB, SKCA32.pas, ufrmRIQLicensing, uVIQBrowser, uVIQLicenseFunctions,
     ufrmvIQingUtils, DateUtils;

Type
  TvIQLicense = Class //Create a account class
    private
        bLicenseActive                    : Boolean;
        bLicensed                         : Boolean;  // Licensing is OK if true
        bDemo                             : Boolean;  // flags demo mode -should allow module and app operation
                                                      //if not licensed and in demo.
        ppLicensefile                     : TLFile;   //Copy of the license file from licensing form
        iTCSeed                           : Integer;
        iTCRegKey2Seed                    : Integer;
        sLFPassword                       : String;

        sLicenseFilePath                  : String;   //the folder to find the license file in
        sLicenseFileName                  : String;   //Name of the Licensefile

        bShowLicense                      : Boolean;  //if true,  always show license form


        bUpdateAvailable                  : Boolean;  //future
        sUpdateURL                        : String;   //future

        sProductName                      : String;
        slVersions                        : TStringList;   //stores version Names
        slApps                            : TStringList;
        slModules                         : TStringList;


    {Procedures}
    private
        procedure LicenseCheck();
        function LFString(StringID: Integer): String;
        function LFNum(NumberID: Integer): Integer;
        function LFDate(DateID: Integer): TDateTime;
    public
        constructor Create(Password : String; TCSeed, TCSeed2: Integer);
        procedure   AddApp(sAppName);
        procedure   ClearApps();
        procedure   AddModule(slModuleName);
        procedure   ClearModules();
        procedure   AddVersion(slVersionName);
        procedure   ClearVersions();
        procedure   ShowLicense();

   private
        {GETTERS}

        function getLicensedApps()        : TStringList;
        function getLicensedModules()     : TStringList;
        function getVersionID()           : Integer;
        function getPrivateLabelID()      : Integer;
        function getDealerLicense()       : Boolean;

        Function getFullLicenseFileName   : String;

        function getLicensed()            : Boolean;        //reads license Status from license file
        function getDemo()                : Boolean;

        function getUpdateAvailable()     : Boolean;

        function getUpdateURL()           : String;
        function getLicenseType()         : String;

        function getAllowedUsers()        : Integer;
        function getCurrentUsers()        : Integer;
        function getAvailableUsers()      : Integer;

        function getAssuranceExpiry()     : TDateTime;
        function getSubscriptionExpiry()  : TDateTime;
        function getSoftExpiry()          : TDateTime;
        function getHardExpiry()          : TDateTime;



        {Setters}
        procedure setLicenseFilePath (sPath: String);
        procedure setLicenseFileName(sName: String);
        procedure setLicenseActive(bActive: Boolean);
        Procedure setApps(slNames: TStringList);
        procedure setModules(slNames: TStringList);
        procedure setVersions(slVersions: TStringList);

        //related to writes to License File
        procedure setLFString(StringID: Integer; NewString: String);
        procedure setLFNum(NumberID: Integer; NewNum: Integer);
        procedure setLFDate(DateID: Integer; NewDate: TDateTime);
  published
     {Properties}
    public
        property Licensed                   : Boolean     read  getLicensed();
        property Demo                       : Boolean     read  getDemo();
        property LicenseActive              : Boolean     read  bLicenseActive
                                                          write setLicenseActive();

        property LicenseFilePath            : String      read  sLicenseFilePath
                                                          write SetLicenseFilePath();
        property LicenseFileName            : String      read  sLicenseFileName
                                                          write setLicenseFileName();
        Property LicenseType                : String      Read  getLicenseType();
        property AssuranceExpiry            : TDateTime   read  getAssuranceExpiry();
        property SubscriptionExpiry         : TDateTime   read  getSubscriptionExpiry();
        property SoftExpiry                 : TDateTime   read  getSoftExpiry();
        property HardExpiry                 : TDateTime   read  getHardExpiry();

        property AllowedUsers               : Integer     read  getAllowedUsers();
        property CurrentUsers               : Integer     read  getCurrentUsers();
        property AvailableUsers             : Integer     read  getAvailableUsers();

        property Apps                       : TStringList read  slApps
                                                          write setApps;
        property Modules                    : tStringList read  slModules
                                                          write setModules();
        Property Versions                   : tStringList read  slVersions
                                                          write setVersions();

        property LicenseFile                : TLFile      read  ppLicenseFile;
        property DealerLicense              : Integer     read  getDealerLicense();
        property VersionID                  : Integer     read  getVersionID();
        property PrivateLabelID             : Integer     Read  getPrivateLabelID();
        property LicensedApps               : TStringList read  getLicensedApps();
        property LicensedModules            : TStringList read  getLicensedModules();
        property UpdateAvailable            : Boolean     read  getUpdateAvailable();
        property UpdateURL                  : String      read  getUpdateURL();





  end;
  const
    lfdSoftExpiry           = 1;
    lfdHardExpiry           = 2;
    lfdLastUsedDate         = 3;
    lfdLastUsedTime         = 4;
    lfdActivated            = 5;
    lfdAssuranceExpiry      = 6;
    lfdSetSoftExpiry        = 7;
    lfdSetHardExpiry        = 8;
    lfdLastOnline           = 9;

    lfcCompany              = 1;
    lfcUsername             = 2;
    lfcUserAddress1         = 3;
    lfcUserAddress2         = 4;
    lfcUserAddress3         = 5;
    lfcUserPhone1           = 6;
    lfcUserPhone2           = 7;
    lfcProductSerialNumber  = 8;
    lfcExpirationType       = 9;
    lfcBP                   = 10;
    lfcSubsidiary           = 11;
    lfcWorkstationID        = 12;
    lfcUDF4                 = 13;
    lfcUDF5                 = 14;
    lfcUDF6                 = 15;
    lfcAssuranceVersion     = 16;
    lfcOfflineSessionID     = 17;
    lfcLicenseID            = 18;
    lfcLicensePW            = 19;

    lfnProductSerialNo      = 1;
    lfnEpirationcount       = 2;
    lfnEpirationLimit       = 3;
    lfnCurrentUsers         = 4;
    lfnAllowedUsers         = 5;
    lfnUsedInstallations    = 6;
    lfnAllowedInstallations = 7;
    lfnComputerIDCount      = 8;
    lfnVersion              = 9;
    lfnModuleFlags          = 10;
    lfnAppGroup             = 11;
    lfnApps                 = 12;
    lfnModules              = 13;
    lfnChecksum             = 14;
    lfnLicenseID            = 28;
    lfnCustomerID           = 29;


Implementation


procedure TvIQLicense.AddApp(sAppName);
begin
  slApps.Add(sAppName);
end;

procedure TvIQLicense.AddModule(slModuleName);
begin
  slModules.Add(slModuleName);
end;

procedure TvIQLicense.AddVersion(slVersionName);
begin
  slVersions.Add(slVersionName);
end;

procedure TvIQLicense.ClearApps;
begin
  slApps.Clear;
end;

procedure TvIQLicense.ClearModules;
begin
  slModules.Clear;
end;

procedure TvIQLicense.ClearVersions;
begin
  slVersions.Clear;
end;

constructor TvIQLicense.Create(Password: String; TCSeed, TCSeed2: Integer);
begin
  //to do
end;

function TvIQLicense.getLicensedApps: TStringList;
begin
 //to do
end;

function TvIQLicense.getAllowedUsers: Integer;
begin
  Result := LFNum(lfnAllowedUsers);
end;

function TvIQLicense.getAssuranceExpiry: TDateTime;
begin
  Result := LFDate(lfdAssuranceExpiry);
end;

function TvIQLicense.getAvailableUsers: Integer;
begin
  Result := LFNum(lfnAllowedUsers)-LFNum(lfnCurrentUsers);
end;



function TvIQLicense.getCurrentUsers: Integer;
begin
  Result := LFNum(lfnCurrentUsers);
end;

function TvIQLicense.getDemo: Boolean;
begin
  Result := ppLicenseFile.isDemo;
end;

function TvIQLicense.getFullLicenseFileName: String;
begin
 Result := sLicenseFilePath+sLicenseFileName;
end;

function TvIQLicense.getHardExpiry: TDateTime;
begin
  Result := LFDate(lfdHardExpiry);
end;

function TvIQLicense.getLicensed: Boolean;
begin
   Result := not ppLicenseFile.isExpired;
end;

function TvIQLicense.getLicensedModules: TStringList;
begin
  //to do
end;

function TvIQLicense.getLicenseType: String;
begin
  result := 'Unsupported';
  if LFString(lfcExpirationType)='N' then result := 'Full';
  if LFString(lfcExpirationType)='D' then result := 'Demo';
  if LFString(lfcExpirationType)='P' then result := 'Subscription';
  if LFString(lfcExpirationType)='E' then result := 'Execution Count';

end;

function TvIQLicense.getPrivateLabelID: Integer;
begin
  //to do
end;

function TvIQLicense.getSoftExpiry: TDateTime;
begin
  Result := LFDate(lfdSoftExpiry);
end;

function TvIQLicense.getSubscriptionExpiry: TDateTime;
begin
  Result := '';
  if LFString(lfcExpirationType)='P' then      //Subscription Expiry Type
    LFDate(lfdHardExpiry);
end;

function TvIQLicense.getUpdateAvailable: Boolean;
begin
 //future
end;

function TvIQLicense.getUpdateURL: String;
begin
  //future
end;

function TvIQLicense.getVersionID: Integer;
begin
  //to do
end;

function TvIQLicense.LFDate(DateID: Integer): TDateTime;
var
  TempDateTime: TDateTime;
  TempYear, TempMonth, TempDay, TempInt: Integer;
begin

    ppLicenseFile.GetVarDate(DateID, TempMonth, TempDay, TempYear);
    if TempYear = 0 then tempyear := 2012;
    if TempMonth = 0 then tempMonth := 1;
    if TempDay = 0 then tempDay := 1;
    Result := EncodeDate(TempYear, TempMonth, TempDay);
end;

function TvIQLicense.LFNum(NumberID: Integer): String;
begin
  result :=ppLicenseFile.getvarNum(NumberID);
end;

function TvIQLicense.LFString(StringID: Integer): String;
begin
  Result :=ppLicenseFile.getvarChar(StringID);
end;



procedure TvIQLicense.setApps(slNames: TStringList);
begin
  slApps := slNames;
end;

procedure TvIQLicense.setLFDate(DateID: Integer; NewDate: TDateTime);

begin
  if DateID=lfdLastUsedTime then
    ppLicenseFile.setvarDate(DateID,Hourof(NewDate), Minuteof(NewDate), Secondof(NewDate))
  else
    ppLicenseFile.setvarDate(DateID,Monthof(NewDate), Dayof(NewDate), Yearof(NewDate));
end;

procedure TvIQLicense.setLFNum(NumberID, NewNum: Integer);
begin
  ppLicenseFile.Setvarnum(NumberID, NewNum);
end;

procedure TvIQLicense.setLFString(StringID: Integer; NewString: String);
begin
  ppLicenseFile.Setvarchar(StringID, NewString);
end;

procedure TvIQLicense.setLicenseActive(bActive: Boolean);
begin
 if bActive then
   LicenseCheck
 else
   ppLicenseFile;
end;

procedure TvIQLicense.setLicenseFileName(sName: String);
begin
  sLicenseFileName := sName;
end;

procedure TvIQLicense.setLicenseFilePath(sPath: String);
begin
  if spath>'' then
    sLicenseFilePath := includetrailingpathDelimiter(sPath)
  else
    sLicenseFilePath := '';
end;

procedure TvIQLicense.setModules(slNames: TStringList);
begin
  slModules :=slNames;
end;

procedure TvIQLicense.setVersions(slVersions: TStringList);
begin
  slVersions := slVersions;
end;

procedure TvIQLicense.ShowLicense;
begin
  //to do
end;

Procedure TvIQLicense.LicenseCheck();

begin
  if not fileexists(LicenseFileName) then
  begin
    showmessage('No License information. Please contact your dealer');
    Application.Terminate;
  end;

  if not assigned(frmRIQLicensing) then
    frmRIQLicensing := TfrmRIQLicensing.Create(self);


  if slVersions.Count=0 then


  slVersions.Add('Version 0');
  slVersions.Add('Version 1');
  slVersions.Add('Version 2');
  slVersions.Add('Version 3');



  with frmRIQLicensing do
  begin
    cxteProduct.Text := sProductName;
    PPPLicFn := getFullLicenseFileName;
    { Set some properties relevant for trigger codes }

    if True then

    iTCSeed := 27695;

    LFile1.TCRegKey2Seed := 155;


    LFile1.enabled := False;    //disable license file events

    LFile1.LFPassword := '{62dbb309' + '-b297' + '-4752' + '-85f0' + '-88aeca5a840e}';
    readLF; // open the licensefile



      showmodal;
      ppLicenseFile := LFile1;


    AlwaysShowLicensing := true;
    if not getLicensed then
    begin

      showmessage('License is expired -please contact your business partner');
      Application.Terminate;

    end;


    if not getLicensed() then
    begin

      if (LFNum(lfnVersion) > 100) then
        showmessage('Your Dealer License has expired. Please contact Retail IQ to renew')
      else
        showmessage('Your License has expired. Please contact your business partner');
      Application.Terminate;
    end;
    // check assurance

    if (now > LFDate(lfdAssuranceExpiry)) then // no assurance
    begin

      // showmessage(datetimetostr(EncodeDate(TempYear, TempMonth, TempDay)));
      if not GetDemo() then // assurance is not current
      begin
          if LFNum(lfcAssuranceVersion)< GetVersion(paramstr(0)) then
          begin
            showmessage('You cannot run this version as your software assurance is not current.' +
              #13#10 + ' Please contact your business partner or update your license');
             showmodal;
             Showmessage('The program will need to be restarted');
            Application.Terminate;
          end;
        end;
      end
      else // software Assurance IS current, so update the version if necessary
      begin
        if (LFNum(lfcAssuranceVersion) < GetVersion(paramstr(0))) then
        begin
          SetLFString(16, GetVersion(paramstr(0)));
        end;
      end;
    end;





    {LicenseVersion := Enablebit (LicenseVersion,0,readbit(LFile1.GetVarNum(9),0));
    LicenseVersion := Enablebit(LicenseVersion,1,readbit(LFile1.GetVarNum(9),1));

    PrivateLabelID := Enablebit (PrivateLabelID,0,readbit(LFile1.GetVarNum(9),10));
    PrivateLabelID := Enablebit(PrivateLabelID,1,readbit(LFile1.GetVarNum(9),11)); }







   // if not bShownLicense  then ShowasSplash;

    freeandnil(frmRIQLicensing);




end;


end.
