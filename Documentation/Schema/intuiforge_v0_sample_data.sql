-- =============================================================================
-- intuiforge v0 — SAMPLE DATA for examining the schema (not production data)
-- Run after intuiforge_v0_draft.sql, in database `intuiforge`, as a role that can
-- SET ROLE intui_owner. Fictional retail group, deterministic (re-runnable on an
-- empty install; hashes, not random()).
--
--   IntuiForge Retail Group  (corporation)
--     NZ01 IF Retail NZ Ltd / AU01 IF Retail Australia Pty   (subsidiaries)
--     Brands: Trailhead Outdoor (chain) with regional variant Trailhead Outdoor Australia
--             (parent_brand_id, D75), Harbour Threads (franchise)
--     Sites:  ALB Albany, HAM Hamilton, WEB Online  — IntuiPOS (source 4)
--             SYD Sydney CBD                         — RP9 agent (source 2)
--             PON Ponsonby, MEL Melbourne            — Prism agent (source 3)
--   2026-11-01 opening balances (COUNT for IntuiPOS sites, OPENING for agents),
--   daily sales to 2026-12-13, receipts 11-09 / 11-23 / 12-07, a count at Albany
--   on 12-05. Daily snapshots to 2026-12-12, so live on hand = snapshot + 12-13.
--
-- Things to look at:
--   * Sydney: RP9's own on hand drifted +1 on 4 items from 12-01 (on_hand_diff in the daily
--     snapshots). Stock balance document SYD-SB-0002 (REBASELINE, 12-13) sets the audit to
--     RP9's figure, so core.v_on_hand shows no difference now.
--   * Agent sites: about 1 in 10 sales arrived a day late (stock_date = business_date + 1).
--     Before that arrives, the snapshot's source figure already includes the sale,
--     so source and audit differ for that day.
--   * One PON sale on 2026-12-10 was re-sent with qty 2 instead of 1. That day is in
--     core.stock_snapshot_dirty. Run
--         SELECT * FROM core.rebuild_stock_audit_snapshots('2026-12-10');
--     to correct the snapshots.
--   * IntuiPOS sales carry a real per-lane hash chain (sha256; no signatures).
--   * core.v_brand_inventory: Trailhead AU inherits Trailhead's items, adds the Sun Shirt,
--     overrides the rain jacket cost and local name, and doesn't range the merino tee.
--     Trailhead's daypack has a Maori style description (brand_style).
--   * Tax: STANDARD code; NZ area 15 %, AU area 10 % (core.site_tax_rate).
--   * Orders (D78): Albany PO placed 11-30 for 10 each of two items, 6 received 12-07
--     (core.v_order_outstanding shows 4 outstanding); Hamilton layaway 12-08, open.
--   * Purchase and transfer orders as Retail Pro holds them (D83: types, header stores, store
--     allocations): run intuiforge_v0_sample_orders.sql after this file.
--   * Prism (PON, MEL) lines are loaded with unrounded doc_line_* values only; the
--     database rounds line_* (D81). Movement money is signed (sales negative);
--     core.v_sales_line shows them positive.
-- =============================================================================
\set ON_ERROR_STOP 1
BEGIN;
SET ROLE intui_owner;

SELECT core.ensure_month_partition('core.stock_movement', DATE '2026-11-01');
SELECT core.ensure_month_partition('core.stock_movement', DATE '2026-12-01');
SELECT core.ensure_month_partition('core.stock_snapshot_daily', DATE '2026-11-01');
SELECT core.ensure_month_partition('core.stock_snapshot_daily', DATE '2026-12-01');

-- 1. Hierarchy and lookups ------------------------------------------------------
INSERT INTO core.corporation (code, name) VALUES ('IFRG', 'IntuiForge Retail Group');
INSERT INTO core.subsidiary (code, name, corporation_id)
SELECT v.code, v.name, c.id FROM core.corporation c,
       (VALUES ('NZ01', 'IF Retail NZ Ltd'), ('AU01', 'IF Retail Australia Pty')) v(code, name)
WHERE c.code = 'IFRG';
INSERT INTO core.country (code, name) VALUES ('NZ', 'New Zealand'), ('AU', 'Australia');
INSERT INTO core.state_province (code, name, country_id)
SELECT v.code, v.name, c.id FROM (VALUES ('AUK','Auckland','NZ'), ('WKO','Waikato','NZ'),
       ('NSW','New South Wales','AU'), ('VIC','Victoria','AU')) v(code, name, cc)
JOIN core.country c ON c.code = v.cc;
INSERT INTO core.brand (code, name, corporation_id)
SELECT v.code, v.name, c.id FROM core.corporation c,
       (VALUES ('TRAIL', 'Trailhead Outdoor'), ('HARB', 'Harbour Threads')) v(code, name)
WHERE c.code = 'IFRG';
INSERT INTO core.brand (code, name, corporation_id, parent_brand_id)
SELECT 'TRAIL-AU', 'Trailhead Outdoor Australia', c.id, b.id FROM core.corporation c, core.brand b
WHERE c.code = 'IFRG' AND b.code = 'TRAIL';
INSERT INTO core.region (code, name, level) VALUES ('NZ-NORTH', 'NZ North', 1), ('AU-EAST', 'AU East', 1);
INSERT INTO core.region (code, name, level, parent_id)
SELECT v.code, v.name, 2, p.id FROM (VALUES ('AKL','Auckland','NZ-NORTH'), ('WKO','Waikato','NZ-NORTH'),
       ('SYD','Sydney','AU-EAST'), ('MEL','Melbourne','AU-EAST')) v(code, name, pc)
JOIN core.region p ON p.code = v.pc;
INSERT INTO core.region (code, name, level, parent_id)
SELECT v.code, v.name, 3, p.id FROM (VALUES ('AKL-NS','North Shore','AKL'), ('AKL-CEN','Central Auckland','AKL')) v(code, name, pc)
JOIN core.region p ON p.code = v.pc;
INSERT INTO core.site_type (code, name, level, parent_id, sort_order)
SELECT v.code, v.name, 2, p.id, v.so FROM (VALUES ('MALL','Mall store',11), ('STREET','Street front',12)) v(code, name, so)
JOIN core.site_type p ON p.code = 'STORE';
INSERT INTO core.tax_code (id, code, name, sort_order) VALUES
    (core.new_id(), 'STANDARD', 'Standard rated', 10), (core.new_id(), 'ZERO', 'Zero rated', 20);
INSERT INTO core.tax_area (id, code, name, country_id)
SELECT core.new_id(), v.code, v.name, c.id FROM (VALUES ('NZ', 'New Zealand GST', 'NZ'), ('AU', 'Australia GST', 'AU')) v(code, name, cc)
JOIN core.country c ON c.code = v.cc;
INSERT INTO core.tax_rate (id, tax_area_id, tax_code_id, tax_level, tax_name, rate, valid_from)
SELECT core.new_id(), a.id, c.id, 1, 'GST', v.rate, DATE '2010-10-01'
FROM (VALUES ('NZ','STANDARD',0.15), ('NZ','ZERO',0), ('AU','STANDARD',0.10), ('AU','ZERO',0)) v(area, code, rate)
JOIN core.tax_area a ON a.code = v.area JOIN core.tax_code c ON c.code = v.code;
INSERT INTO core.price_level (code, name, level_no, sort_order) VALUES
    ('RETAIL', 'Retail', 1, 10), ('STAFF', 'Staff', 2, 20);

-- 2. Sites, identifiers, classifications ----------------------------------------
CREATE TEMP TABLE t_site_def (site_no int, site_code text, name text, sub text, cc text, brand text, region text,
    sector text, state text, district text, stype text, subtype text, channel text, area numeric, open_date date,
    city text, tz text, src int, company text, lanes int, gst text) ON COMMIT DROP;
INSERT INTO t_site_def VALUES
 (1, 'ALB', 'Trailhead Albany',          'NZ01','NZ','TRAIL','NZ-NORTH','AKL','AUK','AKL-NS', 'STORE', 'MALL',  'STORE',  420, '2019-03-01','Auckland', 'Pacific/Auckland', 4, '',      2, 'NZ'),
 (2, 'HAM', 'Trailhead Hamilton',        'NZ01','NZ','TRAIL','NZ-NORTH','WKO','WKO',NULL,     'STORE', 'STREET','STORE',  310, '2021-08-15','Hamilton', 'Pacific/Auckland', 4, '',      1, 'NZ'),
 (3, 'WEB', 'Trailhead Online',          'NZ01','NZ','TRAIL','NZ-NORTH','AKL','AUK',NULL,     'ONLINE', NULL,   'ONLINE', NULL,'2022-02-01','Auckland', 'Pacific/Auckland', 4, '',      1, 'NZ'),
 (7, 'SYD', 'Trailhead Sydney CBD',      'AU01','AU','TRAIL-AU','AU-EAST', 'SYD','NSW',NULL,     'STORE', 'STREET','STORE',  500, '2020-05-01','Sydney',   'Australia/Sydney', 2, '001',   2, 'AU'),
 (5, 'PON', 'Harbour Threads Ponsonby',  'NZ01','NZ','HARB', 'NZ-NORTH','AKL','AUK','AKL-CEN','STORE', 'STREET','STORE',  180, '2018-11-01','Auckland', 'Pacific/Auckland', 3, 'HTSBS', 1, 'NZ'),
 (6, 'MEL', 'Harbour Threads Melbourne', 'AU01','AU','HARB', 'AU-EAST', 'MEL','VIC',NULL,     'OUTLET', NULL,   'STORE',  260, '2023-09-01','Melbourne','Australia/Melbourne',3, 'HTSBS', 1, 'AU');

