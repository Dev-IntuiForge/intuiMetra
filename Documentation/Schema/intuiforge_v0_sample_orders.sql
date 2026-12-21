-- =============================================================================
-- intuiforge v0: SAMPLE purchase and transfer orders as Retail Pro holds them (D83)
-- Run after intuiforge_v0_sample_data.sql (psql, as a superuser or intui_owner).
-- Re-runnable: does nothing if the warehouse AKW already exists. Fictional data.
--
--   AKW Trailhead Warehouse Auckland (NZ01, site type WAREHOUSE, no stock activity)
--   Season AW27 (Autumn/Winter 2027)
--   Orders, loaded as an RP9 agent would (source 2):
--     HAM-PO-1001  drop ship, one store: Hamilton orders boots for itself, partly received
--     AKW-PO-1002  drop ship, three stores: head office orders jackets delivered straight
--                  to Albany, Hamilton and Online; Albany has received its jackets
--     AKW-PO-1003  marked for, three stores: AW27 base layers and packs delivered to the
--                  warehouse, marked for Albany, Hamilton and Online; all received
--     AKW-TO-2001  transfer order from the warehouse distributing AKW-PO-1003 to the
--                  three stores (each allocation linked to its PO allocation); Albany
--                  and Hamilton sent, Online not yet
--     AKW-PO-1004  multi-subsidiary drop ship: vests for Ponsonby (NZ01) and Melbourne
--                  (AU01), each line pulled from its subsidiary; waiting for approval
--   Every line's ordered qty is the sum of its store allocations.
--   Not in the stock audit (no ORDER_PLACED movements), so core.v_order_outstanding
--   doesn't show them; report.order_rows does.
-- =============================================================================
\set ON_ERROR_STOP 1
SELECT EXISTS (SELECT 1 FROM core.site WHERE site_code = 'AKW') AS akw_done \gset
\if :akw_done
\echo 'Sample orders already loaded (AKW exists): nothing to do.'
\quit
\endif

BEGIN;

INSERT INTO core.site (id, site_no, site_code, name, corporation_id, subsidiary_id, country_id, brand_id, region_id, sector_id,
       state_province_id, district_id, site_type_id, site_subtype_id, channel_id, tax_area_id, open_date, city, time_zone,
       cost_method_id, eod_cutoff_local, source_system_id, source_company, source_key)
SELECT core.new_id(), 8, 'AKW', 'Trailhead Warehouse Auckland', corporation_id, subsidiary_id, country_id, brand_id, region_id, sector_id,
       state_province_id, 0, (SELECT id FROM core.site_type WHERE code = 'WAREHOUSE'), 0, channel_id, tax_area_id,
       DATE '2019-01-15', 'Auckland', time_zone, cost_method_id, eod_cutoff_local, 2, '001', 'AKW'
FROM core.site WHERE site_code = 'ALB';

INSERT INTO core.season (code, name, sort_order) VALUES ('AW27', 'Autumn/Winter 2027', 10);

-- Orders: number, type, raising site, ship-to, vendor, date, expected, status, approval, pending, season, reference PO
CREATE TEMP TABLE t_po ON COMMIT DROP AS
SELECT core.new_id() AS doc_id, v.*
FROM (VALUES
  ('HAM-PO-1001', 'PURCHASE_ORDER', 'PO_DROP_SHIP',           'HAM', 'HAM', 'STRIDE', DATE '2026-11-20', DATE '2026-12-10', 'PARTIAL',   'APPROVED', false, NULL,   NULL),
  ('AKW-PO-1002', 'PURCHASE_ORDER', 'PO_DROP_SHIP',           'AKW', NULL,  'ALPINE', DATE '2026-12-01', DATE '2026-12-12', 'PARTIAL',   'APPROVED', false, NULL,   NULL),
  ('AKW-PO-1003', 'PURCHASE_ORDER', 'PO_MARKED_FOR',          'AKW', 'AKW', 'ALPINE', DATE '2026-12-02', DATE '2026-12-14', 'FULFILLED', 'APPROVED', false, 'AW27', NULL),
  ('AKW-TO-2001', 'TRANSFER_ORDER', 'TO_SINGLE_SUB',          'AKW', NULL,  NULL,     DATE '2026-12-15', DATE '2026-12-17', 'PARTIAL',   NULL,       false, 'AW27', 'AKW-PO-1003'),
  ('AKW-PO-1004', 'PURCHASE_ORDER', 'PO_MULTI_SUB_DROP_SHIP', 'AKW', NULL,  'ALPINE', DATE '2026-12-16', DATE '2027-01-20', 'OPEN',      'WAITING',  true,  NULL,   NULL)
) v(doc_no, doc_type, order_type, site, ship_to, vendor, d, expected, ostatus, approval, pending, season, ref_po);

