unit uDatabaseHandler;

interface

uses
  uTable;

type
  TDatabaseHandler = class
  private
    bExists: boolean;

  public
    property Exists: boolean read bExists;
    function Connect(strNewFilename: string): boolean; Virtual; Abstract;
    function Disconnect(): boolean; Virtual; Abstract;

    function StartWrite(): boolean; Virtual; Abstract;
    function EndWrite(): boolean; Virtual; Abstract;

    function CreateTable(Table: TTableOutline): boolean; Virtual; Abstract;
    procedure ClearTable(strTableName: string; iSubNo: integer = -1); Virtual; Abstract;

    function GetFieldTypeString(Field: TFieldOutline): string; Virtual; Abstract;

    function SetTable(strTable: string): boolean; Virtual; Abstract;
    function BeginAddLine(): boolean; Virtual; Abstract;
    function EndAddLine(): boolean; Virtual; Abstract;
    function EditCurrentLine(): boolean; Virtual; Abstract;
    function EndEdit(): boolean; Virtual; Abstract;

    function SetFieldAsString(strFieldName: string; Input: variant): boolean; Virtual; Abstract;
    function SetFieldAsBoolean(strFieldName: string; Input: variant): boolean; Virtual; Abstract;
    function SetFieldAsInteger(strFieldName: string; Input: variant): boolean; Virtual; Abstract;
    function SetFieldAsDouble(strFieldName: string; Input: variant): boolean; Virtual; Abstract;
    function SetFieldAsDate(strFieldName: string; Input: variant): boolean; Virtual; Abstract;
  end;

implementation

end.