INSERT INTO core.site (id, site_no, site_code, name, corporation_id, subsidiary_id, country_id, brand_id, region_id,
       sector_id, state_province_id, district_id, site_type_id, site_subtype_id, channel_id, selling_area_m2,
       open_date, comp_from_date, city, time_zone, cost_method_id, eod_cutoff_local, tax_area_id, source_system_id, source_company, source_key)
SELECT core.new_id(), d.site_no, d.site_code, d.name, co.id, su.id, cn.id, b.id, r.id, se.id,
       COALESCE(sp.id, 0), COALESCE(di.id, 0), st.id, COALESCE(sst.id, 0), ch.id, d.area,
       d.open_date, (d.open_date + interval '13 months')::date, d.city, d.tz, 1, time '23:59', ta.id, d.src, d.company, d.site_code
FROM t_site_def d
JOIN core.corporation co ON co.code = 'IFRG'
JOIN core.subsidiary su ON su.code = d.sub
JOIN core.country cn ON cn.code = d.cc
JOIN core.brand b ON b.code = d.brand
JOIN core.region r ON r.code = d.region
JOIN core.region se ON se.code = d.sector
LEFT JOIN core.state_province sp ON sp.code = d.state
LEFT JOIN core.region di ON di.code = d.district
JOIN core.site_type st ON st.code = d.stype
LEFT JOIN core.site_type sst ON sst.code = d.subtype
JOIN core.channel ch ON ch.code = d.channel
JOIN core.tax_area ta ON ta.code = d.gst;

INSERT INTO core.site_identifier (id, site_id, identifier_type_id, source_system_id, source_company, value, valid_from, is_primary)
SELECT core.new_id(), s.id, t.id, v.src, v.company, v.value, DATE '2026-01-01', v.is_primary
FROM (VALUES ('ALB','INTUIPAY_LOCATION_UID', 4, '',      '01JF3Q7ALBANY00000000000A', true),
             ('ALB','GLN',                   NULL, '', '9421900000017',             false),
             ('HAM','INTUIPAY_LOCATION_UID', 4, '',      '01JF3Q7HAMILTON000000000H', true),
             ('WEB','SHOPIFY_LOCATION_ID',   NULL, '', '71234567890',               true),
             ('SYD','SOURCE_STORE_NO',       2, '001',   '7',                         true),
             ('SYD','PAYMENT_MERCHANT_ID',   NULL, '', 'AU-MID-558201',             false),
             ('PON','SOURCE_STORE_CODE',     3, 'HTSBS', 'PON',                       true),
             ('PON','LANDLORD_UNIT',         NULL, '', 'Unit 4, 120 Ponsonby Rd',   false),
             ('MEL','SOURCE_STORE_CODE',     3, 'HTSBS', 'MEL',                       true)
     ) v(site_code, idtype, src, company, value, is_primary)
JOIN core.site s ON s.site_code = v.site_code
JOIN core.site_identifier_type t ON t.code = v.idtype;

INSERT INTO core.classification_set (code, name, applies_to, max_level, description) VALUES
    ('CLUSTER',   'Store cluster',     'SITE',    1, 'Performance grade used for allocation'),
    ('LIFECYCLE', 'Product lifecycle', 'PRODUCT', 1, 'Core range vs seasonal');
INSERT INTO core.classification_member (set_id, code, name, sort_order)
SELECT cs.id, v.code, v.name, v.so FROM (VALUES ('CLUSTER','A','Grade A',1), ('CLUSTER','B','Grade B',2), ('CLUSTER','C','Grade C',3),
       ('LIFECYCLE','CORE','Core range',1), ('LIFECYCLE','SEASONAL','Seasonal',2)) v(setc, code, name, so)
JOIN core.classification_set cs ON cs.code = v.setc;
INSERT INTO core.entity_classification (set_id, entity_id, member_id, valid_from)
SELECT cs.id, s.id, cm.id, DATE '2026-01-01'
FROM (VALUES ('ALB','A'), ('SYD','A'), ('HAM','B'), ('PON','B'), ('WEB','B'), ('MEL','C')) v(site_code, grade)
JOIN core.site s ON s.site_code = v.site_code
JOIN core.classification_set cs ON cs.code = 'CLUSTER'
JOIN core.classification_member cm ON cm.set_id = cs.id AND cm.code = v.grade;

-- 3. People, lanes, vendors, catalogue ------------------------------------------
INSERT INTO core.workstation (id, site_id, site_uid, workstation_code, name, source_system_id, source_company, source_key)
SELECT core.new_id(), s.id, s.site_uid, s.site_code || '-L' || n, s.name || ' lane ' || n, s.source_system_id, s.source_company,
       s.site_code || '-L' || n
FROM core.site s JOIN t_site_def d ON d.site_code = s.site_code, generate_series(1, d.lanes) n;

INSERT INTO core.employee (id, employee_code, name, first_name, last_name, home_site_id, source_system_id, source_company, source_key)
SELECT core.new_id(), s.site_code || '-E' || n, v.fn || ' ' || v.ln, v.fn, v.ln, s.id, s.source_system_id, s.source_company,
       s.site_code || '-E' || n
FROM core.site s
JOIN LATERAL (VALUES (1, CASE s.site_code WHEN 'ALB' THEN 'Aroha' WHEN 'HAM' THEN 'Liam' WHEN 'WEB' THEN 'Web' WHEN 'SYD' THEN 'Chloe' WHEN 'PON' THEN 'Mia' ELSE 'Jack' END, 'Manager'),
                     (2, CASE s.site_code WHEN 'ALB' THEN 'Tane' WHEN 'HAM' THEN 'Ella' WHEN 'WEB' THEN 'Order' WHEN 'SYD' THEN 'Noah' WHEN 'PON' THEN 'Ruby' ELSE 'Isla' END, 'Sales')
             ) v(n, fn, ln) ON true;

INSERT INTO core.vendor (id, vendor_code, name, lead_time_days, source_system_id, source_company, source_key) VALUES
    (core.new_id(), 'ALPINE', 'Alpine Apparel Co',   21, 4, '', 'ALPINE'),
    (core.new_id(), 'STRIDE', 'Stride Footwear Ltd', 28, 4, '', 'STRIDE'),
    (core.new_id(), 'COAST',  'Coastline Textiles',  35, 4, '', 'COAST');

INSERT INTO core.product_category (id, level, code, full_code, name, source_system_id, source_company, source_key)
SELECT core.new_id(), 1, v.code, v.code, v.name, 4, '', v.code
FROM (VALUES ('APP','Apparel'), ('FTW','Footwear'), ('EQP','Equipment')) v(code, name);
INSERT INTO core.product_category (id, level, parent_id, code, full_code, name, source_system_id, source_company, source_key)
SELECT core.new_id(), 2, p.id, v.code, v.pc || '/' || v.code, v.name, 4, '', v.pc || '/' || v.code
FROM (VALUES ('APP','JKT','Jackets'), ('APP','TOP','Tops'), ('FTW','HIK','Hiking boots'), ('EQP','PAK','Packs and bags')) v(pc, code, name)
JOIN core.product_category p ON p.level = 1 AND p.code = v.pc;

CREATE TEMP TABLE t_prod (style text, descr text, cat text, vendor text, sizes text[], price numeric, cost numeric,
    brands text[], lifecycle text) ON COMMIT DROP;
