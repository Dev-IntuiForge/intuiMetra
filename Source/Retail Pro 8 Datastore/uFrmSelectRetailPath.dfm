object frmSelectRetailPath: TfrmSelectRetailPath
  Left = 0
  Top = 0
  BorderStyle = bsDialog
  Caption = 'Select Retail Pro 8 Path'
  ClientHeight = 107
  ClientWidth = 377
  Color = clBtnFace
  Font.Charset = DEFAULT_CHARSET
  Font.Color = clWindowText
  Font.Height = -11
  Font.Name = 'Tahoma'
  Font.Style = []
  OldCreateOrder = False
  Position = poDesktopCenter
  PixelsPerInch = 96
  TextHeight = 13
  object butSelect: TcxButton
    Left = 72
    Top = 74
    Width = 75
    Height = 25
    Caption = 'Select'
    TabOrder = 0
    OnClick = butSelectClick
  end
  object butCancel: TcxButton
    Left = 208
    Top = 74
    Width = 75
    Height = 25
    Caption = 'Cancel'
    ModalResult = 2
    TabOrder = 1
  end
  object shellCBRpro8Path: TcxShellComboBox
    Left = 46
    Top = 31
    Properties.ShowFullPath = sfpAlways
    TabOrder = 2
    Width = 291
  end
  object labelMessage: TcxLabel
    Left = 46
    Top = 8
    Caption = 'Retail Pro 8 path not found. Select a new path:'
    Transparent = True
  end
end
