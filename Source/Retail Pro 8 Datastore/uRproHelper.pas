unit uRproHelper;

interface

type
  TSID = Int64;
  const
  SIDKeyLen = SizeOf(TSID) * 2;
type
  TSIDKey = string[SIDKeyLen];
  TSIDBytes = array[0..SizeOf(TSID)-1] of byte;

 function GetSIDKey(SID:TSID): TSIDKey;
 function GetSIDFromKey(Key:TSIDKey):TSID;


implementation

//Function which converts numerical SID to 16-character string:
function GetSIDKey(SID:TSID): TSIDKey;
var
	CharNum: byte;
	Bytes: TSIDBytes absolute SID;
begin
	Result := '';

	for CharNum := 0 to SizeOf(TSID) - 1 do
	Result := Result + char((Bytes[CharNum] div 16) + ord('A'))

	+ char((Bytes[CharNum] mod 16) + ord('A'));
end;
//Function which converts 16-character string to numerical SID:
function GetSIDFromKey(Key:TSIDKey):TSID;
var
  Bytes: TSIDBytes;
  CharNum: byte;
begin
  for CharNum := 0 to SizeOf(TSID) - 1 do
    Bytes[CharNum] := (byte(Key[CharNum*2+1])- ord('A')) * 16 + (byte(Key[CharNum*2+2])- ord('A'));

   move(bytes, Result, sizeof(bytes));

   //showmessage ('SID: '+Key+' Numeric: '+inttostr(result));
end;

end.