INSERT INTO t_prod VALUES
 ('RJ100', 'Ridgeline Rain Jacket',  'APP/JKT', 'ALPINE', '{S,M,L,XL}', 249, 98,  '{TRAIL}',      'CORE'),
 ('MB200', 'Merino Base Layer Tee',  'APP/TOP', 'ALPINE', '{S,M,L}',     89, 31,  '{TRAIL}',      'CORE'),
 ('SB300', 'Summit Hiking Boot',     'FTW/HIK', 'STRIDE', '{8,9,10,11}',299, 120, '{TRAIL}',      'CORE'),
 ('TD400', 'Trail Daypack 25L',      'EQP/PAK', 'ALPINE', '{OS}',       149, 55,  '{TRAIL}',      'CORE'),
 ('HL500', 'Harbour Linen Shirt',    'APP/TOP', 'COAST',  '{S,M,L}',    129, 42,  '{HARB}',       'SEASONAL'),
 ('HW600', 'Harbour Wool Coat',      'APP/JKT', 'COAST',  '{M,L}',      389, 150, '{HARB}',       'SEASONAL'),
 ('CT700', 'Canvas Tote',            'EQP/PAK', 'COAST',  '{OS}',        49, 14,  '{HARB}',       'CORE'),
 ('PV800', 'Puffer Vest',            'APP/JKT', 'ALPINE', '{S,M,L}',    179, 66,  '{TRAIL,HARB}', 'SEASONAL'),
 ('SS900', 'Sun Shirt UPF50',        'APP/TOP', 'ALPINE', '{S,M,L}',     69, 22,  '{TRAIL-AU}',   'SEASONAL');   -- AU only

INSERT INTO core.style (id, style_code, description1, category_id, vendor_id, source_system_id, source_company, source_key)
SELECT core.new_id(), p.style, p.descr, c.id, v.id, 4, '', p.style
FROM t_prod p JOIN core.product_category c ON c.full_code = p.cat JOIN core.vendor v ON v.vendor_code = p.vendor;

INSERT INTO core.entity_classification (set_id, entity_id, member_id, valid_from)
SELECT cs.id, pr.id, cm.id, DATE '2026-01-01'
FROM t_prod p JOIN core.style pr ON pr.style_code = p.style
JOIN core.classification_set cs ON cs.code = 'LIFECYCLE'
JOIN core.classification_member cm ON cm.set_id = cs.id AND cm.code = p.lifecycle;

INSERT INTO core.product_variant (id, style_id, item_no, upc, sku, description, size, category_id, vendor_id, tax_code_id,
       cost, last_cost, is_inventory, source_system_id, source_company, source_key)
SELECT core.new_id(), pr.id, 1000 + row_number() OVER (ORDER BY p.style, ord), '94210' || lpad((row_number() OVER (ORDER BY p.style, ord))::text, 8, '0'),
       p.style || '-' || sz, p.descr || ' ' || sz, sz, pr.category_id, pr.vendor_id,
       (SELECT id FROM core.tax_code WHERE code = 'STANDARD'), p.cost, p.cost, true, 4, '', p.style || '-' || sz
FROM t_prod p JOIN core.style pr ON pr.style_code = p.style, unnest(p.sizes) WITH ORDINALITY AS u(sz, ord);

INSERT INTO core.product_price (id, variant_id, price_level_id, price, price_incl_tax, source_system_id)
SELECT core.new_id(), v.id, pl.id, round(p.price * f.mult / 1.15, 2), p.price * f.mult, 4
FROM core.product_variant v JOIN core.style pr ON pr.id = v.style_id JOIN t_prod p ON p.style = pr.style_code
JOIN (VALUES ('RETAIL', 1.0), ('STAFF', 0.7)) f(lvl, mult) ON true
JOIN core.price_level pl ON pl.code = f.lvl;

-- 3b. Brand inventories (D75): one row per brand x item it carries (the agent's per-inventory
-- source key); overrides only where the brand differs from the global item.
INSERT INTO core.brand_item (id, brand_id, variant_id, source_system_id, source_company, source_key)
SELECT core.new_id(), b.id, v.id, x.src, x.company, v.sku
FROM t_prod p
JOIN core.style st ON st.style_code = p.style
JOIN core.product_variant v ON v.style_id = st.id
JOIN unnest(p.brands) AS pb(code) ON true
JOIN core.brand b ON b.code = pb.code
JOIN (VALUES ('TRAIL', 4, 'TRAIL'), ('TRAIL-AU', 2, '001'), ('HARB', 3, 'HTSBS')) x(code, src, company) ON x.code = b.code;
-- the RP9 AU subsidiary also holds an INVN_SBS row for each Trailhead item it carries
INSERT INTO core.brand_item (id, brand_id, variant_id, source_system_id, source_company, source_key)
SELECT core.new_id(), au.id, bi.variant_id, 2, '001', v.sku
FROM core.brand_item bi JOIN core.brand t ON t.id = bi.brand_id AND t.code = 'TRAIL'
JOIN core.brand au ON au.code = 'TRAIL-AU'
JOIN core.product_variant v ON v.id = bi.variant_id;
-- AU overrides: rain jacket cost (AUD), a local name, merino tee not ranged in AU
UPDATE core.brand_item bi SET cost = 105, last_cost = 105
FROM core.brand b, core.product_variant v WHERE b.id = bi.brand_id AND b.code = 'TRAIL-AU' AND v.id = bi.variant_id AND v.sku LIKE 'RJ100-%';
UPDATE core.brand_item bi SET description = 'Ridgeline Rain Shell M'
FROM core.brand b, core.product_variant v WHERE b.id = bi.brand_id AND b.code = 'TRAIL-AU' AND v.id = bi.variant_id AND v.sku = 'RJ100-M';
UPDATE core.brand_item bi SET is_in_range = false
FROM core.brand b, core.product_variant v WHERE b.id = bi.brand_id AND b.code = 'TRAIL-AU' AND v.id = bi.variant_id AND v.sku LIKE 'MB200-%';
-- a cleared override: the daypack's AU description was overridden, then cleared (NULL = global again)
UPDATE core.brand_item bi SET description = NULL, extra = '{"note": "description override cleared 2026-12-01"}'
FROM core.brand b, core.product_variant v WHERE b.id = bi.brand_id AND b.code = 'TRAIL-AU' AND v.id = bi.variant_id AND v.sku = 'TD400-OS';
INSERT INTO core.brand_style (brand_id, style_id, description1, language_code)
SELECT b.id, st.id, 'Ridgeline Rain Shell', 'en-AU' FROM core.brand b, core.style st WHERE b.code = 'TRAIL-AU' AND st.style_code = 'RJ100';
INSERT INTO core.brand_style (brand_id, style_id, description2, language_code)
SELECT b.id, st.id, 'Pēke hīkoi 25L', 'mi' FROM core.brand b, core.style st WHERE b.code = 'TRAIL' AND st.style_code = 'TD400';
-- an inventory-level classification set for one brand
INSERT INTO core.classification_set (code, name, applies_to, brand_id, description)
SELECT 'AU_RANGE', 'Trailhead AU range', 'PRODUCT', id, 'Range grouping used only by Trailhead Australia' FROM core.brand WHERE code = 'TRAIL-AU';
INSERT INTO core.classification_member (set_id, code, name) SELECT id, 'SUMMER', 'Summer range' FROM core.classification_set WHERE code = 'AU_RANGE';
INSERT INTO core.entity_classification (set_id, entity_id, member_id, valid_from)
SELECT cs.id, st.id, cm.id, DATE '2026-09-01' FROM core.classification_set cs
JOIN core.classification_member cm ON cm.set_id = cs.id JOIN core.style st ON st.style_code = 'SS900' WHERE cs.code = 'AU_RANGE';

-- 4. Customers (lane lookup, D66) ----------------------------------------------
INSERT INTO core.customer (id, customer_code, first_name, last_name, email, city, country_id, home_site_id, tax_exempt,
       store_credit_balance, store_credit_as_at_local, source_system_id, source_company, source_key)
SELECT core.new_id(), v.code, v.fn, v.ln, lower(v.fn) || '@example.nz', v.city, c.id, s.id, v.taxex, v.credit,
       CASE WHEN v.credit IS NOT NULL THEN TIMESTAMP '2026-12-13 08:00' END, 4, '', v.code
FROM (VALUES ('C1001','Hana','Walker','Auckland','ALB',false, 40.00),
             ('C1002','Sam','Patel','Auckland','ALB',false, NULL),
             ('C1003','Grace','Ngata','Hamilton','HAM',false, 15.50),
             ('C1004','Outdoor Ed Trust','','Hamilton','HAM',true, NULL),
             ('C1005','Leo','Chen','Auckland','WEB',false, NULL)) v(code, fn, ln, city, site, taxex, credit)
JOIN core.country c ON c.code = 'NZ' JOIN core.site s ON s.site_code = v.site;
INSERT INTO core.customer_card (id, customer_id, card_no, card_type)
SELECT core.new_id(), c.id, '6002' || substr(c.customer_code, 2), 'CLUB' FROM core.customer c WHERE c.customer_code <> 'C1004';

