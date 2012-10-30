object frmDeclarations: TfrmDeclarations
  Left = 0
  Top = 0
  ClientHeight = 75
  ClientWidth = 278
  Color = clBtnFace
  Font.Charset = DEFAULT_CHARSET
  Font.Color = clWindowText
  Font.Height = -11
  Font.Name = 'Tahoma'
  Font.Style = []
  OldCreateOrder = False
  OnCreate = FormCreate
  PixelsPerInch = 96
  TextHeight = 13
  object dbDefaults: TABSDatabase
    CurrentVersion = '7.05 '
    DatabaseFileName = 'Defaults.abs'
    DatabaseName = 'dbdecDefaults'
    Exclusive = False
    Password = 'sysadm1n'
    HandleShared = True
    MaxConnections = 500
    MultiUser = True
    SessionName = 'Default'
    DisableTempFiles = True
    Left = 88
    Top = 16
  end
  object tPrivateLabel: TABSTable
    CurrentVersion = '7.05 '
    DatabaseName = 'dbdecDefaults'
    InMemory = False
    ReadOnly = False
    TableName = 'PrivateLabel'
    Exclusive = False
    Left = 224
    Top = 24
  end
  object dsPL: TDataSource
    DataSet = tPrivateLabel
    Left = 160
    Top = 16
  end
  object qClearActivePL: TABSQuery
    CurrentVersion = '7.05 '
    DatabaseName = 'dbdecDefaults'
    InMemory = False
    ReadOnly = False
    RequestLive = True
    SQL.Strings = (
      'update PrivateLabel'
      'set Active=False')
    Left = 16
    Top = 16
  end
end
