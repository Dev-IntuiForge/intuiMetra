SELECT l.document_id::text AS document_id,
       l.line_no,
       l.line_kind::text AS line_kind,
       vc.sku,
       vc.upc,
       vc.item_description,
       vc.style_code,
       vc.style_description,
       vc.attribute,
       vc.size,
       vc.category_l1_name,
       vc.category_l2_name,
       vc.category_l3_name,
       vc.vendor_code,
       vc.vendor_name,
       l.description::text AS line_description,
       l.kit_role::text AS kit_role,
       pl.line_no AS package_line_no,
       pv.sku AS package_sku,
       pv.item_description AS package_description,
       le.employee_code::text AS sales_person_code,
       dr.code::text AS discount_reason,
       rr.code::text AS return_reason,
       l.line_qty::numeric AS units,
       l.line_price::numeric AS unit_price,
       l.line_price_wt::numeric AS unit_price_wt,
       l.line_ext_orig_price::numeric AS original_sales,
       l.line_ext_discount::numeric AS line_discount,
       l.line_ext_price::numeric AS net_sales,
       l.line_ext_tax::numeric AS line_tax,
       l.line_ext_price_wt::numeric AS gross_sales,
       l.line_ext_cost::numeric AS cost,
       l.line_ext_margin::numeric AS margin
  FROM core.sales_document_line AS l
  LEFT JOIN core.v_variant_context AS vc ON vc.variant_id = l.variant_id
  LEFT JOIN core.sales_document_line AS pl ON pl.id = l.parent_line_id AND pl.kit_role = 'PACKAGE'
  LEFT JOIN core.v_variant_context AS pv ON pv.variant_id = pl.variant_id
  LEFT JOIN core.employee AS le ON le.id = l.employee_id
  LEFT JOIN core.reason_code AS dr ON dr.id = l.discount_reason_id
  LEFT JOIN core.reason_code AS rr ON rr.id = l.return_reason_id
 WHERE l.counts_as_sale