-- 5. Range and the stock activity plan -----------------------------------------
CREATE TEMP TABLE t_range ON COMMIT DROP AS
SELECT s.id AS site_id, s.site_uid, s.site_code, s.source_system_id AS src, s.source_company AS company,
       s.corporation_id, s.subsidiary_id, s.brand_id, s.country_id, s.region_id, s.sector_id,
       d.lanes, bi.tax_code_id, core.site_tax_rate(s.id, bi.tax_code_id, DATE '2026-12-01') AS rate,
       v.id AS variant_id, v.style_id, v.item_no, v.upc, v.sku, v.size, bi.cost,
       c2.id AS cat2_id, c2.code AS cat2_code, c1.id AS cat1_id, c1.code AS cat1_code,
       bi.vendor_id, ve.vendor_code, p.price AS price_wt,
       (SELECT e.id FROM core.employee e WHERE e.home_site_id = s.id ORDER BY e.employee_code LIMIT 1) AS manager_id
FROM core.site s
JOIN t_site_def d ON d.site_code = s.site_code
JOIN core.v_brand_inventory bi ON bi.brand_id = s.brand_id AND bi.is_active
JOIN core.product_variant v ON v.id = bi.variant_id
JOIN core.style st ON st.id = v.style_id
JOIN t_prod p ON p.style = st.style_code
JOIN core.product_category c2 ON c2.id = bi.category_id
JOIN core.product_category c1 ON c1.id = c2.parent_id
JOIN core.vendor ve ON ve.id = bi.vendor_id;

-- one row per future movement line
CREATE TEMP TABLE t_act (
    kind text, site_id text, variant_id text, business_date date, stock_date date, qty numeric,
    lane int, h bigint) ON COMMIT DROP;

-- opening (count for IntuiPOS, opening balance for agents)
INSERT INTO t_act
SELECT 'OPEN', r.site_id, r.variant_id, DATE '2026-11-01', DATE '2026-11-01',
       8 + abs(hashtext(r.site_code || r.sku)) % 13 - CASE WHEN r.site_code = 'WEB' THEN 4 ELSE 0 END, 1, 0
FROM t_range r;

-- sales
INSERT INTO t_act
SELECT 'SALE', r.site_id, r.variant_id, d::date,
       CASE WHEN r.src <> 4 AND x.h % 10 = 0 AND d < DATE '2026-12-13' THEN d::date + 1 ELSE d::date END,
       -(CASE WHEN x.h % 23 = 0 THEN 2 ELSE 1 END), 1 + (x.h / 7) % r.lanes, x.h
FROM t_range r, generate_series(DATE '2026-11-02', DATE '2026-12-13', interval '1 day') d,
     LATERAL (SELECT abs(hashtext(r.site_code || r.sku || d::date::text))::bigint AS h) x
WHERE x.h % (CASE WHEN r.site_code = 'WEB' THEN 11 WHEN extract(isodow FROM d) >= 6 THEN 4 ELSE 6 END) = 0;

-- receipts every other Monday
INSERT INTO t_act
SELECT 'RECV', r.site_id, r.variant_id, d, d, 6, 1, 0
FROM t_range r, (VALUES (DATE '2026-11-09'), (DATE '2026-11-23'), (DATE '2026-12-07')) v(d)
WHERE abs(hashtext(r.site_code || r.sku || d::text)) % 3 <> 0;

-- count at Albany on 2026-12-05: first two jackets are one short
INSERT INTO t_act
SELECT 'COUNT', r.site_id, r.variant_id, DATE '2026-12-05', DATE '2026-12-05', -1, 1, 0
FROM (SELECT * FROM t_range WHERE site_code = 'ALB' AND cat2_code = 'JKT' ORDER BY item_no LIMIT 2) r;

-- 6. Documents -----------------------------------------------------------------
CREATE TEMP TABLE t_doc ON COMMIT DROP AS
SELECT core.new_id() AS doc_id, a.kind, a.site_id, a.business_date, min(a.stock_date) AS stock_date, a.lane,
       row_number() OVER (PARTITION BY a.site_id, CASE WHEN a.kind IN ('OPEN','COUNT') THEN 'SB' ELSE a.kind END
                          ORDER BY a.business_date, a.lane, bool_or(a.stock_date <> a.business_date)) AS seq_in_site,
       min(a.h) AS h
FROM t_act a GROUP BY a.kind, a.site_id, a.business_date, a.lane, (a.kind = 'SALE' AND a.stock_date <> a.business_date);
-- (a late-polled sale gets its own document: the whole document arrived late)

CREATE TEMP TABLE t_line ON COMMIT DROP AS
SELECT core.new_id() AS line_id, d.doc_id, a.*, r.site_code, r.src, r.company, r.rate,
       row_number() OVER (PARTITION BY d.doc_id ORDER BY r.item_no) AS line_no,
       r.price_wt, r.cost,
       round(r.price_wt / (1 + r.rate), 2) AS price_ex,
       abs(a.qty) * r.price_wt AS ext_wt,
       round(abs(a.qty) * r.price_wt / (1 + r.rate), 2) AS ext_ex,
       abs(a.qty) * r.price_wt / (1 + r.rate) AS ext_raw,          -- unrounded, as a source document holds it
       r.manager_id
FROM t_act a JOIN t_range r ON r.site_id = a.site_id AND r.variant_id = a.variant_id
JOIN t_doc d ON d.site_id = a.site_id AND d.kind = a.kind AND d.business_date = a.business_date AND d.lane = a.lane
            AND (d.kind <> 'SALE' OR (d.stock_date = d.business_date) = (a.stock_date = a.business_date));

CREATE TEMP TABLE t_ws ON COMMIT DROP AS
SELECT w.id AS ws_id, w.site_id, substr(w.workstation_code, length(w.workstation_code))::int AS lane FROM core.workstation w;

-- sales
INSERT INTO core.sales_document (id, document_type_id, document_no, status_id, site_id, site_uid, workstation_id,
       business_date, occurred_local, posted_local, source_received_local, stock_date, customer_id, cashier_id, employee_id,
       price_level_id, subtotal, subtotal_wt, line_subtotal, line_subtotal_wt, total_tax, total, total_wt, item_count,
       tender_total, source_system_id, source_company, source_key)
SELECT d.doc_id, dt.id, s.site_code || '-' || d.lane || '-' || lpad(d.seq_in_site::text, 6, '0'), ds.id, s.id, s.site_uid, w.ws_id,
       d.business_date, d.business_date + time '09:00' + (d.h % 480) * interval '1 minute',
       d.business_date + time '09:00' + (d.h % 480) * interval '1 minute',
       d.stock_date + time '09:05' + (d.h % 480) * interval '1 minute', d.stock_date,
       CASE WHEN s.source_system_id = 4 AND d.h % 5 = 0 THEN
            (SELECT c.id FROM core.customer c ORDER BY c.customer_code OFFSET (d.h % 5) LIMIT 1) END,
       (SELECT e.id FROM core.employee e WHERE e.home_site_id = s.id ORDER BY e.employee_code OFFSET (d.h % 2) LIMIT 1),
       (SELECT e.id FROM core.employee e WHERE e.home_site_id = s.id ORDER BY e.employee_code OFFSET (d.h % 2) LIMIT 1),
       pl.id, t.ex, t.wt, t.ex, t.wt, t.wt - t.ex, t.wt, t.wt, t.items, t.wt,
       s.source_system_id, s.source_company, s.site_code || '-' || d.lane || '-' || lpad(d.seq_in_site::text, 6, '0')
FROM t_doc d JOIN core.site s ON s.id = d.site_id
JOIN t_ws w ON w.site_id = d.site_id AND w.lane = d.lane
JOIN core.document_type dt ON dt.code = 'SALE'
JOIN core.document_status ds ON ds.code = 'POSTED'
JOIN core.price_level pl ON pl.code = 'RETAIL'
JOIN (SELECT doc_id, sum(ext_ex) ex, sum(ext_wt) wt, sum(abs(qty)) items FROM t_line GROUP BY doc_id) t ON t.doc_id = d.doc_id
WHERE d.kind = 'SALE';

INSERT INTO core.sales_document_line (id, document_id, source_system_id, line_no, line_kind, variant_id, description, line_qty,
       doc_line_qty, line_orig_price, line_orig_price_wt, line_price, line_price_wt, line_ext_orig_price, line_ext_orig_price_wt,
       line_ext_price, line_ext_price_wt, line_ext_tax, line_cost, line_ext_cost, line_ext_margin, tax_code_id,
       doc_line_ext_orig_price, doc_line_ext_orig_price_wt, doc_line_ext_price, doc_line_ext_price_wt, doc_line_ext_tax,
       doc_line_ext_margin, employee_id)
SELECT l.line_id, l.doc_id, l.src, l.line_no, 'ITEM', l.variant_id, v.description, -l.qty, -l.qty,
       l.price_ex, l.price_wt, l.price_ex, l.price_wt,
       CASE WHEN l.src <> 3 THEN l.ext_ex END, CASE WHEN l.src <> 3 THEN l.ext_wt END,
       CASE WHEN l.src <> 3 THEN l.ext_ex END, CASE WHEN l.src <> 3 THEN l.ext_wt END,
       CASE WHEN l.src <> 3 THEN l.ext_wt - l.ext_ex END,
       l.cost, l.cost * abs(l.qty), CASE WHEN l.src <> 3 THEN l.ext_ex - l.cost * abs(l.qty) END, r.tax_code_id,
       l.ext_raw, l.ext_wt, l.ext_raw, l.ext_wt, l.ext_wt - l.ext_raw, l.ext_raw - l.cost * abs(l.qty),
       sd.cashier_id
