unit uDsLicense;

interface

uses
  { VCL }
  Dialogs,

  { vIQing Licensing }
  uVIQLicenseCheck,

  { VCL }
  System.SysUtils;

function RunLicensing(bSuppressSplash: Boolean): Boolean;

var
  vIQLicense: TvIQLicense2;

implementation

function RunLicensing(bSuppressSplash: Boolean): Boolean;
var
  bLicensed : Boolean;
  vIQLicenseFlexQuery : TvIQLicense2;

  bFlexQueryLicenced  : Boolean;
  bRetailPro8Licensed : Boolean;
begin
  // Check License
  try
    if bSuppressSplash then
    begin
      vIQLicense := TvIQLicense2.Create('DataStore', False, '', True, False);   //suppress the splash Screen
    end
    else
    begin
      vIQLicense := TvIQLicense2.Create('DataStore');  //show the splash screen
    end;
  except on e: exception do
    begin
      Result := false;
      Exit;
    end;
  end;

  bLicensed := vIQLicense.Licensed;

  {// Check FlexQuery License
  if bLicensed and (vIQLicense.VersionID < 2) then
  begin
    FreeAndNil(vIQLicense);

    bFlexQueryLicenced := False;

    try
      vIQLicenseFlexQuery := TvIQLicense2.Create('FQV5', False, '', True, False);

      bFlexQueryLicenced  := vIQLicenseFlexQuery.Licensed;
      bRetailPro8Licensed := vIQLicenseFlexQuery.AppLicensed('Retail Pro 8');
    finally
      FreeAndNil(vIQLicenseFlexQuery);
    end;

    vIQLicense := TvIQLicense2.Create('DataStore', False, '', True, False);   //suppress the splash Screen
  end;


  // Error Messages
  if not bLicensed then
  begin
    ShowMessage('FlexQuery Datastore is not licensed for this install. Please contact your dealer.');
  end
  else if vIQLicense.VersionID < 2 then
    begin
      if bFlexQueryLicenced = false then
      begin
        ShowMessage('FlexQuery is not licensed for this install. Please contact your dealer.');
      end
      else if bRetailPro8Licensed = false then
      begin
        ShowMessage('Retail Pro 8 is not licensed for this install. Please contact your dealer.');
      end;
  end;


  // Are we licensed?
  if vIQLicense.VersionID < 2 then
  begin
    Result := bLicensed and bFlexQueryLicenced and bRetailPro8Licensed;
  end
  else }Result := bLicensed;

end;

end.
