SELECT t.document_id::text AS document_id,
       t.seq,
       tt.name::text AS tender_type,
       cb.name::text AS card_brand,
       tc.code::text AS tender_currency,
       t.amount::numeric AS tender_amount,
       t.taken::numeric AS tender_taken,
       t.given::numeric AS tender_given,
       t.fc_amount::numeric AS tender_fc_amount
  FROM core.sales_tender AS t
  JOIN core.sales_document AS h ON h.id = t.document_id
  JOIN core.document_type AS dt ON dt.id = h.document_type_id AND dt.doc_class = 'SALES'
  LEFT JOIN core.tender_type AS tt ON tt.id = t.tender_type_id
  LEFT JOIN core.card_brand AS cb ON cb.id = t.card_brand_id
  LEFT JOIN core.currency AS tc ON tc.id = t.currency_id