FROM t_line l JOIN core.product_variant v ON v.id = l.variant_id
JOIN t_range r ON r.site_id = l.site_id AND r.variant_id = l.variant_id
JOIN core.sales_document sd ON sd.id = l.doc_id
WHERE l.kind = 'SALE';

INSERT INTO core.sales_tender (id, document_id, source_system_id, seq, tender_type_id, amount, taken, card_last4)
SELECT core.new_id(), sd.id, sd.source_system_id, 1, tt.id, sd.subtotal_wt, sd.subtotal_wt,
       CASE WHEN tt.code <> 'CASH' THEN lpad((abs(hashtext(sd.id)) % 10000)::text, 4, '0') END
FROM core.sales_document sd
JOIN core.tender_type tt ON tt.code = (ARRAY['CASH','CREDIT_CARD','DEBIT_CARD'])[1 + abs(hashtext(sd.id)) % 3];

-- receipts
INSERT INTO core.receipt_document (id, document_type_id, document_no, status_id, site_id, site_uid, business_date, occurred_local,
       posted_local, stock_date, arrived_date, subtotal, subtotal_wt, line_subtotal, line_subtotal_wt, total_tax, total, total_wt,
       total_qty, employee_id, source_system_id, source_company, source_key)
SELECT d.doc_id, dt.id, s.site_code || '-RV-' || lpad(d.seq_in_site::text, 4, '0'), ds.id, s.id, s.site_uid, d.business_date,
       d.business_date + time '10:30', d.business_date + time '11:00', d.stock_date, d.business_date,
       t.ex, t.wt, t.ex, t.wt, t.wt - t.ex, t.ex, t.wt, t.qty,
       (SELECT e.id FROM core.employee e WHERE e.home_site_id = s.id ORDER BY e.employee_code LIMIT 1),
       s.source_system_id, s.source_company, s.site_code || '-RV-' || lpad(d.seq_in_site::text, 4, '0')
FROM t_doc d JOIN core.site s ON s.id = d.site_id
JOIN core.document_type dt ON dt.code = 'RECEIPT'
JOIN core.document_status ds ON ds.code = 'POSTED'
JOIN (SELECT doc_id, sum(cost * qty) ex, sum(round(cost * qty * (1 + rate), 2)) wt, sum(qty) qty FROM t_line GROUP BY doc_id) t ON t.doc_id = d.doc_id
WHERE d.kind = 'RECV';

INSERT INTO core.receipt_document_line (id, document_id, source_system_id, line_no, variant_id, line_qty, doc_line_qty,
       line_cost, line_ext_cost, line_ext_tax, line_ext_cost_wt, tax_code_id)
SELECT l.line_id, l.doc_id, l.src, l.line_no, l.variant_id, l.qty, l.qty, l.cost, l.cost * l.qty,
       round(l.cost * l.qty * (1 + l.rate), 2) - l.cost * l.qty, round(l.cost * l.qty * (1 + l.rate), 2), r.tax_code_id
FROM t_line l JOIN t_range r ON r.site_id = l.site_id AND r.variant_id = l.variant_id
WHERE l.kind = 'RECV';

-- stock balance documents: opening (agents) / initial count (IntuiPOS), and the Albany count
INSERT INTO core.stock_balance_document (id, document_type_id, document_no, status_id, mode, site_id, site_uid, business_date,
       occurred_local, posted_local, stock_date, scope, notes, employee_id, line_count, net_qty_change,
       source_system_id, source_company, source_key)
SELECT d.doc_id, dt.id, s.site_code || '-SB-' || lpad(d.seq_in_site::text, 4, '0'), ds.id,
       CASE WHEN d.kind = 'COUNT' OR s.source_system_id = 4 THEN 'COUNT' ELSE 'OPENING' END,
       s.id, s.site_uid, d.business_date, d.business_date + time '07:30', d.business_date + time '08:00', d.stock_date,
       CASE WHEN d.kind = 'COUNT' THEN '{"categories": ["APP/JKT"]}'::jsonb ELSE '{"all": true}'::jsonb END,
       CASE WHEN d.kind = 'COUNT' THEN 'Cycle count: jackets'
            WHEN s.source_system_id = 4 THEN 'Initial stock take before go-live'
            ELSE 'Opening balance from product on hand at first load' END,
       (SELECT e.id FROM core.employee e WHERE e.home_site_id = s.id ORDER BY e.employee_code LIMIT 1),
       t.n, t.q, s.source_system_id, s.source_company, s.site_code || '-SB-' || lpad(d.seq_in_site::text, 4, '0')
FROM t_doc d JOIN core.site s ON s.id = d.site_id
JOIN core.document_type dt ON dt.code = 'STOCK_BALANCE'
JOIN core.document_status ds ON ds.code = 'POSTED'
JOIN (SELECT doc_id, count(*) n, sum(qty) q FROM t_line GROUP BY doc_id) t ON t.doc_id = d.doc_id
WHERE d.kind IN ('OPEN', 'COUNT');

INSERT INTO core.stock_balance_document_line (id, document_id, source_system_id, line_no, variant_id, before_qty, target_qty, line_cost)
SELECT l.line_id, l.doc_id, l.src, l.line_no, l.variant_id, b.before_q, b.before_q + l.qty, l.cost
FROM t_line l
JOIN LATERAL (SELECT COALESCE(sum(a.qty), 0) AS before_q FROM t_act a
              WHERE a.site_id = l.site_id AND a.variant_id = l.variant_id AND a.stock_date < l.stock_date
                 OR (a.site_id = l.site_id AND a.variant_id = l.variant_id AND a.stock_date = l.stock_date
                     AND a.kind = 'SALE' AND l.kind = 'COUNT')) b ON true
WHERE l.kind IN ('OPEN', 'COUNT');

-- 7. Stock audit -----------------------------------------------------------------
INSERT INTO core.stock_movement (id, stock_date, site_stock_date, source_system_id, movement_type_id, document_type_id, doc_class,
       document_id, document_line_id, document_no, line_no, business_date, occurred_local, corporation_id, subsidiary_id,
       brand_id, country_id, region_id, sector_id, site_id, site_code, workstation_id, variant_id, style_id, upc, sku,
       category_l1_id, category_l1_code, category_l2_id, category_l2_code, vendor_id, vendor_code, customer_id,
       employee_id, cashier_id, qty, doc_line_qty, line_cost, line_ext_cost,
       line_ext_price, line_ext_price_wt, line_ext_tax, line_ext_margin,
       doc_line_ext_price, doc_line_ext_price_wt, doc_line_ext_tax, doc_line_ext_margin, tax_code_id, tax_rate)
SELECT core.new_id(), l.stock_date, l.stock_date, l.src, mt.id, dt.id, dt.doc_class, l.doc_id, l.line_id, dn.document_no, l.line_no,
       l.business_date, dn.occurred_local, r.corporation_id, r.subsidiary_id, r.brand_id, r.country_id, r.region_id,
       r.sector_id, r.site_id, r.site_code, dn.workstation_id, r.variant_id, r.style_id, r.upc, r.sku,
       r.cat1_id, r.cat1_code, r.cat2_id, r.cat2_code, r.vendor_id, r.vendor_code, dn.customer_id,
       COALESCE(dn.employee_id, r.manager_id), dn.cashier_id,
       l.qty, l.qty, l.cost, l.cost * l.qty,
       -- signed like qty (D79): a sale is negative. Prism rows leave line_* to the database (D81).
       CASE WHEN l.kind <> 'SALE' THEN 0 WHEN l.src <> 3 THEN -l.ext_ex END,
       CASE WHEN l.kind <> 'SALE' THEN 0 WHEN l.src <> 3 THEN -l.ext_wt END,
       CASE WHEN l.kind <> 'SALE' THEN 0 WHEN l.src <> 3 THEN -(l.ext_wt - l.ext_ex) END,
       CASE WHEN l.kind = 'SALE' AND l.src <> 3 THEN -(l.ext_ex - l.cost * abs(l.qty)) END,
       CASE WHEN l.kind = 'SALE' THEN -l.ext_raw END, CASE WHEN l.kind = 'SALE' THEN -l.ext_wt END,
       CASE WHEN l.kind = 'SALE' THEN -(l.ext_wt - l.ext_raw) END, CASE WHEN l.kind = 'SALE' THEN -(l.ext_raw - l.cost * abs(l.qty)) END,
       r.tax_code_id, r.rate
