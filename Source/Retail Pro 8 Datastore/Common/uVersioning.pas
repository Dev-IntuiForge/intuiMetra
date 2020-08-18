/// <summary>
///   Unit that stores a function to get the version of the application.
/// </summary>
unit uVersioning;

interface

uses
  SysUtils, Windows;

/// <summary>
///   Get the version of the currently running application. Format:
///   "Major.Minor.Release.Build".
/// </summary>
/// <param name="bIncludeRelease">
///   Include the release version number in the output
/// </param>
/// <param name="bIncludeBuild">
///   Include the build number in the output
/// </param>
function GetAppVersion(bIncludeRelease  : Boolean = true;
                       bIncludeBuild    : Boolean = true;
                       bIncludeDebug    : Boolean = true): string;

procedure GetAppVersionInParts(out iMajor   : Integer;
                               out iMinor   : Integer;
                               out iRelease : Integer;
                               out iBuild   : Integer);


implementation

function GetAppVersion(bIncludeRelease  : Boolean = true;
                       bIncludeBuild    : Boolean = true;
                       bIncludeDebug    : Boolean = true): string;
var
  Size, Size2: DWord;
  Pt, Pt2: Pointer;
begin
  Size := GetFileVersionInfoSize(PChar (ParamStr (0)), Size2);
  if Size > 0 then
  begin
    GetMem (Pt, Size);
    try
      GetFileVersionInfo(PChar(ParamStr (0)), 0, Size, Pt);
      VerQueryValue (Pt, '\', Pt2, Size2);
      with TVSFixedFileInfo (Pt2^) do
      begin
        Result := '' +
        IntToStr (HiWord (dwFileVersionMS)) + '.' +  // Major
        IntToStr (LoWord (dwFileVersionMS)) + '.';   // Minor

        if bIncludeRelease then
        begin
          Result := Result + IntToStr(HiWord (dwFileVersionLS)) + '.';
        end;

        if bIncludeBuild then
        begin
          Result := Result + IntToStr(LoWord (dwFileVersionLS));
        end;

        if bIncludeDebug then
        begin
          {$IFDEF DEBUG}
          Result := Result + ' (Debug)';
          {$EndIf}
        end;
      end;
    finally
      FreeMem (Pt);
    end;
  end;
end;

procedure GetAppVersionInParts(out iMajor   : Integer;
                               out iMinor   : Integer;
                               out iRelease : Integer;
                               out iBuild   : Integer);
var
  Size, Size2: DWord;
  Pt, Pt2: Pointer;
begin
  Size := GetFileVersionInfoSize(PChar (ParamStr (0)), Size2);
  if Size > 0 then
  begin
    GetMem (Pt, Size);
    try
      GetFileVersionInfo(PChar(ParamStr (0)), 0, Size, Pt);
      VerQueryValue (Pt, '\', Pt2, Size2);
      with TVSFixedFileInfo (Pt2^) do
      begin
        iMajor   := HiWord(dwFileVersionMS);
        iMinor   := LoWord(dwFileVersionMS);
        iRelease := HiWord(dwFileVersionLS);
        iBuild   := LoWord(dwFileVersionLS);
      end;
    finally
      FreeMem (Pt);
    end;
  end;
end;

end.
