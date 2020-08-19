unit uDsEventLog;

interface

uses
  { Local }
  uVersioning,

  { VIQ }
  uViqEventLog,

  { VCL }
  System.SysUtils,
  Vcl.Dialogs;

  function  StartupEventLogging(strAppName: String): Boolean;
  procedure ShutdownEventLogging();

  procedure LogDsEvent(bIsError: Boolean; strArea: String; strDetails: String);
  procedure LogDsEventAppStart(dtAppStart: TDateTime);
  procedure LogDsEventAppClose(dtAppClose: TDateTime);

var
  DsEventLog: TViqEventLog = nil;

implementation

function StartupEventLogging(strAppName: String): Boolean;
begin
  if not Assigned(DsEventLog) then
  begin
    DsEventLog := TViqEventLog.Create();
    DsEventLog.Initialize(strAppName, GetAppVersion(true, true), 'Events');
  end;

  Result := Assigned(DsEventLog);
end;

procedure ShutdownEventLogging();
begin
  FreeAndNil(DsEventLog);
end;

procedure LogDsEvent(bIsError: Boolean; strArea: String; strDetails: String);
begin
  if Assigned(DsEventLog) then
  begin
    try
      DsEventLog.Log(bIsError, strArea, strDetails);
    except on e: exception do
      begin
        ShowMessage('Unable to log event: ' + e.Message);
      end;
    end;
  end;
end;

procedure LogDsEventAppStart(dtAppStart: TDateTime);
begin
  LogDsEvent(False, 'Application Start', CmdLine);
end;

procedure LogDsEventAppClose(dtAppClose: TDateTime);
begin
  LogDsEvent(False, 'Application Shutdown', '');
end;

end.