FROM t_line l
JOIN t_range r ON r.site_id = l.site_id AND r.variant_id = l.variant_id
JOIN core.movement_type mt ON mt.code = CASE l.kind WHEN 'SALE' THEN 'SALE' WHEN 'RECV' THEN 'RECEIPT'
                                       WHEN 'COUNT' THEN 'COUNT_ADJUSTMENT'
                                       ELSE CASE WHEN l.src = 4 THEN 'COUNT_ADJUSTMENT' ELSE 'OPENING_BALANCE' END END
JOIN core.document_type dt ON dt.code = CASE l.kind WHEN 'SALE' THEN 'SALE' WHEN 'RECV' THEN 'RECEIPT' ELSE 'STOCK_BALANCE' END
JOIN (SELECT id, document_no, occurred_local, workstation_id, customer_id, cashier_id, employee_id FROM core.sales_document
      UNION ALL SELECT id, document_no, occurred_local, workstation_id, NULL, NULL, employee_id FROM core.receipt_document
      UNION ALL SELECT id, document_no, occurred_local, workstation_id, NULL, NULL, employee_id FROM core.stock_balance_document) dn
     ON dn.id = l.doc_id;

-- 7b. Orders in the stock audit (D78): an Albany PO partly received, a Hamilton layaway
CREATE TEMP TABLE t_ord ON COMMIT DROP AS
SELECT core.new_id() AS doc_id, 'PO'::text AS kind, s.id AS site_id, DATE '2026-11-30' AS d, NULL::text AS customer_id,
       ot.id AS order_type_id, 'PURCHASE_ORDER'::text AS doc_type, 'ALB-PO-0001'::text AS doc_no
FROM core.site s, core.order_type ot WHERE s.site_code = 'ALB' AND ot.code = 'STANDARD'
UNION ALL
SELECT core.new_id(), 'SO', s.id, DATE '2026-12-08', (SELECT id FROM core.customer WHERE customer_code = 'C1003'),
       ot.id, 'SALES_ORDER', 'HAM-SO-0001'
FROM core.site s, core.order_type ot WHERE s.site_code = 'HAM' AND ot.code = 'LAYAWAY';

CREATE TEMP TABLE t_ordline ON COMMIT DROP AS
SELECT core.new_id() AS line_id, o.doc_id, o.kind, x.variant_id, x.line_no, x.ordered, x.fulfilled, x.receipt_line_id
FROM t_ord o
JOIN LATERAL (
    SELECT l.variant_id, l.line_no, 10::numeric AS ordered, l.qty AS fulfilled, l.line_id AS receipt_line_id
    FROM t_line l
    WHERE o.kind = 'PO' AND l.kind = 'RECV' AND l.site_id = o.site_id AND l.business_date = DATE '2026-12-07' AND l.line_no <= 2
    UNION ALL
    SELECT r.variant_id, 1, 1, 0, NULL
    FROM (SELECT variant_id FROM t_range WHERE site_id = o.site_id ORDER BY sku LIMIT 1) r
    WHERE o.kind = 'SO') x ON true;

INSERT INTO core.order_document (id, document_type_id, document_no, status_id, order_status, order_type_id, site_id, site_uid,
       vendor_id, customer_id, employee_id, business_date, occurred_local, expected_date, total_qty,
       subtotal, subtotal_wt, line_subtotal, line_subtotal_wt, total_cost, source_system_id, source_company, source_key)
SELECT o.doc_id, dt.id, o.doc_no, ds.id, CASE o.kind WHEN 'PO' THEN 'PARTIAL' ELSE 'OPEN' END, o.order_type_id, s.id, s.site_uid,
       CASE WHEN o.kind = 'PO' THEN (SELECT r.vendor_id FROM t_ordline ol JOIN t_range r ON r.site_id = o.site_id AND r.variant_id = ol.variant_id
                                     WHERE ol.doc_id = o.doc_id ORDER BY ol.line_no LIMIT 1) END,
       o.customer_id, (SELECT e.id FROM core.employee e WHERE e.home_site_id = s.id ORDER BY e.employee_code LIMIT 1),
       o.d, o.d + time '10:00', o.d + 7, t.q, t.ex, t.wt, t.ex, t.wt, t.c, 4, '', o.doc_no
FROM t_ord o JOIN core.site s ON s.id = o.site_id
JOIN core.document_type dt ON dt.code = o.doc_type
JOIN core.document_status ds ON ds.code = 'POSTED'
JOIN (SELECT ol.doc_id, sum(ol.ordered) q, sum(round(ol.ordered * r.price_wt / (1 + r.rate), 2)) ex,
             sum(ol.ordered * r.price_wt) wt, sum(ol.ordered * r.cost) c
      FROM t_ordline ol JOIN t_ord o2 ON o2.doc_id = ol.doc_id
      JOIN t_range r ON r.site_id = o2.site_id AND r.variant_id = ol.variant_id GROUP BY ol.doc_id) t ON t.doc_id = o.doc_id;

INSERT INTO core.order_document_line (id, document_id, source_system_id, line_no, variant_id, ordered_qty, fulfilled_qty,
       line_cost, line_price, line_price_wt)
SELECT ol.line_id, ol.doc_id, 4, ol.line_no, ol.variant_id, ol.ordered, ol.fulfilled, r.cost,
       round(r.price_wt / (1 + r.rate), 2), r.price_wt
FROM t_ordline ol JOIN t_ord o ON o.doc_id = ol.doc_id JOIN t_range r ON r.site_id = o.site_id AND r.variant_id = ol.variant_id;

-- order placed: qty 0, order_qty + ordered
INSERT INTO core.stock_movement (id, stock_date, site_stock_date, source_system_id, movement_type_id, document_type_id, doc_class,
       document_id, document_line_id, document_no, line_no, business_date, occurred_local, corporation_id, subsidiary_id,
       brand_id, country_id, region_id, sector_id, site_id, site_code, variant_id, style_id, upc, sku,
       category_l1_id, category_l1_code, category_l2_id, category_l2_code, vendor_id, vendor_code, customer_id, employee_id,
       qty, doc_line_qty, line_cost, order_qty, order_type_id, order_document_id, order_line_id, tax_code_id, tax_rate)
SELECT core.new_id(), o.d, o.d, 4, mt.id, dt.id, 'ORDER', o.doc_id, ol.line_id, o.doc_no, ol.line_no, o.d, o.d + time '10:00',
       r.corporation_id, r.subsidiary_id, r.brand_id, r.country_id, r.region_id, r.sector_id, r.site_id, r.site_code,
       r.variant_id, r.style_id, r.upc, r.sku, r.cat1_id, r.cat1_code, r.cat2_id, r.cat2_code, r.vendor_id, r.vendor_code,
       o.customer_id, r.manager_id, 0, ol.ordered, r.cost, ol.ordered, o.order_type_id, o.doc_id, ol.line_id, r.tax_code_id, r.rate
FROM t_ordline ol JOIN t_ord o ON o.doc_id = ol.doc_id
JOIN t_range r ON r.site_id = o.site_id AND r.variant_id = ol.variant_id
JOIN core.movement_type mt ON mt.code = 'ORDER_PLACED'
JOIN core.document_type dt ON dt.code = o.doc_type;

-- the 12-07 receipt fulfils the PO lines: same row carries qty + and order_qty -
UPDATE core.stock_movement m SET order_qty = -ol.fulfilled, order_line_id = ol.line_id, order_document_id = ol.doc_id,
       order_type_id = o.order_type_id
FROM t_ordline ol JOIN t_ord o ON o.doc_id = ol.doc_id
WHERE ol.receipt_line_id IS NOT NULL AND m.document_line_id = ol.receipt_line_id;

-- 8. Daily snapshots to 2026-12-12 (what the daily routine and agents would have written)
CREATE TEMP TABLE t_day ON COMMIT DROP AS
SELECT r.site_id, r.variant_id, d::date AS day,
       COALESCE((SELECT sum(qty) FROM t_act a WHERE a.site_id = r.site_id AND a.variant_id = r.variant_id AND a.stock_date = d::date), 0) AS net_stock,
       COALESCE((SELECT sum(qty) FROM t_act a WHERE a.site_id = r.site_id AND a.variant_id = r.variant_id AND a.business_date = d::date), 0) AS net_business,
       COALESCE((SELECT -sum(qty) FROM t_act a WHERE a.site_id = r.site_id AND a.variant_id = r.variant_id AND a.stock_date = d::date AND a.kind = 'SALE'), 0) AS sold,
       COALESCE((SELECT sum(qty) FROM t_act a WHERE a.site_id = r.site_id AND a.variant_id = r.variant_id AND a.stock_date = d::date AND a.kind = 'RECV'), 0) AS recv,
       COALESCE((SELECT sum(qty) FROM t_act a WHERE a.site_id = r.site_id AND a.variant_id = r.variant_id AND a.stock_date = d::date AND a.kind IN ('OPEN','COUNT')), 0) AS adj
