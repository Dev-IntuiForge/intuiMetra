unit uFrmRebuildMonth;

interface

uses
  Windows, Messages, SysUtils, Variants, Classes, Graphics, Controls, Forms,
  Dialogs, cxGraphics, cxControls, cxLookAndFeels, cxLookAndFeelPainters,
  cxContainer, cxEdit, dxSkinsCore, dxSkinBlack, dxSkinBlue, dxSkinCaramel,
  dxSkinCoffee, dxSkinDarkRoom, dxSkinDarkSide, dxSkinFoggy, dxSkinGlassOceans,
  dxSkiniMaginary, dxSkinLilian, dxSkinLiquidSky, dxSkinLondonLiquidSky,
  dxSkinMcSkin, dxSkinMoneyTwins, dxSkinOffice2007Black, dxSkinOffice2007Blue,
  dxSkinOffice2007Green, dxSkinOffice2007Pink, dxSkinOffice2007Silver,
  dxSkinOffice2010Black, dxSkinOffice2010Blue, dxSkinOffice2010Silver,
  dxSkinPumpkin, dxSkinSeven, dxSkinSharp, dxSkinSilver, dxSkinSpringTime,
  dxSkinStardust, dxSkinSummer2008, dxSkinsDefaultPainters, dxSkinValentine,
  dxSkinXmas2008Blue, Menus, StdCtrls, cxButtons, cxTextEdit, cxMaskEdit,
  cxDropDownEdit, cxLabel, DateUtils, dxSkinBlueprint,
  dxSkinDevExpressDarkStyle, dxSkinDevExpressStyle, dxSkinHighContrast,
  dxSkinSevenClassic, dxSkinSharpPlus, dxSkinTheAsphaltWorld, dxSkinVS2010,
  dxSkinWhiteprint, siComp, siLngLnk, PrjConst;

type
  TfrmRebuildMonth = class(TForm)
    cbMonth: TcxComboBox;
    butRebuild: TcxButton;
    cbYear: TcxComboBox;
    cxButton1: TcxButton;
    cbArea: TcxComboBox;
    labelArea: TcxLabel;
    labelMonth: TcxLabel;
    labelYear: TcxLabel;
    siLangLinked_frmRebuildMonth: TsiLangLinked;
    procedure butRebuildClick(Sender: TObject);
    procedure FormShow(Sender: TObject);
  private
    { Private declarations }
    function GetYear(): integer;
    function GetMonth(): integer;
    function GetArea(): string;
  public
    { Public declarations }
    property Year: integer read GetYear;
    property Month: integer read GetMonth;
    property Area: string read GetArea;
  end;

var
  frmRebuildMonth: TfrmRebuildMonth;

implementation

{$R *.dfm}

procedure TfrmRebuildMonth.butRebuildClick(Sender: TObject);
begin
  ModalResult := MessageDlg(SWarningPerformingARebuildWi1,
                                mtWarning, [mbYes, mbNo], 0);
end;

procedure TfrmRebuildMonth.FormShow(Sender: TObject);
var
  i: Integer;
begin
  // Fill each combo box
  cbMonth.Properties.Items.Clear;
  for i := 1 to 12 do
  begin
    cbMonth.Properties.Items.Add(FormatSettings.LongMonthNames[i]);
  end;

  cbMonth.ItemIndex := MonthOf(Date) - 1;

  cbYear.Properties.Items.Clear;
  i := YearOf(Date);
  while i >= 1980 do
  begin
    cbYear.Properties.Items.Add(IntToStr(i));
    i := i - 1;
  end;
  cbYear.ItemIndex := 0;

  cbArea.ItemIndex := 0;
end;

function TfrmRebuildMonth.GetYear(): integer;
begin
  Result := StrToInt(cbYear.Text);
end;

function TfrmRebuildMonth.GetMonth(): integer;
begin
  Result := cbMonth.ItemIndex + 1;
end;

function TfrmRebuildMonth.GetArea(): string;
begin
  Result := cbArea.Text;
end;


end.