-- Allocations: order, line, style, size, source subsidiary, store, ordered, received or sent
CREATE TEMP TABLE t_alloc ON COMMIT DROP AS
SELECT * FROM (VALUES
  ('HAM-PO-1001', 1, 'SB300', '9',  'NZ01', 'HAM', 4, 4),
  ('HAM-PO-1001', 2, 'SB300', '10', 'NZ01', 'HAM', 4, 2),
  ('AKW-PO-1002', 1, 'RJ100', 'M',  'NZ01', 'ALB', 6, 6), ('AKW-PO-1002', 1, 'RJ100', 'M', 'NZ01', 'HAM', 3, 0), ('AKW-PO-1002', 1, 'RJ100', 'M', 'NZ01', 'WEB', 3, 0),
  ('AKW-PO-1002', 2, 'RJ100', 'L',  'NZ01', 'ALB', 4, 4), ('AKW-PO-1002', 2, 'RJ100', 'L', 'NZ01', 'HAM', 3, 0), ('AKW-PO-1002', 2, 'RJ100', 'L', 'NZ01', 'WEB', 2, 0),
  ('AKW-PO-1003', 1, 'MB200', 'M',  'NZ01', 'ALB', 10, 10), ('AKW-PO-1003', 1, 'MB200', 'M', 'NZ01', 'HAM', 6, 6), ('AKW-PO-1003', 1, 'MB200', 'M', 'NZ01', 'WEB', 4, 4),
  ('AKW-PO-1003', 2, 'MB200', 'L',  'NZ01', 'ALB', 8, 8),   ('AKW-PO-1003', 2, 'MB200', 'L', 'NZ01', 'HAM', 5, 5), ('AKW-PO-1003', 2, 'MB200', 'L', 'NZ01', 'WEB', 3, 3),
  ('AKW-PO-1003', 3, 'TD400', 'OS', 'NZ01', 'ALB', 6, 6),   ('AKW-PO-1003', 3, 'TD400', 'OS', 'NZ01', 'HAM', 4, 4), ('AKW-PO-1003', 3, 'TD400', 'OS', 'NZ01', 'WEB', 2, 2),
  ('AKW-TO-2001', 1, 'MB200', 'M',  'NZ01', 'ALB', 10, 10), ('AKW-TO-2001', 1, 'MB200', 'M', 'NZ01', 'HAM', 6, 6), ('AKW-TO-2001', 1, 'MB200', 'M', 'NZ01', 'WEB', 4, 0),
  ('AKW-TO-2001', 2, 'MB200', 'L',  'NZ01', 'ALB', 8, 8),   ('AKW-TO-2001', 2, 'MB200', 'L', 'NZ01', 'HAM', 5, 5), ('AKW-TO-2001', 2, 'MB200', 'L', 'NZ01', 'WEB', 3, 0),
  ('AKW-TO-2001', 3, 'TD400', 'OS', 'NZ01', 'ALB', 6, 6),   ('AKW-TO-2001', 3, 'TD400', 'OS', 'NZ01', 'HAM', 4, 4), ('AKW-TO-2001', 3, 'TD400', 'OS', 'NZ01', 'WEB', 2, 0),
  ('AKW-PO-1004', 1, 'PV800', 'S',  'NZ01', 'PON', 5, 0),   ('AKW-PO-1004', 1, 'PV800', 'S', 'NZ01', 'MEL', 3, 0),
  ('AKW-PO-1004', 2, 'PV800', 'M',  'AU01', 'PON', 2, 0),   ('AKW-PO-1004', 2, 'PV800', 'M', 'AU01', 'MEL', 4, 0)
) v(doc_no, line_no, style, size, sub, store, ordered, done);

CREATE TEMP TABLE t_line ON COMMIT DROP AS
SELECT core.new_id() AS line_id, p.doc_id, a.doc_no, a.line_no, pv.id AS variant_id, pv.cost, su.id AS sub_id,
       sum(a.ordered) AS ordered, sum(a.done) AS done
