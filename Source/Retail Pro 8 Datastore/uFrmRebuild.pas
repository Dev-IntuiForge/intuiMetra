unit uFrmRebuild;

interface

uses
  uFrmDatastore,
  Windows, Messages, SysUtils, Variants, Classes, Graphics, Controls, Forms,
  Dialogs, DALoader, UniLoader;

type
  TfrmRebuild = class(TForm)
    UniLoader: TUniLoader;
  private
    { Private declarations }
  public
    { Public declarations }
  end;

var
  frmRebuild: TfrmRebuild;

implementation

{$R *.dfm}

end.
