unit uCommandLine;

interface

uses
  SysUtils,  Dialogs, Character;

type
  TCommandLine = class
  private
    bParamsExist: boolean;
    bBuildDatastore: boolean;
    bUpdateDatastore: boolean;
    iDays: integer;
    strRpro8Path: string;
    strDB: string;
    strIniFile: string;

    bRebuildMonth: boolean;
    iRebuildMonthNo: integer;
    iRebuildMonthYear: integer;
    strRebuildMonthArea: string;

    bRunDbMaint: boolean;
    m_bRunDailyQty: Boolean;

    function NextParam(iIndex: integer): integer;

    procedure ParamFull(iIndex: integer);
    procedure ParamUpdate(iIndex: integer);
    procedure ParamLoc(iIndex: integer);
    procedure ParamIni(iIndex: integer);
    procedure ParamMaint(iIndex: integer);
    procedure ParamRebuildMonth(iIndex: integer);
    procedure ParamDailyQty(iIndex: integer);

  public
    property ParamsExist:     boolean read bParamsExist;
    property BuildDatastore:  boolean read bBuildDatastore  write bBuildDatastore;
    property UpdateDatastore: boolean read bUpdateDatastore write bUpdateDatastore;
    property DaysToUpdate:    integer read iDays            write iDays;
    property Rpro8Path:       string  read strRpro8Path     write strRpro8Path;
    property DB:              string  read strDB            write strDB;
    property IniFile:         string  read strIniFile       write strIniFile;
    property RunDbMaint:      boolean read bRunDbMaint      write bRunDbMaint;

    property RebuildMonth:     boolean read bRebuildMonth       write bRebuildMonth;
    property RebuildMonthNo:   integer read iRebuildMonthNo     write iRebuildMonthNo;
    property RebuildMonthYear: integer read iRebuildMonthYear   write iRebuildMonthYear;
    property RebuildMonthArea: string  read strRebuildMonthArea write strRebuildMonthArea;

    property RunDailyQty:      Boolean read m_bRunDailyQty      write m_bRunDailyQty;

    procedure Parse();
  end;

implementation

procedure TCommandLine.Parse();
var
  i: integer;
  strParam: string;
begin
  bBuildDatastore := false;
  bUpdateDatastore := false;
  iDays := -1;
  strRpro8Path := '';
  strIniFile := '';

  bParamsExist := false;
  m_bRunDailyQty := false;

  i := 1;
  while i < ParamCount() + 1 do
  begin
    strParam := ToLower(ParamStr(i));

    if strParam = '-build' then
      ParamFull(i)
    else if strParam = '-update' then
      ParamUpdate(i)
    else if strParam = '-loc' then
      ParamLoc(i)
    else if strParam = '-ini' then
      ParamIni(i)
    else if strParam = '-maint' then
      ParamMaint(i)
    else if strParam = '-rebuildmonth' then
      ParamRebuildMonth(i)
    else if strParam = '-dailyqty' then
      ParamDailyQty(i);

    i := NextParam(i);

    bParamsExist := true;
  end;
end;

function TCommandLine.NextParam(iIndex: integer): integer;
var
  i: integer;
  strParam: string;
begin
  for i := iIndex + 1 to ParamCount() + 1 do
  begin
    strParam := ParamStr(i);
    if (strParam = '') or (strParam[1] = '-') then
    begin
      Result := i;
      Exit;
    end;
  end;

  Result := ParamCount() + 1;
end;

procedure TCommandLine.ParamFull(iIndex: integer);
begin
  bBuildDatastore := true;
end;

procedure TCommandLine.ParamUpdate(iIndex: integer);
var
  strParam: string;
begin
 strParam := ParamStr(iIndex + 1);
 bUpdateDatastore := true;

 if strParam = '' then
 begin
  iDays := -1;
  Exit;
 end;

 try
  iDays := StrToInt(strParam);

 except
  on Exception : EConvertError do
  begin
    // Nothing
  end;

 end;
end;

procedure TCommandLine.ParamLoc(iIndex: integer);
var
  strParam: string;
begin
  strParam := ParamStr(iIndex + 1);
  if strParam[1] = '-' then
  begin
    Exit;
  end;

  strRpro8Path := strParam;
end;

procedure TCommandLine.ParamIni(iIndex: integer);
var
  strParam: string;
begin
  strParam := ParamStr(iIndex + 1);
  if strParam[1] = '-' then
  begin
    Exit;
  end;

  strIniFile := strParam;
end;

procedure TCommandLine.ParamMaint(iIndex: integer);
begin
  bRunDbMaint := true;
end;

procedure TCommandLine.ParamDailyQty(iIndex: integer);
begin
  m_bRunDailyQty := true;
end;

procedure TCommandLine.ParamRebuildMonth(iIndex: integer);
var
  iMonth: integer;
  iYear: integer;

  strParamDate: string;
  strParamArea: string;
begin
  { The correct format for this param is:
       -RebuildMonth MM-YYYY Area
       Where MM-YYYY is required and Area is optional}

  // Check to see if data is valid
  if (iIndex + 1) > (ParamCount()) then Exit; // No Month/Year provided

  strParamDate := ParamStr(iIndex + 1);
  if strParamDate[1] = '-' then Exit; // Again, no Month/Year provided
  if (Length(strParamDate) < 7) or (Length(strParamDate) > 7) then Exit; // Length of Date-Year Field incorrect
  if strParamDate[3] <> '-' then Exit; // The format is incorrect

  // Now we try to convert the month and year
  try
    iMonth := StrToInt(Copy(strParamDate, 1, 2));
  except on e: exception do
    begin
      Exit;
    end;
  end;

  try
    iYear := StrToInt(Copy(strParamDate, 4, 4));
  except on e: exception do
    begin
      Exit;
    end;
  end;

  iRebuildMonthNo   := iMonth;
  iRebuildMonthYear := iYear;

  // We now have the date
  bRebuildMonth := true;
  strRebuildMonthArea := 'All'; // Assume it is all until we are told otherwise

  // Check for area
  if (iIndex + 2) > (ParamCount()) then Exit; // No Area provided

  strParamArea := ParamStr(iIndex + 2);
  if strParamArea[1] = '-' then Exit; // No Area Provided

  strRebuildMonthArea := strParamArea;
end;

end.
