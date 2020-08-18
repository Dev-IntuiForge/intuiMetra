unit uFrmPgConnectDialog;

interface

uses
  Windows, Messages, SysUtils, Variants, Classes, Graphics, Controls, Forms,
  Dialogs, cxGraphics, cxLookAndFeels, cxLookAndFeelPainters, Menus,
  dxSkinsCore, dxSkinBlack, dxSkinBlue, dxSkinBlueprint, dxSkinCaramel,
  dxSkinCoffee, dxSkinDarkRoom, dxSkinDarkSide, dxSkinDevExpressDarkStyle,
  dxSkinDevExpressStyle, dxSkinFoggy, dxSkinGlassOceans, dxSkinHighContrast,
  dxSkiniMaginary, dxSkinLilian, dxSkinLiquidSky, dxSkinLondonLiquidSky,
  dxSkinMcSkin, dxSkinMoneyTwins, dxSkinOffice2007Black, dxSkinOffice2007Blue,
  dxSkinOffice2007Green, dxSkinOffice2007Pink, dxSkinOffice2007Silver,
  dxSkinOffice2010Black, dxSkinOffice2010Blue, dxSkinOffice2010Silver,
  dxSkinOffice2013White, dxSkinPumpkin, dxSkinSeven, dxSkinSevenClassic,
  dxSkinSharp, dxSkinSharpPlus, dxSkinSilver, dxSkinSpringTime, dxSkinStardust,
  dxSkinSummer2008, dxSkinTheAsphaltWorld, dxSkinsDefaultPainters,
  dxSkinValentine, dxSkinVS2010, dxSkinWhiteprint, dxSkinXmas2008Blue,
  cxControls, cxContainer, cxEdit, cxCheckBox, cxMaskEdit, cxSpinEdit, cxLabel,
  cxTextEdit, StdCtrls, cxButtons, dxSkinMetropolis, dxSkinMetropolisDark,
  dxSkinOffice2013DarkGray, dxSkinOffice2013LightGray, dxSkinOffice2016Colorful,
  dxSkinOffice2016Dark, dxSkinVisualStudio2013Blue, dxSkinVisualStudio2013Dark,
  dxSkinVisualStudio2013Light, dxSkinBasic, dxSkinOffice2019Black, dxSkinOffice2019Colorful, dxSkinOffice2019DarkGray,
  dxSkinOffice2019White, dxSkinTheBezier;

type
  TfrmPgConnectDialog = class(TForm)
    btnSave: TcxButton;
    btnExit: TcxButton;
    teIPAddress: TcxTextEdit;
    lblIPAddress: TcxLabel;
    lblPort: TcxLabel;
    sePort: TcxSpinEdit;
    lblNewDetails: TcxLabel;
    lblErrorMessage: TcxLabel;
    cbLocalConnection: TcxCheckBox;
    procedure FormShow(Sender: TObject);
    procedure cbLocalConnectionPropertiesChange(Sender: TObject);
    procedure FormCreate(Sender: TObject);
    procedure teIPAddressPropertiesEditValueChanged(Sender: TObject);
  private
    { Private declarations }
    m_strLastIPAddress : string;

    function GetIPAddress(): string;
    function GetPort(): Integer;

    procedure RefreshLocalConnection();
  public
    { Public declarations }
    property IPAddress     : string  read GetIPAddress;
    property Port          : Integer read GetPort;

    procedure UpdateDefaultDeatails(strIPAddress: string; iPort: Integer);
  end;

var
  frmPgConnectDialog: TfrmPgConnectDialog;

implementation

{$R *.dfm}

{ TfrmPgConnectDialog }

procedure TfrmPgConnectDialog.cbLocalConnectionPropertiesChange(Sender: TObject);
begin
  if cbLocalConnection.Checked then
  begin
    teIPAddress.Text := 'localhost';
  end
  else
  begin
    if AnsiLowerCase(m_strLastIPAddress) = 'localhost' then
    begin
      teIPAddress.Text := '127.0.0.1';
    end
    else teIPAddress.Text := m_strLastIPAddress;
  end;

  RefreshLocalConnection();
end;

procedure TfrmPgConnectDialog.FormCreate(Sender: TObject);
begin
  m_strLastIPAddress := '';
end;

procedure TfrmPgConnectDialog.FormShow(Sender: TObject);
begin
  RefreshLocalConnection();
end;

function TfrmPgConnectDialog.GetIPAddress(): string;
begin
  Result := teIPAddress.Text;
end;

function TfrmPgConnectDialog.GetPort(): Integer;
begin
  Result := sePort.Value;
end;

procedure TfrmPgConnectDialog.UpdateDefaultDeatails(strIPAddress: string;
                                                    iPort: Integer);
begin
  teIPAddress.Text := strIPAddress;
  sePort.Value     := iPort;

  RefreshLocalConnection();
end;

procedure TfrmPgConnectDialog.RefreshLocalConnection();
var
  bIsLocalHost : Boolean;
begin
  bIsLocalHost := AnsiLowerCase(teIPAddress.Text) = 'localhost';

  cbLocalConnection.Checked := bIsLocalHost;
  lblIPAddress.Enabled      := not bIsLocalHost;
  lblPort.Enabled           := not bIsLocalHost;
  teIPAddress.Enabled       := not bIsLocalHost;
  sePort.Enabled            := not bIsLocalHost;
end;

procedure TfrmPgConnectDialog.teIPAddressPropertiesEditValueChanged(Sender: TObject);
begin
  if m_strLastIPAddress = '' then
  begin
    m_strLastIPAddress := teIPAddress.Text;
  end
  else if AnsiLowerCase(teIPAddress.Text) <> 'localhost' then
  begin
    m_strLastIPAddress := teIPAddress.Text;
  end;
end;

end.
