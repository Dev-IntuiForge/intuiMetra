unit uDsLicense;

interface

uses
  { VCL }
  Dialogs,

  { vIQing Licensing }
  uLicenseChecking;

function RunLicensing(bSuppressSplash: Boolean): Boolean;

var
  vIQLicense: TvIQLicense;

implementation

function RunLicensing(bSuppressSplash: Boolean): Boolean;
var
  bLicensed : Boolean;
begin
  if bSuppressSplash then
  begin
    vIQLicense := TvIQLicense.Create('FlexQuery', False, '', False, False);   //suppress the splash Screen
  end
  else
  begin
    vIQLicense := TvIQLicense.Create('Flexecute');  //show the splash screen
  end;

  bLicensed := vIQLicense.Licensed and
               vIQLicense.AppLicensed('Retail Pro 8') and
               vIQLicense.ModuleLicensed('FlexQuery DataStore');

  if not bLicensed then
  begin
    // Messages for Unlicesed Modules
    if vIQLicense.Licensed = true then // If it it not licensed than internal error messages take priority
    begin
      if vIQLicense.AppLicensed('Retail Pro 8') = false then
      begin
        ShowMessage('Retail Pro 8 is not licensed for this install. Please contact your dealer.');
      end
      else if vIQLicense.ModuleLicensed('FlexQuery DataStore') = false then
      begin
        ShowMessage('FlexQuery Datastore is not licensed for this install. Please contact your dealer.');
      end;
    end;
  end;

  Result := bLicensed;
end;

end.
