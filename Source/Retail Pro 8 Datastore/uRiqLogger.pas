unit uRiqLogger;

interface

uses
  Classes, StdCtrls, SysUtils;

type
  TRiqLogger = class
  private
    // Internal Logs
    m_Log: TStringList;
    m_LogFileFormer: TStringList;

    // Log File Settings
    m_strLogFile: string;
    m_bLogFileAppend: boolean;
    m_bLogFileAutoSave: boolean;

    // Memo Settings
    //m_Memo: TCustomMemo;
    m_MemoStrings: TStrings;

    // Logging Settings
    m_bTimePrefix: boolean;
    m_bDatePrefix: boolean;

    // Internal Functions
    function AddPrefixes(strMessage: string): string;
    procedure LogToMemo(strMessage: string);
    procedure LogToFile(strMessage: string);
    procedure SaveLogFile();

    procedure LoadLogFile(strFilename: string);
    procedure SetupMemo(Memo: TStrings);

  public
    constructor Create();
    destructor Destroy(); override;

    // Properties
    property Memo: TStrings read m_MemoStrings write m_MemoStrings;
    property LogFile: string read m_strLogFile write LoadLogFile;
    property AppendLogFile: boolean read m_bLogFileAppend write m_bLogFileAppend;
    property AutoSaveToFile: boolean read m_bLogFileAutoSave write m_bLogFileAutoSave;
    property DatePrefix: boolean read m_bDatePrefix write m_bDatePrefix;
    property TimePrefix: boolean read m_bTimePrefix write m_bTimePrefix;

  public
    // External Functions
    procedure Log(strMessage: string);
    procedure AddBlankLine();
    procedure Clear();
    function Text(): string;

  end;

implementation

{ RiqLogger Constructor }
constructor TRiqLogger.Create();
begin
  m_Log := TStringList.Create();
  m_LogFileFormer := TStringList.Create();
  m_strLogFile := '';
  m_bTimePrefix := false;
  m_bDatePrefix := false;
  m_bLogFileAppend := false;
  m_bLogFileAutoSave := false;
end;

{ RiqLogger Destructor }
destructor TRiqLogger.Destroy();
begin
  SaveLogFile();

  FreeAndNil(m_Log);
  FreeAndNil(m_LogFileFormer);
end;

{ RiqLogger Add Date and Time Prefixes To Message Function }
function TRiqLogger.AddPrefixes(strMessage: string): string;
begin
  if m_bDatePrefix then
  begin
    Result := DateToStr(Date) + ' - ';
  end
  else
    Result := '';

  if m_bTimePrefix then
  begin
    Result := Result + FormatDateTime('hh:mm:ss', Now) + ' - ';
  end
  else
    Result := '';

  Result := Result + strMessage;
end;

{ RiqLogger Main Log To Memo Function }
procedure TRiqLogger.LogToMemo(strMessage: string);
begin
  if Assigned(m_MemoStrings) then
  begin
    m_MemoStrings.Add(strMessage);
  end;
end;

{ RiqLogger Log To File Function }
procedure TRiqLogger.LogToFile(strMessage: string);
begin
  if not (m_strLogFile = '') and (m_bLogFileAutoSave = true) then
  begin
    SaveLogFile();
  end;
end;

{ RiqLogger Log File Saving Function }
procedure TRiqLogger.SaveLogFile();
var
  TempList: TStringList;
begin
  TempList := TStringList.Create;

  TempList.AddStrings(m_Log);

  if m_bLogFileAppend then
  begin
    TempList.Add('');
    TempList.AddStrings(m_LogFileFormer);
  end;

  TempList.SaveToFile(m_strLogFile);

  FreeAndNil(TempList);
end;

{ RiqLogger Log File Loading Function }
procedure TRiqLogger.LoadLogFile(strFilename: string);
begin
  m_strLogFile := strFilename;

  if FileExists(m_strLogFile) then
  begin
    m_LogFileFormer.LoadFromFile(m_strLogFile);
  end;
end;

{ RiqLogger Memo Setup Function }
procedure TRiqLogger.SetupMemo(Memo: TStrings);
var
  i: Integer;
begin
  m_MemoStrings := Memo;

  if Assigned(m_MemoStrings) then
  begin
    m_MemoStrings.Clear;

    for i := 0 to m_Log.Count - 1 do
    begin
      m_MemoStrings.Add(m_Log[i]);
    end;
  end;
end;

{ RiqLogger Main Log Function }
procedure TRiqLogger.Log(strMessage: string);
var
  strFinalMessage: string;
begin
  strFinalMessage := AddPrefixes(strMessage);

  m_Log.Add(strFinalMessage);

  LogToMemo(strFinalMessage);
  LogToFile(strFinalMessage);
end;

{ RiqLogger Clear Function }
procedure TRiqLogger.Clear();
begin
  m_Log.Clear();

  if Assigned(m_MemoStrings) then
  begin
    m_MemoStrings.Clear();
  end;

  if not (m_strLogFile = '') then
  begin
    m_log.SaveToFile(m_strLogFile);
  end;
end;

{ RiqLogger Add Blank Line Function}
procedure TRiqLogger.AddBlankLine();
begin
  if Assigned(m_Log) and (m_Log[m_Log.Count - 1] <> '') then
  begin
    m_Log.Add('');
    LogToMemo('');
    LogToFile('');
  end;
end;

function TRiqLogger.Text(): string;
begin
  if Assigned(m_Log) then
  begin
    Result := m_Log.Text;
  end;
end;

end.
