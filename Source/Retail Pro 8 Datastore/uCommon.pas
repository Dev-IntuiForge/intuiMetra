unit uCommon;

interface

uses
  SysUtils, Windows, uTableFunctions;

function GetSecondsPassed(iStartTickTime: Int64; iEndTickTime: Int64): double;
function TimeTakenAsStr(fSecondsTaken: double): string;

function GetAppVersion(): string;
function IsDatabaseVerValid(): boolean;
procedure UpdateDatabaseVersion();


implementation

uses uFrmDatastore;

function GetSecondsPassed(iStartTickTime: Int64; iEndTickTime: Int64): double;
begin
  Result := (iEndTickTime - iStartTickTime) / 1000;
end;

function TimeTakenAsStr(fSecondsTaken: double): string;
var
  iMinutes: integer;
  fSeconds: double;
begin
  iMinutes := Trunc(fSecondsTaken / 60);
  fSeconds := fSecondsTaken - (iMinutes * 60);
  fSeconds := Round(fSeconds * 100) / 100;

  Result := IntToStr(iMinutes) + ' min.' + ' ' + FloatToStr(fSeconds) + ' sec.';
end;

function GetAppVersion(): string;
var
  Size, Size2: DWord;
  Pt, Pt2: Pointer;
begin
  Size := GetFileVersionInfoSize(PChar (ParamStr (0)), Size2);
  if Size > 0 then
  begin
    GetMem (Pt, Size);
    try
      GetFileVersionInfo (PChar (ParamStr (0)), 0, Size, Pt);
      VerQueryValue (Pt, '\', Pt2, Size2);
      with TVSFixedFileInfo (Pt2^) do
      begin
        Result := '' +
        IntToStr (HiWord (dwFileVersionMS)) + '.' +
        IntToStr (LoWord (dwFileVersionMS)) + '.' +
        IntToStr (HiWord (dwFileVersionLS)) + '.' +
        IntToStr (LoWord (dwFileVersionLS));
      end;
    finally
      FreeMem (Pt);
    end;
  end;
end;

function IsDatabaseVerValid(): boolean;
var
  strFileVersion: string;
  strCommonTableName: string;
begin
  strFileVersion := GetAppVersion();
  strCommonTableName := 'DatastoreCommon';

  if TableExists(strCommonTableName) = false then
  begin
    Result := false;
    Exit;
  end;

  frmDatastore.queryCommon.Open;
  frmDatastore.queryCommon.Locate('Setting', 'Version', []);

  if frmDatastore.queryCommon.RecordCount > 0 then
  begin
    Result := frmDatastore.queryCommon.FieldByName('Value').AsString = strFileVersion;
  end
  else Result := false;
end;

procedure UpdateDatabaseVersion();
var
  strFileVersion: string;
  strCommonTableName: string;
begin
  strFileVersion := GetAppVersion();
  strCommonTableName := 'DatastoreCommon';

  if TableExists(strCommonTableName) = false then
  begin
    Exit;
  end;

  with frmDatastore.queryCommon do
  begin
    Open;
    frmDatastore.queryCommon.Locate('Setting', 'Version', []);

    if RecordCount > 0 then
    begin
      if FieldByName('Value').AsString <> strFileVersion then
      begin
        Edit;
          FieldByName('Value').AsString := strFileVersion;
        Post;
      end
    end
    else
    begin
      Append;
        FieldByName('Setting').AsString := 'Version';
        FieldByName('Value').AsString := strFileVersion;
      Post;
    end;
  end;
end;



end.
