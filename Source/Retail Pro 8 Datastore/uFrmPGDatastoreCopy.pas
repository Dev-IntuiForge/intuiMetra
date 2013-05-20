unit uFrmPGDatastoreCopy;

interface

uses
  uDatastoreStatistics,
  RDA2_TLB,

  Windows, Messages, SysUtils, Variants, Classes, Graphics, Controls, Forms,
  Dialogs, DALoader, UniLoader, Db;

type
  TfrmPGDatastoreCopy = class(TForm)
    UniLoader: TUniLoader;
    procedure UniLoaderPutData(Sender: TDALoader);
    procedure FormCreate(Sender: TObject);
  private
    { Private declarations }
    m_CurrentOutputFile: TStringList;
    m_bSaveFileAfterImport: boolean;
    procedure CopyWithSavedFile(OutputFile: TStringList; strDatabaseName: string);

    procedure GetFieldList(var FieldList: TStringList;  strInput: string; strDelimiter: string);

  public
    { Public declarations }
    procedure CopyIntoDatastore(OutputFile: TStringList; strDatabaseName: string; iYear: integer; iMonth: integer; bAutoClear: boolean = true);


  end;

  function PrepareOutputField(varValue: variant; iFieldType: integer): string; Overload;
  function PrepareOutputField(RdaField: IRdaField; iFieldType: integer): string; Overload;

var
  frmPGDatastoreCopy: TfrmPGDatastoreCopy;

implementation

{$R *.dfm}

uses uFrmDatastore, uDatastore;

procedure TfrmPGDatastoreCopy.CopyIntoDatastore(OutputFile: TStringList; strDatabaseName: string; iYear: integer; iMonth: integer; bAutoClear: boolean = true);
var
  strFilename: string;
begin
  if OutputFile.Count = 0 then
  begin
    Exit;
  end;

  m_CurrentOutputFile := OutputFile;

  if m_bSaveFileAfterImport then
  begin
    strFilename := strDatabaseName;
    if iYear > -1 then
    begin
      strFilename := strFilename + '-' + IntToStr(iYear) + '-' + IntToStr(iMonth);
    end;
    strFilename := strFilename + '.riq';
    OutputFile.SaveToFile(strFilename);
  end;

//  try
    UniLoader.TableName := strDatabaseName;
    UniLoader.CreateColumns;
    UniLoader.Load;

    frmDatastore.RP8Datastore.DsStats.AddRecord(m_CurrentOutputFile.Count);
//  except on e: exception do
//    begin
//      strMessage :=  'Could not load data in datastore.' +
//                    ' Table: ''' + strDatabaseName + '''';
//
//      if iYear <> - 1 then
//      begin
//        strMessage := strMessage +
//                    ' Year: ''' + IntToStr(iYear) + '''' +
//                    ' Month: ''' + IntToStr(iMonth) + '''';
//      end;
//
//      frmDatastore.RP8Datastore.LogError(strMessage, e.Message);
//      frmDatastore.RP8Datastore.DsStats.AddSkippedRecord(m_CurrentOutputFile.Count);
//
////      OutputFile.SaveToFile(ExtractFilePath(ParamStr(0)) + 'Error.txt');
//    end;
//
//  end;

  if bAutoClear then
  begin
    OutputFile.Clear;
  end;
end;

function PrepareOutputField(RdaField: IRdaField; iFieldType: integer): string;
begin
  if iFieldType = 6 then // Enumeration
  begin
    Result := PrepareOutputField(RdaField.Text, iFieldType);
  end
  else Result := PrepareOutputField(RdaField.Value, iFieldType);
end;

function PrepareOutputField(varValue: variant; iFieldType: integer): string;
var
  strOutputField: string;
