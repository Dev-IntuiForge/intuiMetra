unit uDatastoreMainFormUpdater;

interface

uses
  { DevExpress }
  PrjConst,
  cxProgressBar,

  { VCL }
  Forms,
  SysUtils;

type
  TDatastoreMainFormUpdater = class
  { Private Variables }
  private
    m_ProgressBar: TcxProgressBar;
  { Constructors and Destructors }
  public
    constructor Create(ProgressBar: TcxProgressBar);
    destructor  Destroy(); Override;

  { Public Methods }
  public
    procedure Refresh();

    procedure SetProgressBar(iTotalRecords: integer);
    procedure UpdateProgressBar(iRecordsProcessed: integer);
    procedure ProgressBarMessage(strMessage: string);
  end;

implementation

{ TDatastoreMainFormUpdater }

constructor TDatastoreMainFormUpdater.Create(ProgressBar: TcxProgressBar);
begin
  m_ProgressBar := ProgressBar;
end;

destructor TDatastoreMainFormUpdater.Destroy();
begin

  inherited;
end;

procedure TDatastoreMainFormUpdater.Refresh();
begin
  Application.ProcessMessages;
end;

procedure TDatastoreMainFormUpdater.ProgressBarMessage(strMessage: string);
begin
  if not Assigned(m_ProgressBar) then Exit;

  m_ProgressBar.Properties.Text := strMessage;
  Refresh();
end;

procedure TDatastoreMainFormUpdater.SetProgressBar(iTotalRecords: integer);
begin
  if not Assigned(m_ProgressBar) then Exit;

  m_ProgressBar.Position := 0;
  m_ProgressBar.Properties.Max := iTotalRecords;
  UpdateProgressBar(0);

  Refresh();
end;

procedure TDatastoreMainFormUpdater.UpdateProgressBar(iRecordsProcessed: integer);
begin
  if not Assigned(m_ProgressBar) then Exit;

  m_ProgressBar.Position := m_ProgressBar.Position + iRecordsProcessed;
  m_ProgressBar.Properties.Text := SRecordsProcessed + FloatToStr(m_ProgressBar.Position) + '/' + FloatToStr(m_ProgressBar.Properties.Max);

  Refresh();
end;

end.
