SELECT h.id::text AS document_id,
       h.document_no::text AS document_no,
       dt.code::text AS document_type,
       ds.code::text AS document_status,
       h.business_date,
       h.business_time,
       s.site_code,
       s.site_name,
       s.brand_name,
       s.region_name,
       s.country_name,
       h.till_code::text AS till_code,
       ca.employee_code::text AS cashier_code,
       ca.name::text AS cashier_name,
       em.employee_code::text AS employee_code,
       em.name::text AS employee_name,
       cu.customer_code::text AS customer_code,
       COALESCE(NULLIF(cu.company_name::text, ''), NULLIF(TRIM(concat_ws(' ', cu.first_name, cu.last_name)), '')) AS customer_name,
       cur.code::text AS currency_code,
       h.item_count::numeric AS item_count,
       h.subtotal::numeric AS subtotal,
       h.total_discount_wt::numeric AS discount,
       h.total_tax::numeric AS tax,
       h.fee_wt::numeric AS fee,
       h.shipping_wt::numeric AS shipping,
       h.rounding::numeric AS rounding,
       h.total_wt::numeric AS total,
       h.tender_total::numeric AS tender_total,
       h.loaded_local::timestamp AS loaded_local
  FROM core.sales_document AS h
  JOIN core.document_type AS dt ON dt.id = h.document_type_id AND dt.doc_class = 'SALES'
  JOIN core.v_site_context AS s ON s.site_id = h.site_id
  LEFT JOIN core.document_status AS ds ON ds.id = h.status_id
  LEFT JOIN core.employee AS ca ON ca.id = h.cashier_id
  LEFT JOIN core.employee AS em ON em.id = h.employee_id
  LEFT JOIN core.customer AS cu ON cu.id = h.customer_id
  LEFT JOIN core.currency AS cur ON cur.id = h.currency_id