FROM t_range r, generate_series(DATE '2026-11-01', DATE '2026-12-12', interval '1 day') d;

INSERT INTO core.stock_snapshot_daily (snapshot_date, site_id, variant_id, source_system_id, corporation_id, subsidiary_id,
       brand_id, country_id, region_id, sector_id, style_id, category_l1_id, vendor_id, source_on_hand_qty, audit_on_hand_qty,
       unit_cost, ext_cost, retail_price_incl_tax, sold_qty, received_qty, adjusted_qty)
SELECT x.day, r.site_id, r.variant_id, r.src, r.corporation_id, r.subsidiary_id, r.brand_id, r.country_id, r.region_id,
       r.sector_id, r.style_id, r.cat1_id, r.vendor_id,
       CASE WHEN r.src <> 4 THEN x.src_oh + CASE WHEN r.site_code = 'SYD' AND x.day >= DATE '2026-12-01'
                                                  AND abs(hashtext(r.sku)) % 5 = 0 THEN 1 ELSE 0 END END,
       x.audit_oh, r.cost, r.cost * x.audit_oh, r.price_wt, x.sold, x.recv, x.adj
FROM (SELECT t.*, sum(net_stock) OVER w AS audit_oh, sum(net_business) OVER w AS src_oh
      FROM t_day t WINDOW w AS (PARTITION BY site_id, variant_id ORDER BY day)) x
JOIN t_range r ON r.site_id = x.site_id AND r.variant_id = x.variant_id
WHERE x.audit_oh <> 0 OR x.sold <> 0 OR x.recv <> 0 OR x.adj <> 0;

INSERT INTO core.site_snapshot_state (site_id, last_snapshot_date, last_verified_date)
SELECT id, DATE '2026-12-12', DATE '2026-12-06' FROM core.site;

-- product figures now (agent sites): business-date on hand, plus the Sydney drift
INSERT INTO core.stock_position (site_id, variant_id, source_system_id, source_on_hand_qty, unit_cost, retail_price_incl_tax, source_modified_local)
SELECT r.site_id, r.variant_id, r.src,
       (SELECT sum(qty) FROM t_act a WHERE a.site_id = r.site_id AND a.variant_id = r.variant_id)
         + CASE WHEN r.site_code = 'SYD' AND abs(hashtext(r.sku)) % 5 = 0 THEN 1 ELSE 0 END,
       r.cost, r.price_wt, TIMESTAMP '2026-12-13 12:00'
FROM t_range r WHERE r.src <> 4;

-- 9. A re-sent edited document: PON sale on 2026-12-10, qty 1 -> 2, keeps its stock_date (D13)
WITH pick AS (
    SELECT l.id AS line_id, l.document_id FROM core.sales_document_line l
    JOIN core.sales_document d ON d.id = l.document_id
    JOIN core.site s ON s.id = d.site_id
    WHERE s.site_code = 'PON' AND d.stock_date = DATE '2026-12-10' AND l.line_qty = 1
    ORDER BY d.document_no, l.line_no LIMIT 1),
upd_line AS (
    -- Prism re-sent unrounded values only: the database re-rounds line_* (D81 update rule)
    UPDATE core.sales_document_line l SET line_qty = 2, doc_line_qty = 2, line_ext_cost = l.line_ext_cost * 2,
           doc_line_ext_price = l.doc_line_ext_price * 2,
           doc_line_ext_price_wt = l.doc_line_ext_price_wt * 2, doc_line_ext_tax = l.doc_line_ext_tax * 2,
           doc_line_ext_margin = l.doc_line_ext_margin * 2, doc_line_ext_orig_price = l.doc_line_ext_orig_price * 2,
           doc_line_ext_orig_price_wt = l.doc_line_ext_orig_price_wt * 2, extra = '{"resent_edit": "qty 1 -> 2 on 2026-12-13"}'
    FROM pick WHERE l.id = pick.line_id RETURNING l.id),
upd_mov AS (
    UPDATE core.stock_movement m SET qty = -2, doc_line_qty = -2, line_ext_cost = m.line_ext_cost * 2,
           doc_line_ext_price = m.doc_line_ext_price * 2, doc_line_ext_price_wt = m.doc_line_ext_price_wt * 2,
           doc_line_ext_tax = m.doc_line_ext_tax * 2, doc_line_ext_margin = m.doc_line_ext_margin * 2
    FROM pick WHERE m.document_line_id = pick.line_id AND m.stock_date = DATE '2026-12-10' RETURNING m.site_id)
INSERT INTO core.stock_snapshot_dirty (site_id, stock_date, reason)
SELECT DISTINCT site_id, DATE '2026-12-10', 'RESENT_DOCUMENT' FROM upd_mov;

-- the product's own figure already reflects the edit (Prism re-sent it)
UPDATE core.stock_position p SET source_on_hand_qty = p.source_on_hand_qty - 1, source_modified_local = TIMESTAMP '2026-12-13 10:15'
FROM core.sales_document_line l JOIN core.sales_document d ON d.id = l.document_id
WHERE l.extra ? 'resent_edit' AND p.site_id = d.site_id AND p.variant_id = l.variant_id;

UPDATE core.sales_document d SET subtotal = t.ex, subtotal_wt = t.wt, line_subtotal = t.ex, line_subtotal_wt = t.wt,
       total_tax = t.wt - t.ex, total = t.wt, total_wt = t.wt, item_count = t.q, tender_total = t.wt,
       source_modified_local = TIMESTAMP '2026-12-13 10:15'
FROM (SELECT document_id, sum(line_ext_price) ex, sum(line_ext_price_wt) wt, sum(line_qty) q FROM core.sales_document_line
      GROUP BY document_id) t
WHERE t.document_id = d.id AND d.id IN (SELECT document_id FROM core.sales_document_line WHERE extra ? 'resent_edit');
UPDATE core.sales_tender t SET amount = d.subtotal_wt, taken = d.subtotal_wt
FROM core.sales_document d WHERE d.id = t.document_id AND t.amount <> d.subtotal_wt;

-- 9b. Sydney re-baseline (stock balance document, REBASELINE, R8.1 item 6): the weekly
-- reconciliation found RP9's own on hand drifting from the audit on hand. The audit is set
-- to RP9's figure with BALANCE_ADJUSTMENT movements; no earlier movement is edited. The
-- daily snapshots before 12-13 keep their on_hand_diff as history.
CREATE TEMP TABLE t_rb ON COMMIT DROP AS
SELECT core.new_id() AS line_id, row_number() OVER (ORDER BY v.sku) AS line_no,
       o.site_id, o.variant_id, o.audit_on_hand_qty AS before_qty, o.source_on_hand_qty AS target_qty,
       bi.cost, bi.tax_code_id, bi.vendor_id, bi.category_id, v.style_id, v.upc, v.sku
FROM core.v_on_hand o
JOIN core.site s ON s.id = o.site_id AND s.site_code = 'SYD'
JOIN core.v_brand_inventory bi ON bi.brand_id = s.brand_id AND bi.variant_id = o.variant_id
JOIN core.product_variant v ON v.id = o.variant_id
WHERE o.on_hand_diff <> 0;

CREATE TEMP TABLE t_rb_doc ON COMMIT DROP AS
SELECT core.new_id() AS doc_id, s.*,
       (SELECT e.id FROM core.employee e WHERE e.home_site_id = s.id ORDER BY e.employee_code LIMIT 1) AS manager_id
FROM core.site s WHERE s.site_code = 'SYD';

INSERT INTO core.stock_balance_document (id, document_type_id, document_no, status_id, mode, site_id, site_uid, business_date,
       occurred_local, posted_local, stock_date, scope, notes, employee_id, line_count, net_qty_change,
       source_system_id, source_company, source_key)
SELECT d.doc_id, dt.id, 'SYD-SB-0002', ds.id, 'REBASELINE', d.id, d.site_uid, DATE '2026-12-13',
       TIMESTAMP '2026-12-13 14:00', TIMESTAMP '2026-12-13 14:05', DATE '2026-12-13',
       '{"all": true, "only_differences": true}'::jsonb,
       'Re-baseline audit on hand to RP9 on hand (drift found by reconciliation)', d.manager_id,
       (SELECT count(*) FROM t_rb), (SELECT sum(target_qty - before_qty) FROM t_rb),
       d.source_system_id, d.source_company, 'SYD-SB-0002'
FROM t_rb_doc d
JOIN core.document_type dt ON dt.code = 'STOCK_BALANCE'
JOIN core.document_status ds ON ds.code = 'POSTED';

INSERT INTO core.stock_balance_document_line (id, document_id, source_system_id, line_no, variant_id, before_qty, target_qty, line_cost)
SELECT r.line_id, d.doc_id, d.source_system_id, r.line_no, r.variant_id, r.before_qty, r.target_qty, r.cost
FROM t_rb r, t_rb_doc d;

