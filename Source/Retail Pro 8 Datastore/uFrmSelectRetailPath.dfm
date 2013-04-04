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
  object siLangLinked_frmSelectRetailPath: TsiLangLinked
    Version = '6.5.5'
    StringsTypes.Strings = (
      'TIB_STRINGLIST'
      'TSTRINGLIST')
    UseDefaultLanguage = True
    StoreAsUTF8 = True
    NumOfLanguages = 6
    LangDispatcher = frmDatastore.siLangDispatcher1
    LangDelim = 1
    LangNames.Strings = (
      'Native'
      'English'
      'English_Alt'
      'Spanish'
      'French'
      'German')
    Language = 'Native'
    CommonContainer = frmDatastore.siLang_frmDatastore
    ExcludedProperties.Strings = (
      'Category'
      'SecondaryShortCuts'
      'HelpKeyword'
      'InitialDir'
      'HelpKeyword'
      'ActivePage'
      'ImeName'
      'DefaultExt'
      'FileName'
      'FieldName'
      'PickList'
      'DisplayFormat'
      'EditMask'
      'KeyList'
      'LookupDisplayFields'
      'DropDownSpecRow'
      'TableName'
      'DatabaseName'
      'IndexName'
      'MasterFields'
      'SQL'
      'DeleteSQL'
      'UpdateSQL'
      'ModifySQL'
      'KeyFields'
      'LookupKeyFields'
      'LookupResultField'
      'DataField'
      'KeyField'
      'ListField')
    Left = 176
    Top = 56
    TranslationData = {
      73007400430061007000740069006F006E0073005F0055006E00690063006F00
      640065000D000A0073007400480069006E00740073005F0055006E0069006300
      6F00640065000D000A007300740044006900730070006C00610079004C006100
      620065006C0073005F0055006E00690063006F00640065000D000A0073007400
      46006F006E00740073005F0055006E00690063006F00640065000D000A007300
      74004D0075006C00740069004C0069006E00650073005F0055006E0069006300
      6F00640065000D000A007300740053007400720069006E00670073005F005500
      6E00690063006F00640065000D000A00730074004F0074006800650072005300
      7400720069006E00670073005F0055006E00690063006F00640065000D000A00
      7300740043006F006C006C0065006300740069006F006E0073005F0055006E00
      690063006F00640065000D000A00730074004300680061007200530065007400
      73005F0055006E00690063006F00640065000D000A00}
  end
end
