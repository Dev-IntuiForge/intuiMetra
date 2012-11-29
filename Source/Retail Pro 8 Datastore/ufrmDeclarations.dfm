object frmDeclarations: TfrmDeclarations
  Left = 0
  Top = 0
  ClientHeight = 79
  ClientWidth = 285
  Color = clBtnFace
  Font.Charset = DEFAULT_CHARSET
  Font.Color = clWindowText
  Font.Height = -11
  Font.Name = 'Tahoma'
  Font.Style = []
  OldCreateOrder = False
  OnClose = FormClose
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
  object dsPL: TDataSource
    DataSet = qPvtLabel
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
  object qPvtLabel: TABSQuery
    CurrentVersion = '7.05 '
    DatabaseName = 'dbdecDefaults'
    InMemory = False
    ReadOnly = True
    RequestLive = True
    SQL.Strings = (
      'select * from PrivateLabel')
    Left = 224
    Top = 16
  end
end