INSERT INTO core.stock_movement (id, stock_date, site_stock_date, source_system_id, movement_type_id, document_type_id, doc_class,
       document_id, document_line_id, document_no, line_no, business_date, occurred_local, corporation_id, subsidiary_id,
       brand_id, country_id, region_id, sector_id, site_id, site_code, variant_id, style_id, upc, sku,
       category_l1_id, category_l1_code, category_l2_id, category_l2_code, vendor_id, vendor_code, employee_id,
       qty, doc_line_qty, line_cost, line_ext_cost, line_ext_price, line_ext_price_wt, line_ext_tax, tax_code_id, tax_rate)
SELECT core.new_id(), DATE '2026-12-13', DATE '2026-12-13', d.source_system_id, mt.id, dt.id, 'STOCK_BALANCE',
       d.doc_id, r.line_id, 'SYD-SB-0002', r.line_no, DATE '2026-12-13', TIMESTAMP '2026-12-13 14:00',
       d.corporation_id, d.subsidiary_id, d.brand_id, d.country_id, d.region_id, d.sector_id, d.id, d.site_code,
       r.variant_id, r.style_id, r.upc, r.sku, c1.id, c1.code, c2.id, c2.code, r.vendor_id, ve.vendor_code, d.manager_id,
       r.target_qty - r.before_qty, r.target_qty - r.before_qty, r.cost, r.cost * (r.target_qty - r.before_qty), 0, 0, 0,
       r.tax_code_id, core.site_tax_rate(d.id, r.tax_code_id, DATE '2026-12-13')
FROM t_rb r CROSS JOIN t_rb_doc d
JOIN core.movement_type mt ON mt.code = 'BALANCE_ADJUSTMENT'
JOIN core.document_type dt ON dt.code = 'STOCK_BALANCE'
JOIN core.product_category c2 ON c2.id = r.category_id
JOIN core.product_category c1 ON c1.id = c2.parent_id
JOIN core.vendor ve ON ve.id = r.vendor_id;

-- 10. IntuiPOS lane hash chains and receipts at the store server (D63, R8.1 item 10)
DO $$
DECLARE r record; prev bytea; cur_ws text := ''; n bigint;
BEGIN
    FOR r IN SELECT d.id, d.workstation_id, d.stock_date FROM core.sales_document d
             WHERE d.source_system_id = 4 ORDER BY d.workstation_id, d.occurred_local, d.id
    LOOP
        IF r.workstation_id IS DISTINCT FROM cur_ws THEN
            cur_ws := r.workstation_id; prev := '\x'::bytea; n := 0;
        END IF;
        n := n + 1;
        prev := sha256(prev || convert_to(r.id || ':' || n, 'UTF8'));
        UPDATE core.sales_document SET workstation_seq = n, chain_hash = prev WHERE id = r.id;
        INSERT INTO sync.document_receipt (document_id, document_type_id, workstation_id, workstation_seq, chain_hash,
               received_local, committed_local, stock_date)
        SELECT r.id, document_type_id, r.workstation_id, n, prev, occurred_local + interval '2 seconds',
               occurred_local + interval '3 seconds', r.stock_date
        FROM core.sales_document WHERE id = r.id;
    END LOOP;
END $$;
INSERT INTO sync.workstation_chain (workstation_id, last_seq, last_chain_hash, last_received_local)
SELECT DISTINCT ON (workstation_id) workstation_id, workstation_seq, chain_hash, received_local
FROM sync.document_receipt ORDER BY workstation_id, workstation_seq DESC;
INSERT INTO sync.replication_cursor (upstream, stream, last_change_seq, updated_local) VALUES
    ('POA-IFRG', 'catalogue',   (SELECT max(change_seq) FROM core.product_variant), TIMESTAMP '2026-12-13 06:00'),
    ('POA-IFRG', 'prices',      (SELECT max(change_seq) FROM core.product_price),   TIMESTAMP '2026-12-13 06:00'),
    ('POA-IFRG', 'customers',   (SELECT max(change_seq) FROM core.customer),        TIMESTAMP '2026-12-13 06:00'),
    ('POA-IFRG', 'definitions', 0,                                                  TIMESTAMP '2026-12-13 06:00');

-- 11. Agents, runs ---------------------------------------------------------------
INSERT INTO sync.agent (id, source_system_id, name, host_name, tier, agent_version, contract_version) VALUES
    (core.new_id(), 2, 'RP9 Sydney',             'SYD-SRV01', 'STORE', '1.0.0.12', '1.0'),
    (core.new_id(), 3, 'Prism Harbour Threads',  'HT-PRISM',  'POA',   '1.0.0.12', '1.0');
INSERT INTO sync.sync_run (id, agent_id, run_kind, started_local, finished_local, status, batches, rows_inserted, rows_updated, rows_unchanged)
SELECT core.new_id(), a.id, CASE WHEN extract(hour FROM t) = 23 THEN 'EOD_POLL' ELSE 'POLL' END, t, t + interval '40 seconds',
       'SUCCEEDED', 3, 20 + abs(hashtext(a.name || t::text)) % 60, abs(hashtext(t::text)) % 10, 500
FROM sync.agent a, generate_series(TIMESTAMP '2026-12-11 08:00', TIMESTAMP '2026-12-13 12:00', interval '4 hours') t;
INSERT INTO sync.snapshot_run (id, site_id, run_kind, snapshot_date, cutoff_local, started_local, finished_local, status, rows_written)
SELECT core.new_id(), s.site_id, 'DAILY', s.snapshot_date, s.snapshot_date + time '23:59',
       s.snapshot_date + interval '1 day 00:05', s.snapshot_date + interval '1 day 00:06', 'SUCCEEDED', count(*)
FROM core.stock_snapshot_daily s GROUP BY s.site_id, s.snapshot_date;
INSERT INTO sync.snapshot_run (id, site_id, run_kind, snapshot_date, from_date, started_local, finished_local, status, rows_changed, message)
SELECT core.new_id(), id, 'RECONCILE_WEEKLY', DATE '2026-12-06', DATE '2026-11-30', TIMESTAMP '2026-12-07 02:00',
       TIMESTAMP '2026-12-07 02:01', 'SUCCEEDED', 0, 'No differences' FROM core.site;

-- 12. IntuiMetra definitions -------------------------------------------------------
INSERT INTO metra.user_group (id, code, name, description) VALUES
    (core.new_id(), 'STORE', 'Store logins', 'Site logins for the Viewer');
INSERT INTO metra.app_user (id, login_name, display_name, access_level, site_id, brand_id)
SELECT core.new_id(), v.login, v.disp, v.lvl, s.id, b.id
FROM (VALUES ('admin', 'Head office admin', 'ADMIN', NULL, NULL),
             ('trail_buyer', 'Trailhead buyer', 'DESIGNER', NULL, 'TRAIL'),
             ('Albany', 'Albany store', 'VIEWER', 'ALB', NULL),
             ('Albany_Manager', 'Albany manager', 'VIEWER', 'ALB', NULL)) v(login, disp, lvl, site, brand)
LEFT JOIN core.site s ON s.site_code = v.site LEFT JOIN core.brand b ON b.code = v.brand;
INSERT INTO metra.user_group_member (user_group_id, app_user_id)
SELECT g.id, u.id FROM metra.user_group g, metra.app_user u WHERE g.code = 'STORE' AND u.login_name LIKE 'Albany%';
INSERT INTO metra.data_source (id, code, name, description, sql_text) VALUES
    (core.new_id(), 'SOH_BY_SITE', 'Stock on hand by site', 'Live on hand: product and audit figures',
     'SELECT s.site_code, s.name AS site_name, v.item_no, v.description, o.source_on_hand_qty, o.audit_on_hand_qty, o.on_hand_qty, o.on_hand_diff
FROM core.v_on_hand o JOIN core.site s ON s.id = o.site_id JOIN core.product_variant v ON v.id = o.variant_id'),
    (core.new_id(), 'SALES_DAILY', 'Daily sales by site', 'Sales from the stock audit by business date',
     'SELECT s.business_date, s.site_code, s.category_l1_code, sum(s.units) AS units, sum(s.net_sales) AS net_sales
FROM core.v_sales_line s
GROUP BY 1, 2, 3');
INSERT INTO metra.dashboard (id, code, name, description, owner_type, owner_brand_id)
SELECT core.new_id(), 'TRAIL_STOCK', 'Trailhead stock and sales', 'Owned by the Trailhead brand', 'BRAND', b.id
FROM core.brand b WHERE b.code = 'TRAIL';
INSERT INTO metra.dashboard (id, code, name, description) VALUES
    (core.new_id(), 'GROUP_SALES', 'Group sales', 'Public dashboard');
INSERT INTO metra.dashboard_data_source (dashboard_id, data_source_id, alias)
SELECT d.id, s.id, s.code FROM metra.dashboard d, metra.data_source s;

COMMIT;
