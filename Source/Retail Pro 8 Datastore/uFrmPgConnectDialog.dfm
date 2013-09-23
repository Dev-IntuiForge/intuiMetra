object frmPgConnectDialog: TfrmPgConnectDialog
  Left = 0
  Top = 0
  BorderStyle = bsDialog
  Caption = 'Datastore Postgres Connection Settings'
  ClientHeight = 239
  ClientWidth = 270
  Color = clBtnFace
  Font.Charset = DEFAULT_CHARSET
  Font.Color = clWindowText
  Font.Height = -11
  Font.Name = 'Tahoma'
  Font.Style = []
  OldCreateOrder = False
  Position = poScreenCenter
  OnCreate = FormCreate
  OnShow = FormShow
  PixelsPerInch = 96
  TextHeight = 13
  object btnSave: TcxButton
    Left = 28
    Top = 176
    Width = 89
    Height = 38
    Caption = 'Save'
    ModalResult = 1
    TabOrder = 0
  end
  object btnExit: TcxButton
    Left = 156
    Top = 176
    Width = 89
    Height = 38
    Caption = 'Exit'
    ModalResult = 2
    TabOrder = 1
  end
  object teIPAddress: TcxTextEdit
    Left = 98
    Top = 107
    Properties.OnEditValueChanged = teIPAddressPropertiesEditValueChanged
    TabOrder = 2
    Text = 'teIPAddress'
    Width = 147
  end
  object lblIPAddress: TcxLabel
    Left = 32
    Top = 108
    Caption = 'IP Address:'
    Properties.Alignment.Horz = taRightJustify
    Transparent = True
    AnchorX = 92
  end
  object lblPort: TcxLabel
    Left = 64
    Top = 135
    Caption = 'Port:'
    Properties.Alignment.Horz = taRightJustify
    Transparent = True
    AnchorX = 92
  end
  object sePort: TcxSpinEdit
    Left = 98
    Top = 134
    Properties.AssignedValues.MinValue = True
    Properties.MaxValue = 65535.000000000000000000
    Properties.SpinButtons.Visible = False
    TabOrder = 5
    Value = 65535
    Width = 91
  end
  object lblNewDetails: TcxLabel
    Left = 19
    Top = 60
    Caption = 'Enter new connection details:'
    Transparent = True
  end
  object lblErrorMessage: TcxLabel
    Left = 25
    Top = 20
    Caption = 'Could not connect to the Postgres database.'
    Properties.Alignment.Horz = taCenter
    Transparent = True
    AnchorX = 135
  end
  object cbLocalConnection: TcxCheckBox
    Left = 32
    Top = 82
    Caption = 'Local Connection'
    Properties.OnChange = cbLocalConnectionPropertiesChange
    TabOrder = 8
    Width = 121
  end
end