FROM t_alloc a JOIN t_po p ON p.doc_no = a.doc_no
JOIN core.style st ON st.style_code = a.style
JOIN core.product_variant pv ON pv.style_id = st.id AND pv.size = a.size
JOIN core.subsidiary su ON su.code = a.sub
GROUP BY p.doc_id, a.doc_no, a.line_no, pv.id, pv.cost, su.id;

INSERT INTO core.order_document (id, document_type_id, document_no, status_id, order_status, order_type_id, site_id, ship_to_site_id,
       bill_to_site_id, vendor_id, employee_id, business_date, occurred_local, expected_date, ship_date, cancel_date, sent_date, activate_date,
       approval_status, approved_by, approved_local, is_pending, season_id, ref_order_id, ref_doc_type, ref_doc_no,
       total_qty, subtotal, subtotal_wt, line_subtotal, line_subtotal_wt, total_cost, source_system_id, source_company, source_key)
SELECT p.doc_id, dt.id, p.doc_no, ds.id, p.ostatus, ot.id, s.id, sh.id,
       CASE WHEN p.doc_type = 'PURCHASE_ORDER' THEN akw.id END, ve.id,
       (SELECT id FROM core.employee WHERE employee_code = 'ALB-E1'),
       p.d, p.d + time '09:30', p.expected, p.expected - 3, p.expected + 30,
       CASE WHEN p.approval = 'APPROVED' THEN p.d + 1 END, CASE WHEN p.doc_type = 'TRANSFER_ORDER' THEN p.d END,
       p.approval, CASE WHEN p.approval = 'APPROVED' THEN (SELECT id FROM core.employee WHERE employee_code = 'ALB-E1') END,
       CASE WHEN p.approval = 'APPROVED' THEN p.d + time '15:00' END, p.pending, sn.id,
       rp.doc_id, CASE WHEN p.ref_po IS NOT NULL THEN 'PO' END, p.ref_po,
       t.q, t.c, round(t.c * 1.15, 2), t.c, round(t.c * 1.15, 2), t.c, 2, '001', p.doc_no
FROM t_po p
JOIN core.document_type dt ON dt.code = p.doc_type
JOIN core.document_status ds ON ds.code = 'POSTED'
JOIN core.order_type ot ON ot.code = p.order_type
JOIN core.site s ON s.site_code = p.site
JOIN core.site akw ON akw.site_code = 'AKW'
LEFT JOIN core.site sh ON sh.site_code = p.ship_to
LEFT JOIN core.vendor ve ON ve.vendor_code = p.vendor
LEFT JOIN core.season sn ON sn.code = p.season
LEFT JOIN t_po rp ON rp.doc_no = p.ref_po
JOIN (SELECT doc_id, sum(ordered) q, sum(ordered * cost) c FROM t_line GROUP BY doc_id) t ON t.doc_id = p.doc_id;

INSERT INTO core.order_document_line (id, document_id, source_system_id, line_no, variant_id, ordered_qty, fulfilled_qty,
       line_cost, expected_date, source_subsidiary_id)
SELECT l.line_id, l.doc_id, 2, l.line_no, l.variant_id, l.ordered, l.done, l.cost, p.expected, l.sub_id
FROM t_line l JOIN t_po p ON p.doc_id = l.doc_id;

INSERT INTO core.order_line_allocation (id, line_id, source_system_id, dest_site_id, ordered_qty, fulfilled_qty)
SELECT core.new_id(), l.line_id, 2, s.id, a.ordered, a.done
FROM t_alloc a JOIN t_line l ON l.doc_no = a.doc_no AND l.line_no = a.line_no
JOIN core.site s ON s.site_code = a.store;

-- The transfer order's allocations come from the marked-for PO's (same line and store).
UPDATE core.order_line_allocation ta SET from_allocation_id = pa.id
FROM t_line tl, t_line pl, core.order_line_allocation pa
WHERE tl.doc_no = 'AKW-TO-2001' AND ta.line_id = tl.line_id
  AND pl.doc_no = 'AKW-PO-1003' AND pl.line_no = tl.line_no AND pa.line_id = pl.line_id AND pa.dest_site_id = ta.dest_site_id;

COMMIT;
\echo 'Sample orders loaded.'