begin
  if VarIsEmpty(varValue) or VarIsNull(varValue) then
  begin
    strOutputField := '';
    case iFieldType of
      1: strOutputField := '';
      2: strOutputField := IntToStr(0);
      3: strOutputField := FloatToStr(0.0);
      4: strOutputField := Trim(FormatDateTime('YYYY-MM-DD hh:mm:ss', 0));
      5: strOutputField := BoolToStr(false);
      6: strOutputField := '';
    end;
  end
  else
  begin
    case iFieldType of
      1: strOutputField := Trim(varValue);
      2: strOutputField := Trim(varValue);
      3: strOutputField := Trim(FloatToStr(varValue));
      4: strOutputField := Trim(FormatDateTime('YYYY-MM-DD hh:mm:ss', varValue));
      5: strOutputField := Trim(BoolToStr(varValue, true));
      6: strOutputField := Trim(varValue);
    end;

    if Pos('"', strOutputField) > 0 then
    begin
      strOutputField := StringReplace(strOutputField, '"', '""', [rfReplaceAll]);
      //strOutputField := '"' + strOutputField + '"';
    end;

//    if (Pos(#13, strOutputField) > 0) and (Pos('"', strOutputField) = 0) then
//    begin
//      strOutputField := '"' + strOutputField + '"';
//    end;
  end;

  strOutputField := '"' + strOutputField + '"';

  Result := strOutputField;
end;

procedure TfrmPGDatastoreCopy.CopyWithSavedFile(OutputFile: TStringList; strDatabaseName: string);
var
  strDelimiter: string;
  strFilename: string;
begin
  strDelimiter := #124; //Added jbw 30/12/2011
  strFilename := '/RIQ/' + strDatabaseName + '.riq';
  OutputFile.SaveToFile(strFilename);

  with frmDatastore.uniSQLCopy do
  begin
    SQL.Clear;
    SQL.Add('COPY rp8datastore.' + strDatabaseName + ' from ''/riq/' + strDatabaseName + '.riq''');
    SQL.Add('WITH');
    SQL.Add(' DELIMITER ''' + strDelimiter + '''');
    SQL.Add(' CSV;');

    try
      Execute;

    except on e: exception do
      begin
        ShowMessage('Error Rebuilding the DataStore: ' + e.Message);
      end;
    end;

    DeleteFile(strFilename);
  end;

  OutputFile.Clear;
end;

procedure TfrmPGDatastoreCopy.FormCreate(Sender: TObject);
begin
  m_bSaveFileAfterImport := false
end;

procedure TfrmPGDatastoreCopy.UniLoaderPutData(Sender: TDALoader);
var
  strDelimiter: string;

  iTotalRows: integer;
  iRow: integer;

  FieldList: TStringList;
  iField: Integer;

  varValue: variant;

  dtFormat: TFormatSettings;
begin
  if not Assigned(m_CurrentOutputFile) then
  begin
    Exit;
  end;

  dtFormat.ShortDateFormat := 'YYYY-MM-DD';
  dtFormat.ShortTimeFormat := 'hh:mm:ss';
  dtFormat.DateSeparator := '-';
  dtFormat.TimeSeparator := ':';

  strDelimiter := #124;   //Added jbw 30/12/2011
  iTotalRows := m_CurrentOutputFile.Count;

  FieldList := TStringList.Create;

  for iRow := 0 to iTotalRows - 1 do
  begin
    GetFieldList(FieldList, m_CurrentOutputFile[iRow], strDelimiter);

    for iField := 0 to FieldList.Count - 1 do
    begin
      varValue := FieldList[iField];
      case Sender.Columns[iField].FieldType of
        ftString:         varValue := FieldList[iField];
        ftSmallint:       varValue := StrToInt(FieldList[iField]);
        ftInteger:        varValue := StrToInt(FieldList[iField]);
        ftLargeint:       varValue := StrToInt64(FieldList[iField]);
        ftBoolean:        varValue := StrToBool(FieldList[iField]);
        ftDateTime:       varValue := StrToDateTime(FieldList[iField], dtFormat);
        ftCurrency:       varValue := StrToFloat(FieldList[iField]);
        ftFloat:          varValue := StrToFloat(FieldList[iField]);
        else              varValue := FieldList[iField];
      end;

      Sender.PutColumnData(iField, iRow + 1, varValue);
    end;
  end;

  FreeAndNil(FieldList);
end;

procedure TfrmPGDatastoreCopy.GetFieldList(var FieldList: TStringList; strInput: string; strDelimiter: string);
begin
  FieldList.Clear;

  FieldList.Delimiter := #124; //Added jbw 30/12/2011
  FieldList.QuoteChar := '"';

  FieldList.DelimitedText := strInput;
end;

end.

