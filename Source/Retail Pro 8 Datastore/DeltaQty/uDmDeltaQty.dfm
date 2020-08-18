object dmDeltaQty: TdmDeltaQty
  OldCreateOrder = False
  Height = 103
  Width = 626
  object sqlCreateInvnDailyQtyTable: TUniSQL
    Connection = frmDatastore.UniConnection
    SQL.Strings = (
      'CREATE TABLE rp8datastore.dsInvnDailyQty'
      '('
      '  dailyqtydate date,'
      '  postdatetime timestamp without time zone,'
      '  doclastedit timestamp without time zone,'
      '  subid bigint,'
      '  storeno bigint,'
      '  itemsid bigint,'
      '  itemsid_alpha character varying(20),'
      '  itemnum bigint,'
      '  qtyonhand real,'
      '  cost real,'
      '  vndrlistcst real,'
      '  "pl1p$" real,'
      '  "pl2p$" real,'
      '  "pl3p$" real,'
      '  "pl4p$" real,'
      '  "pl5p$" real,'
      '  "pl6p$" real,'
      '  "pl7p$" real,'
      '  "pl8p$" real,'
      '  "pl9p$" real,'
      '  "pl10p$" real,'
      '  "pl1p$t$" real,'
      '  "pl2p$t$" real,'
      '  "pl3p$t$" real,'
      '  "pl4p$t$" real,'
      '  "pl5p$t$" real,'
      '  "pl6p$t$" real,'
      '  "pl7p$t$" real,'
      '  "pl8p$t$" real,'
      '  "pl9p$t$" real,'
      '  "pl10p$t$" real,'
      '  riqlastedit TIMESTAMP WITH TIME ZONE,'
      
        '  CONSTRAINT "pkdsInvnDailyQty" PRIMARY KEY (dailyqtydate, items' +
        'id, subid, storeno)'
      ')'
      'WITH ('
      '  OIDS=FALSE'
      ');')
    Left = 72
    Top = 32
  end
  object qInvnDailyQty: TUniQuery
    Connection = frmDatastore.UniConnection
    SQL.Strings = (
      'SELECT '
      '  *'
      'FROM'
      '  rp8datastore.dsinvndailyqty'
      'WHERE'
      '  dailyqtydate = :dailyqtydate'
      '  AND subid = :subid')
    Left = 192
    Top = 32
    ParamData = <
      item
        DataType = ftDate
        Name = 'dailyqtydate'
        Value = nil
      end
      item
        DataType = ftInteger
        Name = 'subid'
        Value = nil
      end>
  end
  object sqlDeleteInvnDailyQty: TUniSQL
    Connection = frmDatastore.UniConnection
    SQL.Strings = (
      'DELETE FROM rp8datastore.dsinvndailyqty'
      'WHERE '
      '  dailyqtydate >= :PruneFromDate'
      '  AND dailyqtyDate <= :PruneToDate;')
    Left = 296
    Top = 32
    ParamData = <
      item
        DataType = ftUnknown
        Name = 'PruneFromDate'
        Value = nil
      end
      item
        DataType = ftUnknown
        Name = 'PruneToDate'
        Value = nil
      end>
  end
  object qStores: TUniQuery
    Connection = frmDatastore.UniConnection
    SQL.Strings = (
      'SELECT '
      '  * '
      'FROM '
      '  rp8datastore.stores '
      'WHERE '
      '  subid = :subid'
      '  AND storeno >= 0'
      '  AND storeno <= 239')
    Left = 400
    Top = 32
    ParamData = <
      item
        DataType = ftUnknown
        Name = 'subid'
        Value = nil
      end>
  end
  object qInvnDailyQtyLastEdit: TUniQuery
    Connection = frmDatastore.UniConnection
    SQL.Strings = (
      'SELECT '
      '  dsinvndailyqty.subid, '
      '  dsinvndailyqty.itemsid, '
      '  max(dsinvndailyqty.doclastedit) doclastedit '
      'FROM '
      '  rp8datastore.dsinvndailyqty '
      'WHERE'
      '  dsinvndailyqty.subid = :subid'
      'GROUP BY '
      '  dsinvndailyqty.subid,'
      '  dsinvndailyqty.itemsid')
    Left = 480
    Top = 32
    ParamData = <
      item
        DataType = ftUnknown
        Name = 'subid'
        Value = nil
      end>
  end
end
