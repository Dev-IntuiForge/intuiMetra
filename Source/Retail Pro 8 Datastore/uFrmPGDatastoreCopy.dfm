object frmPGDatastoreCopy: TfrmPGDatastoreCopy
  Left = 0
  Top = 0
  Caption = 'frmPGDatastoreCopy'
  ClientHeight = 175
  ClientWidth = 200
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
  object UniLoader: TUniLoader
    Connection = frmDatastore.UniConnection
    OnPutData = UniLoaderPutData
    Left = 24
    Top = 16
  end
end
