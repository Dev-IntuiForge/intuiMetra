-- IntuiMetra.Loader: staged agent rows -> core, a block at a time. Set-based and re-runnable.
-- The loader stages the whole run in the temp table incoming, numbered in blocks of one entity and at most
-- --block records, then runs the sections below. Each block is one transaction: a document's hash, lines and
-- movements are committed together or not at all, so an interrupted run is finished by the next one.
--   every block   block, the entity's own section and, for documents, replace, <entity>.movements and post
--   once          check and months (before any document), asns (after the orders), finish (last)
-- A block may only touch its own documents. Anything that reads a whole table belongs in finish, or loading
-- slows down as the data grows.
-- A row whose content hash hasn't changed is left alone. Changed documents replace their lines.
-- Only rows of the run's own source system are ever touched. {src} is its src_* schema.

--## setup
CREATE TEMP TABLE counts (entity text, inserted bigint, updated bigint, unchanged bigint, seq serial);
CREATE TEMP TABLE season_key (key text, code text);
CREATE TEMP TABLE unknown_item (n bigint);
CREATE TEMP TABLE seen_position (site_id text, variant_id text, company text, site_key text, on_hand numeric, cost numeric);
-- The movements of the block being loaded, and the ones they replace.
CREATE TEMP TABLE replaced (document_id text, site_id text, stock_date date, corporation_id int, subsidiary_id int, brand_id int, country_id int, region_id int, sector_id int) ON COMMIT DELETE ROWS;
CREATE TEMP TABLE new_movement (document_id text, line_id text, side text, movement_type text, document_type_id int, document_no text, line_no int, business_date date, occurred_local timestamp,
    stock_date date, site_id text, counterpart_site_id text, workstation_id text, variant_id text, customer_id text, employee_id text, cashier_id text, price_level_id int, tax_code_id text,
    qty numeric, doc_line_qty numeric, line_cost numeric, doc_line_cost numeric, line_ext_cost numeric, doc_line_ext_cost numeric, line_orig_price numeric, doc_line_orig_price numeric, line_orig_price_wt numeric, doc_line_orig_price_wt numeric,
    line_ext_orig_price numeric, doc_line_ext_orig_price numeric, line_ext_orig_price_wt numeric, doc_line_ext_orig_price_wt numeric, line_ext_discount numeric, doc_line_ext_discount numeric,
    line_ext_discount_wt numeric, doc_line_ext_discount_wt numeric, line_ext_price numeric, doc_line_ext_price numeric, line_ext_price_wt numeric, doc_line_ext_price_wt numeric,
    line_ext_tax numeric, line_ext_margin numeric, doc_line_ext_margin numeric) ON COMMIT DELETE ROWS;

--## block
CREATE TEMP TABLE staged ON COMMIT DROP AS
SELECT entity, coalesce(company, '') AS company, key, data, sha256(convert_to(data::text, 'UTF8')) AS hash FROM incoming WHERE block = current_setting('loader.block')::int;
CREATE UNIQUE INDEX ON staged (entity, company, key);
ANALYZE staged;
CREATE TEMP TABLE site_key ON COMMIT DROP AS
SELECT i.source_company::text AS company, i.value::text AS key, i.site_id FROM core.site_identifier i
JOIN core.site_identifier_type t ON t.id = i.identifier_type_id AND t.code = 'SOURCE_STORE_NO' WHERE i.source_system_id = current_setting('loader.source')::int AND i.valid_to IS NULL;
CREATE UNIQUE INDEX ON site_key (company, key);

--## season
INSERT INTO season_key SELECT s.key, s.data->>'code' FROM staged s;
WITH x AS (
    INSERT INTO core.season (code, name, start_date, end_date)
    SELECT s.data->>'code', coalesce(s.data->>'name', s.data->>'code'), (s.data->>'start_date')::date, (s.data->>'end_date')::date FROM staged s WHERE s.entity = 'season'
    ON CONFLICT (code) DO UPDATE SET name = EXCLUDED.name, start_date = EXCLUDED.start_date, end_date = EXCLUDED.end_date, row_version = season.row_version + 1
    WHERE (season.name, season.start_date, season.end_date) IS DISTINCT FROM (EXCLUDED.name, EXCLUDED.start_date, EXCLUDED.end_date) RETURNING xmax = 0 AS added)
INSERT INTO counts SELECT 'season', count(*) FILTER (WHERE added), count(*) FILTER (WHERE NOT added), (SELECT count(*) FROM staged WHERE entity = 'season') - count(*) FROM x;

--## subsidiary
WITH x AS (
    INSERT INTO core.subsidiary (code, name) SELECT s.company, s.data->>'name' FROM staged s WHERE s.entity = 'subsidiary'
    ON CONFLICT (code) DO UPDATE SET name = EXCLUDED.name, row_version = subsidiary.row_version + 1 WHERE subsidiary.name <> EXCLUDED.name RETURNING xmax = 0 AS added)
INSERT INTO counts SELECT 'subsidiary', count(*) FILTER (WHERE added), count(*) FILTER (WHERE NOT added), (SELECT count(*) FROM staged WHERE entity = 'subsidiary') - count(*) FROM x;

--## site
-- Sites: found through their source identifier (D69), so an admin can merge or rename them ---------
WITH u AS (
    UPDATE core.site c SET site_no = (s.data->>'site_no')::smallint, site_code = s.data->>'site_code', name = s.data->>'name',
           subsidiary_id = (SELECT id FROM core.subsidiary WHERE code = s.company),
           address1 = s.data->>'address1', address2 = s.data->>'address2', address3 = s.data->>'address3', postcode = s.data->>'postcode', phone = s.data->>'phone',
           is_active = coalesce((s.data->>'is_active')::numeric, 0) <> 0, source_modified_local = (s.data->>'source_modified')::timestamp, loaded_local = localtimestamp(0),
           last_run_id = current_setting('loader.run'), row_hash = s.hash, row_version = c.row_version + 1
    FROM staged s JOIN site_key k ON k.company = s.company AND k.key = s.key
    WHERE s.entity = 'site' AND c.id = k.site_id AND c.source_system_id = current_setting('loader.source')::int AND c.row_hash IS DISTINCT FROM s.hash RETURNING 1),
n AS (
    INSERT INTO core.site (id, site_no, site_code, name, subsidiary_id, site_type_id, channel_id, address1, address2, address3, postcode, phone, is_active,
                           source_system_id, source_company, source_key, source_modified_local, last_run_id, row_hash)
    SELECT core.new_id(), (s.data->>'site_no')::smallint, s.data->>'site_code', s.data->>'name', (SELECT id FROM core.subsidiary WHERE code = s.company),
           (SELECT id FROM core.site_type WHERE code = CASE WHEN coalesce((s.data->>'is_web')::numeric, 0) <> 0 THEN 'ONLINE' ELSE 'STORE' END),
           (SELECT id FROM core.channel WHERE code = CASE WHEN coalesce((s.data->>'is_web')::numeric, 0) <> 0 THEN 'ONLINE' ELSE 'STORE' END),
           s.data->>'address1', s.data->>'address2', s.data->>'address3', s.data->>'postcode', s.data->>'phone', coalesce((s.data->>'is_active')::numeric, 0) <> 0,
           current_setting('loader.source')::int, s.company, s.key, (s.data->>'source_modified')::timestamp, current_setting('loader.run'), s.hash
    FROM staged s WHERE s.entity = 'site' AND NOT EXISTS (SELECT 1 FROM site_key k WHERE k.company = s.company AND k.key = s.key)
    RETURNING id, source_company, source_key),
i AS (
    INSERT INTO core.site_identifier (id, site_id, identifier_type_id, source_system_id, source_company, value, is_primary)
    SELECT core.new_id(), n.id, t.id, current_setting('loader.source')::int, n.source_company, n.source_key, true FROM n, core.site_identifier_type t WHERE t.code = 'SOURCE_STORE_NO' RETURNING source_company, value, site_id),
k AS (INSERT INTO site_key SELECT source_company, value, site_id FROM i RETURNING 1)
INSERT INTO counts SELECT 'site', (SELECT count(*) FROM k), (SELECT count(*) FROM u), (SELECT count(*) FROM staged WHERE entity = 'site') - (SELECT count(*) FROM k) - (SELECT count(*) FROM u);

--## employee
WITH x AS (
    INSERT INTO core.employee AS c (id, source_system_id, source_company, source_key, last_run_id, row_hash, employee_code, name, is_active, source_modified_local)
    SELECT core.new_id(), current_setting('loader.source')::int, s.company, s.key, current_setting('loader.run'), s.hash,
           s.data->>'employee_code',
           s.data->>'name',
           coalesce((s.data->>'is_active')::numeric, 0) <> 0,
           (s.data->>'source_modified')::timestamp
    FROM staged s WHERE s.entity = 'employee'
    ON CONFLICT (source_system_id, source_company, source_key) DO UPDATE SET
           employee_code = EXCLUDED.employee_code, name = EXCLUDED.name, is_active = EXCLUDED.is_active, source_modified_local = EXCLUDED.source_modified_local,
           last_run_id = EXCLUDED.last_run_id, row_hash = EXCLUDED.row_hash, loaded_local = localtimestamp(0), row_version = c.row_version + 1, is_placeholder = false, is_deleted = false
    WHERE c.row_hash IS DISTINCT FROM EXCLUDED.row_hash RETURNING xmax = 0 AS added)
INSERT INTO counts SELECT 'employee', count(*) FILTER (WHERE added), count(*) FILTER (WHERE NOT added), (SELECT count(*) FROM staged s WHERE s.entity = 'employee') - count(*) FROM x;

--## vendor
WITH x AS (
    INSERT INTO core.vendor AS c (id, source_system_id, source_company, source_key, last_run_id, row_hash, vendor_code, name, email, phone, lead_time_days, trade_discount_pct, is_active, source_modified_local)
    SELECT core.new_id(), current_setting('loader.source')::int, s.company, s.key, current_setting('loader.run'), s.hash,
           s.data->>'vendor_code',
           s.data->>'name',
           s.data->>'email',
           s.data->>'phone',
           (s.data->>'lead_time_days')::smallint,
           (s.data->>'trade_discount_pct')::numeric,
           coalesce((s.data->>'is_active')::numeric, 0) <> 0,
           (s.data->>'source_modified')::timestamp
    FROM staged s WHERE s.entity = 'vendor'
    ON CONFLICT (source_system_id, source_company, source_key) DO UPDATE SET
           vendor_code = EXCLUDED.vendor_code, name = EXCLUDED.name, email = EXCLUDED.email, phone = EXCLUDED.phone, lead_time_days = EXCLUDED.lead_time_days, trade_discount_pct = EXCLUDED.trade_discount_pct, is_active = EXCLUDED.is_active, source_modified_local = EXCLUDED.source_modified_local,
           last_run_id = EXCLUDED.last_run_id, row_hash = EXCLUDED.row_hash, loaded_local = localtimestamp(0), row_version = c.row_version + 1, is_placeholder = false, is_deleted = false
    WHERE c.row_hash IS DISTINCT FROM EXCLUDED.row_hash RETURNING xmax = 0 AS added)
INSERT INTO counts SELECT 'vendor', count(*) FILTER (WHERE added), count(*) FILTER (WHERE NOT added), (SELECT count(*) FROM staged s WHERE s.entity = 'vendor') - count(*) FROM x;

--## product_category
WITH x AS (
    INSERT INTO core.product_category AS c (id, source_system_id, source_company, source_key, last_run_id, row_hash, level, parent_id, code, full_code, name, long_name)
    SELECT core.new_id(), current_setting('loader.source')::int, s.company, s.key, current_setting('loader.run'), s.hash,
           (s.data->>'level')::smallint,
           NULL::varchar,
           s.data->>'code',
           s.data->>'full_code',
           s.data->>'name',
           s.data->>'long_name'
    FROM staged s WHERE s.entity = 'product_category' AND (s.data->>'level')::int = 1
    ON CONFLICT (source_system_id, source_company, source_key) DO UPDATE SET
           level = EXCLUDED.level, parent_id = EXCLUDED.parent_id, code = EXCLUDED.code, full_code = EXCLUDED.full_code, name = EXCLUDED.name, long_name = EXCLUDED.long_name,
           last_run_id = EXCLUDED.last_run_id, row_hash = EXCLUDED.row_hash, loaded_local = localtimestamp(0), row_version = c.row_version + 1, is_placeholder = false, is_deleted = false
    WHERE c.row_hash IS DISTINCT FROM EXCLUDED.row_hash RETURNING xmax = 0 AS added)
INSERT INTO counts SELECT 'product_category', count(*) FILTER (WHERE added), count(*) FILTER (WHERE NOT added), (SELECT count(*) FROM staged s WHERE s.entity = 'product_category' AND (s.data->>'level')::int = 1) - count(*) FROM x;

WITH x AS (
    INSERT INTO core.product_category AS c (id, source_system_id, source_company, source_key, last_run_id, row_hash, level, parent_id, code, full_code, name, long_name)
    SELECT core.new_id(), current_setting('loader.source')::int, s.company, s.key, current_setting('loader.run'), s.hash,
           (s.data->>'level')::smallint,
           (SELECT x.id FROM core.product_category x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = s.company AND x.source_key = s.data->>'parent_key'),
           s.data->>'code',
           s.data->>'full_code',
           s.data->>'name',
           s.data->>'long_name'
    FROM staged s WHERE s.entity = 'product_category' AND (s.data->>'level')::int = 2
    ON CONFLICT (source_system_id, source_company, source_key) DO UPDATE SET
           level = EXCLUDED.level, parent_id = EXCLUDED.parent_id, code = EXCLUDED.code, full_code = EXCLUDED.full_code, name = EXCLUDED.name, long_name = EXCLUDED.long_name,
           last_run_id = EXCLUDED.last_run_id, row_hash = EXCLUDED.row_hash, loaded_local = localtimestamp(0), row_version = c.row_version + 1, is_placeholder = false, is_deleted = false
    WHERE c.row_hash IS DISTINCT FROM EXCLUDED.row_hash RETURNING xmax = 0 AS added)
INSERT INTO counts SELECT 'product_category', count(*) FILTER (WHERE added), count(*) FILTER (WHERE NOT added), (SELECT count(*) FROM staged s WHERE s.entity = 'product_category' AND (s.data->>'level')::int = 2) - count(*) FROM x;

WITH x AS (
    INSERT INTO core.product_category AS c (id, source_system_id, source_company, source_key, last_run_id, row_hash, level, parent_id, code, full_code, name, long_name)
    SELECT core.new_id(), current_setting('loader.source')::int, s.company, s.key, current_setting('loader.run'), s.hash,
           (s.data->>'level')::smallint,
           (SELECT x.id FROM core.product_category x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = s.company AND x.source_key = s.data->>'parent_key'),
           s.data->>'code',
           s.data->>'full_code',
           s.data->>'name',
           s.data->>'long_name'
    FROM staged s WHERE s.entity = 'product_category' AND (s.data->>'level')::int = 3
    ON CONFLICT (source_system_id, source_company, source_key) DO UPDATE SET
           level = EXCLUDED.level, parent_id = EXCLUDED.parent_id, code = EXCLUDED.code, full_code = EXCLUDED.full_code, name = EXCLUDED.name, long_name = EXCLUDED.long_name,
           last_run_id = EXCLUDED.last_run_id, row_hash = EXCLUDED.row_hash, loaded_local = localtimestamp(0), row_version = c.row_version + 1, is_placeholder = false, is_deleted = false
    WHERE c.row_hash IS DISTINCT FROM EXCLUDED.row_hash RETURNING xmax = 0 AS added)
INSERT INTO counts SELECT 'product_category', count(*) FILTER (WHERE added), count(*) FILTER (WHERE NOT added), (SELECT count(*) FROM staged s WHERE s.entity = 'product_category' AND (s.data->>'level')::int = 3) - count(*) FROM x;

--## customer
WITH x AS (
    INSERT INTO core.customer AS c (id, source_system_id, source_company, source_key, last_run_id, row_hash, customer_code, first_name, last_name, email, is_active, created_source_local, source_modified_local)
    SELECT core.new_id(), current_setting('loader.source')::int, s.company, s.key, current_setting('loader.run'), s.hash,
           s.data->>'customer_code',
           s.data->>'first_name',
           s.data->>'last_name',
           s.data->>'email',
           coalesce((s.data->>'is_active')::numeric, 0) <> 0,
           (s.data->>'created_source')::timestamp,
           (s.data->>'source_modified')::timestamp
    FROM staged s WHERE s.entity = 'customer'
    ON CONFLICT (source_system_id, source_company, source_key) DO UPDATE SET
           customer_code = EXCLUDED.customer_code, first_name = EXCLUDED.first_name, last_name = EXCLUDED.last_name, email = EXCLUDED.email, is_active = EXCLUDED.is_active, created_source_local = EXCLUDED.created_source_local, source_modified_local = EXCLUDED.source_modified_local,
           last_run_id = EXCLUDED.last_run_id, row_hash = EXCLUDED.row_hash, loaded_local = localtimestamp(0), row_version = c.row_version + 1, is_placeholder = false, is_deleted = false
    WHERE c.row_hash IS DISTINCT FROM EXCLUDED.row_hash RETURNING xmax = 0 AS added)
INSERT INTO counts SELECT 'customer', count(*) FILTER (WHERE added), count(*) FILTER (WHERE NOT added), (SELECT count(*) FROM staged s WHERE s.entity = 'customer') - count(*) FROM x;

--## style
WITH x AS (
    INSERT INTO core.style AS c (id, source_system_id, source_company, source_key, last_run_id, row_hash, style_code, description1, description2, description3, description4, category_id, vendor_id)
    SELECT core.new_id(), current_setting('loader.source')::int, s.company, s.key, current_setting('loader.run'), s.hash,
           s.data->>'style_code',
           s.data->>'description1',
           s.data->>'description2',
           s.data->>'description3',
           s.data->>'description4',
           (SELECT x.id FROM core.product_category x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = s.data->>'ref_company' AND x.source_key = s.data->>'category_key'),
           (SELECT x.id FROM core.vendor x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = s.data->>'ref_company' AND x.source_key = s.data->>'vendor_key')
    FROM staged s WHERE s.entity = 'style'
    ON CONFLICT (source_system_id, source_company, source_key) DO UPDATE SET
           style_code = EXCLUDED.style_code, description1 = EXCLUDED.description1, description2 = EXCLUDED.description2, description3 = EXCLUDED.description3, description4 = EXCLUDED.description4, category_id = EXCLUDED.category_id, vendor_id = EXCLUDED.vendor_id,
           last_run_id = EXCLUDED.last_run_id, row_hash = EXCLUDED.row_hash, loaded_local = localtimestamp(0), row_version = c.row_version + 1, is_placeholder = false, is_deleted = false
    WHERE c.row_hash IS DISTINCT FROM EXCLUDED.row_hash RETURNING xmax = 0 AS added)
INSERT INTO counts SELECT 'style', count(*) FILTER (WHERE added), count(*) FILTER (WHERE NOT added), (SELECT count(*) FROM staged s WHERE s.entity = 'style') - count(*) FROM x;

--## product_variant
WITH x AS (
    INSERT INTO core.product_variant AS c (id, source_system_id, source_company, source_key, last_run_id, row_hash, style_id, item_no, upc, sku, description, size, attribute, category_id, vendor_id, cost, last_cost, supplier_cost, first_received_local, last_received_local, last_sold_local, is_active, is_inventory, source_modified_local)
    SELECT core.new_id(), current_setting('loader.source')::int, s.company, s.key, current_setting('loader.run'), s.hash,
           (SELECT x.id FROM core.style x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = '' AND x.source_key = s.data->>'style_key'),
           (s.data->>'item_no')::bigint,
           s.data->>'upc',
           s.data->>'sku',
           s.data->>'description',
           s.data->>'size',
           s.data->>'attribute',
           (SELECT x.id FROM core.product_category x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = s.data->>'ref_company' AND x.source_key = s.data->>'category_key'),
           (SELECT x.id FROM core.vendor x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = s.data->>'ref_company' AND x.source_key = s.data->>'vendor_key'),
           (s.data->>'cost')::numeric,
           (s.data->>'last_cost')::numeric,
           (s.data->>'supplier_cost')::numeric,
           (s.data->>'first_received')::timestamp,
           (s.data->>'last_received')::timestamp,
           (s.data->>'last_sold')::timestamp,
           coalesce((s.data->>'is_active')::numeric, 0) <> 0,
           coalesce((s.data->>'is_inventory')::numeric, 1) <> 0,
           (s.data->>'source_modified')::timestamp
    FROM staged s WHERE s.entity = 'product_variant'
    ON CONFLICT (source_system_id, source_company, source_key) DO UPDATE SET
           style_id = EXCLUDED.style_id, item_no = EXCLUDED.item_no, upc = EXCLUDED.upc, sku = EXCLUDED.sku, description = EXCLUDED.description, size = EXCLUDED.size, attribute = EXCLUDED.attribute, category_id = EXCLUDED.category_id, vendor_id = EXCLUDED.vendor_id, cost = EXCLUDED.cost, last_cost = EXCLUDED.last_cost, supplier_cost = EXCLUDED.supplier_cost, first_received_local = EXCLUDED.first_received_local, last_received_local = EXCLUDED.last_received_local, last_sold_local = EXCLUDED.last_sold_local, is_active = EXCLUDED.is_active, is_inventory = EXCLUDED.is_inventory, source_modified_local = EXCLUDED.source_modified_local,
           last_run_id = EXCLUDED.last_run_id, row_hash = EXCLUDED.row_hash, loaded_local = localtimestamp(0), row_version = c.row_version + 1, is_placeholder = false, is_deleted = false
    WHERE c.row_hash IS DISTINCT FROM EXCLUDED.row_hash RETURNING xmax = 0 AS added)
INSERT INTO counts SELECT 'product_variant', count(*) FILTER (WHERE added), count(*) FILTER (WHERE NOT added), (SELECT count(*) FROM staged s WHERE s.entity = 'product_variant') - count(*) FROM x;

--## check
-- A document can't wait for its site: stop before the first document rather than drop it silently.
DO $$
DECLARE missing text;
BEGIN
    SELECT string_agg(DISTINCT s.company || '/' || (s.data->>'site_key') || coalesce(' to ' || (s.data->>'in_company') || '/' || (s.data->>'in_site_key'), ''), ', ') INTO missing FROM incoming s
    WHERE s.entity IN ('order_document', 'sales_document', 'receipt_document', 'transfer_document', 'adjustment_document')
      AND (NOT EXISTS (SELECT 1 FROM site_key k WHERE k.company = s.company AND k.key = s.data->>'site_key')
        OR (s.entity = 'transfer_document' AND NOT EXISTS (SELECT 1 FROM site_key k WHERE k.company = s.data->>'in_company' AND k.key = s.data->>'in_site_key')));
    IF missing IS NOT NULL THEN RAISE EXCEPTION 'Documents refer to stores that were not loaded: %', missing; END IF;
END $$;

--## months
-- By month, although the partitions are years: a year that was started in months needs each of its own.
SELECT DISTINCT to_char(date_trunc('month', x.day), 'YYYY-MM-DD') FROM (
    SELECT coalesce((data->>'received_at_hq')::date, current_date) AS day FROM incoming WHERE entity IN ('sales_document', 'receipt_document', 'transfer_document', 'adjustment_document')
    UNION SELECT (data->>'in_received_at_hq')::date FROM incoming WHERE entity = 'transfer_document' AND data->>'in_received_at_hq' IS NOT NULL) x ORDER BY 1;

--## order_document
-- Orders (D83).
CREATE TEMP TABLE changed_order ON COMMIT DROP AS
SELECT s.*, d.id AS old_id FROM staged s
LEFT JOIN core.order_document d ON d.source_system_id = current_setting('loader.source')::int AND d.source_company = s.company AND d.source_key = s.key
WHERE s.entity = 'order_document' AND d.row_hash IS DISTINCT FROM s.hash;
INSERT INTO counts SELECT 'order_document', count(*) FILTER (WHERE old_id IS NULL), count(old_id), (SELECT count(*) FROM staged WHERE entity = 'order_document') - count(*) FROM changed_order;
DELETE FROM core.order_document_line l USING changed_order c WHERE l.document_id = c.old_id;
INSERT INTO core.order_document AS c (id, source_system_id, source_company, source_key, last_run_id, row_hash, document_type_id, status_id, document_no, order_type_id, site_id, vendor_id, employee_id, business_date, occurred_local, ship_date, expected_date, cancel_date, ship_to_site_id, bill_to_site_id, marked_for_site_id, approved_by, approved_local, is_pending, is_held, is_active, is_verified, season_id, sent_date, submitted_date, activate_date, carrier, ref_doc_type, ref_doc_no, notes, subtotal, subtotal_wt, line_subtotal, line_subtotal_wt, source_modified_local, extra)
SELECT coalesce(s.old_id, core.new_id()), current_setting('loader.source')::int, s.company, s.key, current_setting('loader.run'), s.hash,
       (SELECT id FROM core.document_type WHERE code = s.data->>'document_type'),
       (SELECT id FROM core.document_status WHERE code = CASE WHEN coalesce((s.data->>'is_held')::numeric, 0) <> 0 THEN 'HELD' ELSE 'POSTED' END),
       s.data->>'document_no',
       coalesce((SELECT x.id FROM {src}.lookup_map m JOIN core.order_type x ON x.code = m.lookup_code WHERE m.lookup_table = 'order_type' AND m.source_code = s.data->>'type_key' ORDER BY m.source_company DESC LIMIT 1), 0),
       (SELECT i.site_id FROM site_key i WHERE i.company = s.company AND i.key = s.data->>'site_key'),
       (SELECT x.id FROM core.vendor x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = s.company AND x.source_key = s.data->>'vendor_key'),
       (SELECT x.id FROM core.employee x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = '' AND x.source_key = s.data->>'employee_key'),
       (s.data->>'occurred')::date,
       (s.data->>'occurred')::timestamp,
       (s.data->>'ship_date')::date,
       coalesce((s.data->>'expected_date')::date, (s.data->>'ship_date')::date),
       (s.data->>'cancel_date')::date,
       (SELECT i.site_id FROM site_key i WHERE i.company = s.company AND i.key = s.data->>'ship_to_key'),
       (SELECT i.site_id FROM site_key i WHERE i.company = s.company AND i.key = s.data->>'bill_to_key'),
       (SELECT i.site_id FROM site_key i WHERE i.company = s.company AND i.key = s.data->>'marked_for_key'),
       (SELECT x.id FROM core.employee x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = '' AND x.source_key = s.data->>'approved_by_key'),
       (s.data->>'approved')::timestamp,
       coalesce((s.data->>'is_pending')::numeric, 0) <> 0,
       coalesce((s.data->>'is_held')::numeric, 0) <> 0,
       coalesce((s.data->>'is_active')::numeric, 0) <> 0,
       coalesce((s.data->>'is_verified')::numeric, 0) <> 0,
       (SELECT x.id FROM core.season x JOIN season_key z ON z.key = s.data->>'season_key' AND x.code = z.code),
       (s.data->>'sent_date')::date,
       (s.data->>'submitted_date')::date,
       (s.data->>'activate_date')::date,
       s.data->>'carrier',
       s.data->>'ref_doc_type',
       s.data->>'ref_doc_no',
       s.data->>'notes',
       0,
       0,
       0,
       0,
       (s.data->>'source_modified')::timestamp,
       jsonb_strip_nulls(jsonb_build_object('approval_code', s.data->'approval_code', 'package_no', s.data->'package_no', 'slip_flag', s.data->'slip_flag'))
FROM changed_order s
ON CONFLICT (source_system_id, source_company, source_key) DO UPDATE SET
       document_type_id = EXCLUDED.document_type_id, status_id = EXCLUDED.status_id, document_no = EXCLUDED.document_no, order_type_id = EXCLUDED.order_type_id, site_id = EXCLUDED.site_id, vendor_id = EXCLUDED.vendor_id, employee_id = EXCLUDED.employee_id, business_date = EXCLUDED.business_date, occurred_local = EXCLUDED.occurred_local, ship_date = EXCLUDED.ship_date, expected_date = EXCLUDED.expected_date, cancel_date = EXCLUDED.cancel_date, ship_to_site_id = EXCLUDED.ship_to_site_id, bill_to_site_id = EXCLUDED.bill_to_site_id, marked_for_site_id = EXCLUDED.marked_for_site_id, approved_by = EXCLUDED.approved_by, approved_local = EXCLUDED.approved_local, is_pending = EXCLUDED.is_pending, is_held = EXCLUDED.is_held, is_active = EXCLUDED.is_active, is_verified = EXCLUDED.is_verified, season_id = EXCLUDED.season_id, sent_date = EXCLUDED.sent_date, submitted_date = EXCLUDED.submitted_date, activate_date = EXCLUDED.activate_date, carrier = EXCLUDED.carrier, ref_doc_type = EXCLUDED.ref_doc_type, ref_doc_no = EXCLUDED.ref_doc_no, notes = EXCLUDED.notes, subtotal = EXCLUDED.subtotal, subtotal_wt = EXCLUDED.subtotal_wt, line_subtotal = EXCLUDED.line_subtotal, line_subtotal_wt = EXCLUDED.line_subtotal_wt, source_modified_local = EXCLUDED.source_modified_local, extra = EXCLUDED.extra,
       last_run_id = EXCLUDED.last_run_id, row_hash = EXCLUDED.row_hash, loaded_local = localtimestamp(0), row_version = c.row_version + 1, is_deleted = false;
UPDATE changed_order s SET old_id = d.id FROM core.order_document d WHERE d.source_system_id = current_setting('loader.source')::int AND d.source_company = s.company AND d.source_key = s.key;
ANALYZE changed_order;

CREATE TEMP TABLE order_line ON COMMIT DROP AS
SELECT core.new_id() AS id, c.old_id AS document_id, l.value AS data FROM changed_order c, jsonb_array_elements(c.data->'lines') l;
INSERT INTO core.order_document_line (id, document_id, source_system_id, line_no, variant_id, ordered_qty, fulfilled_qty, doc_line_cost, doc_line_price, doc_line_price_wt)
SELECT s.id, s.document_id, current_setting('loader.source')::int, (s.data->>'line_no')::int, (SELECT x.id FROM core.product_variant x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = '' AND x.source_key = s.data->>'variant_key'), (s.data->>'ordered_qty')::numeric, (s.data->>'fulfilled_qty')::numeric, (s.data->>'cost')::numeric, (s.data->>'price')::numeric, (s.data->>'price_wt')::numeric
FROM order_line s;
INSERT INTO core.order_line_allocation (id, line_id, document_id, source_system_id, dest_site_id, ordered_qty, fulfilled_qty, extra)
SELECT core.new_id(), l.id, l.document_id, current_setting('loader.source')::int, (SELECT i.site_id FROM site_key i WHERE i.company = a.value->>'company' AND i.key = a.value->>'site_key'), (a.value->>'ordered_qty')::numeric, (a.value->>'fulfilled_qty')::numeric,
       CASE WHEN a.value ? 'held_at_key' AND a.value->'held_at_key' <> 'null'::jsonb THEN jsonb_build_object('held_at_store', a.value->'held_at_key') END
FROM order_line l, jsonb_array_elements(l.data->'allocations') a;
UPDATE core.order_document d SET
       total_qty = t.qty, total_cost = t.cost, subtotal = t.net, subtotal_wt = t.gross, line_subtotal = t.net, line_subtotal_wt = t.gross,
       counterpart_site_id = CASE WHEN a.stores = 1 AND d.vendor_id IS NULL THEN a.store END,
       order_status = CASE WHEN a.due = 0 THEN 'FULFILLED' WHEN a.done > 0 THEN 'PARTIAL' WHEN d.is_active THEN 'OPEN' ELSE 'CLOSED' END
FROM (SELECT l.document_id, sum(l.ordered_qty) qty, sum(l.ordered_qty * l.line_cost) cost, sum(l.ordered_qty * l.line_price) net, sum(l.ordered_qty * l.line_price_wt) gross
      FROM core.order_document_line l JOIN changed_order c ON c.old_id = l.document_id GROUP BY 1) t
JOIN (SELECT a.document_id, count(DISTINCT a.dest_site_id) stores, min(a.dest_site_id) store, sum(greatest(a.outstanding_qty, 0)) due, sum(a.fulfilled_qty) done
      FROM core.order_line_allocation a JOIN changed_order c ON c.old_id = a.document_id GROUP BY 1) a USING (document_id)
WHERE d.id = t.document_id;

--## asns
-- Every ASN there is, for the vouchers that receive them.
CREATE TEMP TABLE asn AS SELECT d.id::text AS id, d.source_company::text AS company, d.source_key::text AS key, d.document_no::text AS document_no, d.occurred_local FROM core.order_document d
WHERE d.source_system_id = current_setting('loader.source')::int AND d.document_type_id = (SELECT id FROM core.document_type WHERE code = 'ASN');
CREATE INDEX ON asn (company, key);
CREATE INDEX ON asn (company, document_no);
ANALYZE asn;

--## transfer_document
-- Transfers (slips).
CREATE TEMP TABLE changed_transfer ON COMMIT DROP AS
SELECT s.*, d.id AS old_id, d.stock_date AS was_from, greatest(d.stock_date, d.in_stock_date) AS was_to FROM staged s
LEFT JOIN core.transfer_document d ON d.source_system_id = current_setting('loader.source')::int AND d.source_company = s.company AND d.source_key = s.key
WHERE s.entity = 'transfer_document' AND d.row_hash IS DISTINCT FROM s.hash;
INSERT INTO counts SELECT 'transfer_document', count(*) FILTER (WHERE old_id IS NULL), count(old_id), (SELECT count(*) FROM staged WHERE entity = 'transfer_document') - count(*) FROM changed_transfer;
DELETE FROM core.transfer_document_line l USING changed_transfer c WHERE l.document_id = c.old_id;
INSERT INTO core.transfer_document AS c (id, source_system_id, source_company, source_key, last_run_id, row_hash, stock_date, document_type_id, status_id, document_no, site_id, business_date, occurred_local, posted_local, source_received_local, employee_id, notes, in_site_id, transfer_order_no, eta_date, is_verified, verified_local, resolved_local, subtotal, line_subtotal, source_modified_local, in_stock_date)
SELECT coalesce(s.old_id, core.new_id()), current_setting('loader.source')::int, s.company, s.key, current_setting('loader.run'), s.hash,
       coalesce((s.data->>'received_at_hq')::date, current_date),   -- D28; fixed at first load, so it isn't in the update below (D13)
       (SELECT id FROM core.document_type WHERE code = s.data->>'document_type'),
       (SELECT id FROM core.document_status WHERE code = s.data->>'status'),
       s.data->>'document_no',
       (SELECT i.site_id FROM site_key i WHERE i.company = s.company AND i.key = s.data->>'site_key'),
       (s.data->>'occurred')::date,
       (s.data->>'occurred')::timestamp,
       (s.data->>'posted')::timestamp,
       (s.data->>'received_at_hq')::timestamp,
       (SELECT x.id FROM core.employee x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = '' AND x.source_key = s.data->>'employee_key'),
       s.data->>'notes',
       (SELECT i.site_id FROM site_key i WHERE i.company = s.data->>'in_company' AND i.key = s.data->>'in_site_key'),
       s.data->>'transfer_order_no',
       (s.data->>'eta_date')::date,
       coalesce((s.data->>'is_verified')::numeric, 0) <> 0,
       (s.data->>'verified')::timestamp,
       (s.data->>'resolved')::timestamp,
       0,
       0,
       (s.data->>'source_modified')::timestamp,
       CASE WHEN s.data->>'is_received' = '1' THEN greatest(coalesce((s.data->>'received_at_hq')::date, current_date), coalesce((s.data->>'in_received_at_hq')::date, current_date)) END
FROM changed_transfer s
ON CONFLICT (source_system_id, source_company, source_key) DO UPDATE SET
       document_type_id = EXCLUDED.document_type_id, status_id = EXCLUDED.status_id, document_no = EXCLUDED.document_no, site_id = EXCLUDED.site_id, business_date = EXCLUDED.business_date, occurred_local = EXCLUDED.occurred_local, posted_local = EXCLUDED.posted_local, source_received_local = EXCLUDED.source_received_local, employee_id = EXCLUDED.employee_id, notes = EXCLUDED.notes, in_site_id = EXCLUDED.in_site_id, transfer_order_no = EXCLUDED.transfer_order_no, eta_date = EXCLUDED.eta_date, is_verified = EXCLUDED.is_verified, verified_local = EXCLUDED.verified_local, resolved_local = EXCLUDED.resolved_local, subtotal = EXCLUDED.subtotal, line_subtotal = EXCLUDED.line_subtotal, source_modified_local = EXCLUDED.source_modified_local,
       -- Once it has arrived, the date stays; if the source takes the arrival back, so does this.
       in_stock_date = CASE WHEN EXCLUDED.in_stock_date IS NOT NULL THEN coalesce(c.in_stock_date, greatest(EXCLUDED.in_stock_date, c.stock_date)) END,
       last_run_id = EXCLUDED.last_run_id, row_hash = EXCLUDED.row_hash, loaded_local = localtimestamp(0), row_version = c.row_version + 1, is_deleted = false;
UPDATE changed_transfer s SET old_id = d.id FROM core.transfer_document d WHERE d.source_system_id = current_setting('loader.source')::int AND d.source_company = s.company AND d.source_key = s.key;
ANALYZE changed_transfer;
INSERT INTO core.transfer_document_line (id, document_id, source_system_id, line_no, variant_id, line_qty, doc_line_qty, received_qty, doc_line_cost, doc_line_ext_cost, doc_line_price, doc_line_price_wt)
SELECT core.new_id(), s.document_id, current_setting('loader.source')::int, (s.data->>'line_no')::int, (SELECT x.id FROM core.product_variant x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = '' AND x.source_key = s.data->>'variant_key'),
       (s.data->>'line_qty')::numeric, (s.data->>'doc_line_qty')::numeric, (s.data->>'received_qty')::numeric, (s.data->>'cost')::numeric, (s.data->>'line_qty')::numeric * (s.data->>'cost')::numeric, (s.data->>'price')::numeric, (s.data->>'price_wt')::numeric
FROM (SELECT c.old_id AS document_id, l.value AS data FROM changed_transfer c, jsonb_array_elements(c.data->'lines') l) s;
UPDATE core.transfer_document d SET subtotal = t.cost, line_subtotal = t.cost, total_qty = t.qty
FROM (SELECT l.document_id, sum(l.line_ext_cost) cost, sum(l.line_qty) qty FROM core.transfer_document_line l JOIN changed_transfer c ON c.old_id = l.document_id GROUP BY 1) t
WHERE d.id = t.document_id;
CREATE TEMP TABLE touched ON COMMIT DROP AS SELECT old_id AS document_id, data->>'document_type' AS document_type, was_from, was_to FROM changed_transfer;
CREATE UNIQUE INDEX ON touched (document_id);
ANALYZE touched;

--## sales_document
-- Receipts.
CREATE TEMP TABLE changed_sale ON COMMIT DROP AS
SELECT s.*, d.id AS old_id, d.stock_date AS was_from, d.stock_date AS was_to FROM staged s
LEFT JOIN core.sales_document d ON d.source_system_id = current_setting('loader.source')::int AND d.source_company = s.company AND d.source_key = s.key
WHERE s.entity = 'sales_document' AND d.row_hash IS DISTINCT FROM s.hash;
INSERT INTO counts SELECT 'sales_document', count(*) FILTER (WHERE old_id IS NULL), count(old_id), (SELECT count(*) FROM staged WHERE entity = 'sales_document') - count(*) FROM changed_sale;
DELETE FROM core.sales_document_line l USING changed_sale c WHERE l.document_id = c.old_id;
DELETE FROM core.sales_tender l USING changed_sale c WHERE l.document_id = c.old_id;
INSERT INTO core.sales_document AS c (id, source_system_id, source_company, source_key, last_run_id, row_hash, document_type_id, status_id, document_no, site_id, till_code, drawer_no, business_date, occurred_local, posted_local, source_received_local, stock_date, customer_id, cashier_id, employee_id, header_discount_wt, fee_wt, rounding, notes, extra, subtotal, subtotal_wt, line_subtotal, line_subtotal_wt, source_modified_local)
SELECT coalesce(s.old_id, core.new_id()), current_setting('loader.source')::int, s.company, s.key, current_setting('loader.run'), s.hash,
       (SELECT id FROM core.document_type WHERE code = s.data->>'document_type'),
       (SELECT id FROM core.document_status WHERE code = s.data->>'status'),
       s.data->>'document_no',
       (SELECT i.site_id FROM site_key i WHERE i.company = s.company AND i.key = s.data->>'site_key'),
       s.data->>'till_code',
       (s.data->>'drawer_no')::smallint,
       (s.data->>'occurred')::date,
       (s.data->>'occurred')::timestamp,
       (s.data->>'posted')::timestamp,
       (s.data->>'received_at_hq')::timestamp,
       coalesce((s.data->>'received_at_hq')::date, current_date),   -- fixed at first load (D13)
       (SELECT x.id FROM core.customer x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = '' AND x.source_key = s.data->>'customer_key'),
       (SELECT x.id FROM core.employee x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = '' AND x.source_key = s.data->>'cashier_key'),
       (SELECT x.id FROM core.employee x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = '' AND x.source_key = s.data->>'employee_key'),
       (s.data->>'header_discount_wt')::numeric,
       (s.data->>'fee_wt')::numeric,
       (s.data->>'rounding')::numeric,
       s.data->>'notes',
       s.data->'extra',
       0,
       0,
       0,
       0,
       (s.data->>'source_modified')::timestamp
FROM changed_sale s
ON CONFLICT (source_system_id, source_company, source_key) DO UPDATE SET
       document_type_id = EXCLUDED.document_type_id, status_id = EXCLUDED.status_id, document_no = EXCLUDED.document_no, site_id = EXCLUDED.site_id, till_code = EXCLUDED.till_code, drawer_no = EXCLUDED.drawer_no, business_date = EXCLUDED.business_date, occurred_local = EXCLUDED.occurred_local, posted_local = EXCLUDED.posted_local, source_received_local = EXCLUDED.source_received_local, customer_id = EXCLUDED.customer_id, cashier_id = EXCLUDED.cashier_id, employee_id = EXCLUDED.employee_id, header_discount_wt = EXCLUDED.header_discount_wt, fee_wt = EXCLUDED.fee_wt, rounding = EXCLUDED.rounding, notes = EXCLUDED.notes, extra = EXCLUDED.extra, subtotal = EXCLUDED.subtotal, subtotal_wt = EXCLUDED.subtotal_wt, line_subtotal = EXCLUDED.line_subtotal, line_subtotal_wt = EXCLUDED.line_subtotal_wt, source_modified_local = EXCLUDED.source_modified_local,
       last_run_id = EXCLUDED.last_run_id, row_hash = EXCLUDED.row_hash, loaded_local = localtimestamp(0), row_version = c.row_version + 1, is_deleted = false;
UPDATE changed_sale s SET old_id = d.id FROM core.sales_document d WHERE d.source_system_id = current_setting('loader.source')::int AND d.source_company = s.company AND d.source_key = s.key;
ANALYZE changed_sale;

INSERT INTO core.sales_document_line (id, document_id, source_system_id, line_no, variant_id, employee_id, line_qty, doc_line_qty,
       kit_role, counts_as_sale, affects_stock,
       doc_line_orig_price, doc_line_orig_price_wt, doc_line_price, doc_line_price_wt, doc_line_ext_orig_price, doc_line_ext_orig_price_wt, doc_line_ext_discount, doc_line_ext_discount_wt, doc_line_ext_price, doc_line_ext_price_wt, doc_line_cost, doc_line_ext_cost, doc_line_ext_margin)
SELECT core.new_id(), s.document_id, current_setting('loader.source')::int, (s.data->>'line_no')::int, (SELECT x.id FROM core.product_variant x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = '' AND x.source_key = s.data->>'variant_key'), (SELECT x.id FROM core.employee x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = '' AND x.source_key = s.data->>'employee_key'), (s.data->>'line_qty')::numeric, (s.data->>'doc_line_qty')::numeric,
       s.data->>'kit_role', coalesce((s.data->>'counts_as_sale')::boolean, true), coalesce((s.data->>'affects_stock')::boolean, true),
       (s.data->>'doc_line_orig_price')::numeric, (s.data->>'doc_line_orig_price_wt')::numeric, (s.data->>'doc_line_price')::numeric, (s.data->>'doc_line_price_wt')::numeric, (s.data->>'doc_line_ext_orig_price')::numeric, (s.data->>'doc_line_ext_orig_price_wt')::numeric, (s.data->>'doc_line_ext_discount')::numeric, (s.data->>'doc_line_ext_discount_wt')::numeric, (s.data->>'doc_line_ext_price')::numeric, (s.data->>'doc_line_ext_price_wt')::numeric, (s.data->>'doc_line_cost')::numeric, (s.data->>'doc_line_ext_cost')::numeric, (s.data->>'doc_line_ext_margin')::numeric
FROM (SELECT c.old_id AS document_id, l.value AS data FROM changed_sale c, jsonb_array_elements(c.data->'lines') l) s;
UPDATE core.sales_document_line l SET parent_line_id = p.id
FROM changed_sale c, jsonb_array_elements(c.data->'lines') x, core.sales_document_line p
WHERE l.document_id = c.old_id AND l.line_no = (x.value->>'line_no')::int AND p.document_id = c.old_id AND p.line_no = (x.value->>'parent_line_no')::int;
INSERT INTO core.sales_tender (id, document_id, source_system_id, seq, tender_type_id, source_tender_code, amount, taken, given)
SELECT core.new_id(), s.document_id, current_setting('loader.source')::int, s.seq, coalesce((SELECT x.id FROM {src}.lookup_map m JOIN core.tender_type x ON x.code = m.lookup_code WHERE m.lookup_table = 'tender_type' AND m.source_code = s.data->>'tender_key' ORDER BY m.source_company DESC LIMIT 1), 0), s.data->>'tender_key', (s.data->>'amount')::numeric, (s.data->>'taken')::numeric, (s.data->>'given')::numeric
FROM (SELECT c.old_id AS document_id, t.ordinality AS seq, t.value AS data FROM changed_sale c, jsonb_array_elements(c.data->'tenders') WITH ORDINALITY t) s;
UPDATE core.sales_document d SET
       subtotal = coalesce(t.net, 0), subtotal_wt = coalesce(t.gross, 0), line_subtotal = coalesce(t.net, 0), line_subtotal_wt = coalesce(t.gross, 0), item_count = coalesce(t.qty, 0),
       total_tax = coalesce(t.tax, 0), total_discount_wt = coalesce(t.disc, 0) + d.header_discount_wt,
       total_wt = coalesce(t.gross, 0) - d.header_discount_wt + d.fee_wt + d.rounding,
       tender_total = coalesce((SELECT sum(x.amount) FROM core.sales_tender x WHERE x.document_id = d.id), 0)
FROM changed_sale c
LEFT JOIN (SELECT l.document_id, sum(l.line_ext_price) net, sum(l.line_ext_price_wt) gross, sum(l.line_ext_tax) tax, sum(l.line_ext_discount_wt) disc, sum(l.line_qty) qty
           FROM core.sales_document_line l JOIN changed_sale c ON c.old_id = l.document_id
           -- None of a till event's lines is a sale, but its header still shows what was on it.
           WHERE l.counts_as_sale OR (c.data->>'till_event' = 'true' AND coalesce(l.kit_role, '') NOT IN ('PACKAGE', 'BROKEN_KIT')) GROUP BY 1) t ON t.document_id = c.old_id
WHERE d.id = c.old_id;
CREATE TEMP TABLE touched ON COMMIT DROP AS SELECT old_id AS document_id, data->>'document_type' AS document_type, was_from, was_to FROM changed_sale WHERE data->>'till_event' IS DISTINCT FROM 'true';
CREATE UNIQUE INDEX ON touched (document_id);
ANALYZE touched;

--## receipt_document
-- Receipts from vendors (vouchers) and returns to them.
CREATE TEMP TABLE changed_receipt ON COMMIT DROP AS
SELECT s.*, d.id AS old_id, d.stock_date AS was_from, d.stock_date AS was_to FROM staged s
LEFT JOIN core.receipt_document d ON d.source_system_id = current_setting('loader.source')::int AND d.source_company = s.company AND d.source_key = s.key
WHERE s.entity = 'receipt_document' AND d.row_hash IS DISTINCT FROM s.hash;
INSERT INTO counts SELECT 'receipt_document', count(*) FILTER (WHERE old_id IS NULL), count(old_id), (SELECT count(*) FROM staged WHERE entity = 'receipt_document') - count(*) FROM changed_receipt;
DELETE FROM core.receipt_document_line l USING changed_receipt c WHERE l.document_id = c.old_id;
INSERT INTO core.receipt_document AS c (id, source_system_id, source_company, source_key, last_run_id, row_hash, stock_date, document_type_id, status_id, document_no, site_id, business_date, occurred_local, posted_local, source_received_local, employee_id, notes, vendor_id, vendor_invoice_no, po_no, transfer_order_no, slip_flag, extra, asn_no, arrived_date, subtotal, subtotal_wt, line_subtotal, line_subtotal_wt, source_modified_local)
SELECT coalesce(s.old_id, core.new_id()), current_setting('loader.source')::int, s.company, s.key, current_setting('loader.run'), s.hash,
       coalesce((s.data->>'received_at_hq')::date, current_date),   -- D28; fixed at first load, so it isn't in the update below (D13)
       (SELECT id FROM core.document_type WHERE code = s.data->>'document_type'),
       (SELECT id FROM core.document_status WHERE code = s.data->>'status'),
       s.data->>'document_no',
       (SELECT i.site_id FROM site_key i WHERE i.company = s.company AND i.key = s.data->>'site_key'),
       (s.data->>'occurred')::date,
       (s.data->>'occurred')::timestamp,
       (s.data->>'posted')::timestamp,
       (s.data->>'received_at_hq')::timestamp,
       (SELECT x.id FROM core.employee x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = '' AND x.source_key = s.data->>'employee_key'),
       s.data->>'notes',
       (SELECT x.id FROM core.vendor x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = s.company AND x.source_key = s.data->>'vendor_key'),
       s.data->>'vendor_invoice_no',
       s.data->>'po_no',
       s.data->>'transfer_order_no',
       coalesce((s.data->>'slip_flag')::numeric, 0) <> 0,
       s.data->'extra',
       s.data->>'asn_no',
       (s.data->>'arrived_date')::date,
       0,
       0,
       0,
       0,
       (s.data->>'source_modified')::timestamp
FROM changed_receipt s
ON CONFLICT (source_system_id, source_company, source_key) DO UPDATE SET
       document_type_id = EXCLUDED.document_type_id, status_id = EXCLUDED.status_id, document_no = EXCLUDED.document_no, site_id = EXCLUDED.site_id, business_date = EXCLUDED.business_date, occurred_local = EXCLUDED.occurred_local, posted_local = EXCLUDED.posted_local, source_received_local = EXCLUDED.source_received_local, employee_id = EXCLUDED.employee_id, notes = EXCLUDED.notes, vendor_id = EXCLUDED.vendor_id, vendor_invoice_no = EXCLUDED.vendor_invoice_no, po_no = EXCLUDED.po_no, transfer_order_no = EXCLUDED.transfer_order_no, slip_flag = EXCLUDED.slip_flag, extra = EXCLUDED.extra, asn_no = EXCLUDED.asn_no, arrived_date = EXCLUDED.arrived_date, subtotal = EXCLUDED.subtotal, subtotal_wt = EXCLUDED.subtotal_wt, line_subtotal = EXCLUDED.line_subtotal, line_subtotal_wt = EXCLUDED.line_subtotal_wt, source_modified_local = EXCLUDED.source_modified_local,
       last_run_id = EXCLUDED.last_run_id, row_hash = EXCLUDED.row_hash, loaded_local = localtimestamp(0), row_version = c.row_version + 1, is_deleted = false;
UPDATE changed_receipt s SET old_id = d.id FROM core.receipt_document d WHERE d.source_system_id = current_setting('loader.source')::int AND d.source_company = s.company AND d.source_key = s.key;
ANALYZE changed_receipt;
INSERT INTO core.receipt_document_line (id, document_id, source_system_id, line_no, variant_id, line_qty, doc_line_qty, doc_line_cost, doc_line_orig_cost, doc_line_ext_cost, doc_line_ext_cost_wt, doc_line_ext_tax, doc_line_fc_cost, carton_no, doc_line_price, doc_line_price_wt)
SELECT core.new_id(), s.document_id, current_setting('loader.source')::int, (s.data->>'line_no')::int, (SELECT x.id FROM core.product_variant x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = '' AND x.source_key = s.data->>'variant_key'),
       (s.data->>'line_qty')::numeric, (s.data->>'doc_line_qty')::numeric, (s.data->>'cost')::numeric, (s.data->>'orig_cost')::numeric, (s.data->>'line_qty')::numeric * (s.data->>'cost')::numeric, (s.data->>'line_qty')::numeric * (s.data->>'cost')::numeric, 0, (s.data->>'fc_cost')::numeric, s.data->>'carton_no', (s.data->>'price')::numeric, (s.data->>'price_wt')::numeric
FROM (SELECT c.old_id AS document_id, l.value AS data FROM changed_receipt c, jsonb_array_elements(c.data->'lines') l) s;
UPDATE core.receipt_document d SET subtotal = t.cost, line_subtotal = t.cost, subtotal_wt = t.cost_wt, line_subtotal_wt = t.cost_wt, total_qty = t.qty
FROM (SELECT l.document_id, sum(l.line_ext_cost) cost, sum(l.line_ext_cost_wt) cost_wt, sum(l.line_qty) qty FROM core.receipt_document_line l JOIN changed_receipt c ON c.old_id = l.document_id GROUP BY 1) t
WHERE d.id = t.document_id;
-- A voucher that received a transfer points at its slip (D85).
UPDATE core.receipt_document r SET transfer_document_id = (
    SELECT d.id FROM core.transfer_document d WHERE d.source_system_id = r.source_system_id AND d.source_company = r.source_company AND d.source_key = c.data->>'slip_key')
FROM changed_receipt c WHERE r.id = c.old_id AND r.slip_flag;
-- An ASN becomes a voucher in the source when it is received, so the ASN itself is kept only here (D86). The
-- voucher keeps the ASN's key; its number is the fallback. What didn't arrive is cancelled: the ASN is used up.
UPDATE core.receipt_document r SET asn_document_id = coalesce(
    (SELECT a.id FROM asn a WHERE a.company = r.source_company AND a.key = r.source_key),
    (SELECT a.id FROM asn a WHERE a.company = r.source_company AND a.document_no = r.asn_no ORDER BY a.occurred_local DESC LIMIT 1))
FROM changed_receipt c WHERE r.id = c.old_id AND r.asn_no IS NOT NULL;
CREATE TEMP TABLE closed_asn ON COMMIT DROP AS
SELECT r.asn_document_id AS id, r.id AS receipt_id FROM changed_receipt c JOIN core.receipt_document r ON r.id = c.old_id WHERE r.asn_document_id IS NOT NULL;
UPDATE core.order_document_line l SET fulfilled_qty = x.got, cancelled_qty = greatest(x.ordered_qty - x.got, 0)
FROM (SELECT q.id, q.ordered_qty, CASE WHEN q.is_last THEN greatest(q.received - q.before, 0) ELSE least(q.ordered_qty, greatest(q.received - q.before, 0)) END AS got
      FROM (SELECT l.id, l.ordered_qty, coalesce((SELECT sum(r.line_qty) FROM core.receipt_document_line r WHERE r.document_id = c.receipt_id AND r.variant_id = l.variant_id), 0) AS received,
                   coalesce(sum(l.ordered_qty) OVER (PARTITION BY l.document_id, l.variant_id ORDER BY l.line_no ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS before,
                   lead(l.id) OVER (PARTITION BY l.document_id, l.variant_id ORDER BY l.line_no) IS NULL AS is_last
            FROM closed_asn c JOIN core.order_document_line l ON l.document_id = c.id) q) x
WHERE l.id = x.id;
UPDATE core.order_line_allocation a SET fulfilled_qty = l.fulfilled_qty, cancelled_qty = l.cancelled_qty FROM core.order_document_line l JOIN closed_asn c ON c.id = l.document_id WHERE a.line_id = l.id;
UPDATE core.order_document d SET order_status = CASE WHEN c.receipt_id IS NULL THEN 'CANCELLED' ELSE 'FULFILLED' END, is_active = false, loaded_local = localtimestamp(0), row_version = d.row_version + 1, last_run_id = current_setting('loader.run'), row_hash = NULL
FROM closed_asn c WHERE d.id = c.id;
CREATE TEMP TABLE touched ON COMMIT DROP AS SELECT old_id AS document_id, data->>'document_type' AS document_type, was_from, was_to FROM changed_receipt;
CREATE UNIQUE INDEX ON touched (document_id);
ANALYZE touched;

--## adjustment_document
-- Quantity adjustments and counts.
CREATE TEMP TABLE changed_adjustment ON COMMIT DROP AS
SELECT s.*, d.id AS old_id, d.stock_date AS was_from, d.stock_date AS was_to FROM staged s
LEFT JOIN core.adjustment_document d ON d.source_system_id = current_setting('loader.source')::int AND d.source_company = s.company AND d.source_key = s.key
WHERE s.entity = 'adjustment_document' AND d.row_hash IS DISTINCT FROM s.hash;
INSERT INTO counts SELECT 'adjustment_document', count(*) FILTER (WHERE old_id IS NULL), count(old_id), (SELECT count(*) FROM staged WHERE entity = 'adjustment_document') - count(*) FROM changed_adjustment;
DELETE FROM core.adjustment_document_line l USING changed_adjustment c WHERE l.document_id = c.old_id;
INSERT INTO core.adjustment_document AS c (id, source_system_id, source_company, source_key, last_run_id, row_hash, stock_date, document_type_id, status_id, document_no, site_id, business_date, occurred_local, posted_local, source_received_local, employee_id, notes, creating_document_ref, extra, source_modified_local)
SELECT coalesce(s.old_id, core.new_id()), current_setting('loader.source')::int, s.company, s.key, current_setting('loader.run'), s.hash,
       coalesce((s.data->>'received_at_hq')::date, current_date),   -- D28; fixed at first load, so it isn't in the update below (D13)
       (SELECT id FROM core.document_type WHERE code = s.data->>'document_type'),
       (SELECT id FROM core.document_status WHERE code = s.data->>'status'),
       s.data->>'document_no',
       (SELECT i.site_id FROM site_key i WHERE i.company = s.company AND i.key = s.data->>'site_key'),
       (s.data->>'occurred')::date,
       (s.data->>'occurred')::timestamp,
       (s.data->>'posted')::timestamp,
       (s.data->>'received_at_hq')::timestamp,
       (SELECT x.id FROM core.employee x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = '' AND x.source_key = s.data->>'employee_key'),
       s.data->>'notes',
       s.data->>'creating_document_ref',
       s.data->'extra',
       (s.data->>'source_modified')::timestamp
FROM changed_adjustment s
ON CONFLICT (source_system_id, source_company, source_key) DO UPDATE SET
       document_type_id = EXCLUDED.document_type_id, status_id = EXCLUDED.status_id, document_no = EXCLUDED.document_no, site_id = EXCLUDED.site_id, business_date = EXCLUDED.business_date, occurred_local = EXCLUDED.occurred_local, posted_local = EXCLUDED.posted_local, source_received_local = EXCLUDED.source_received_local, employee_id = EXCLUDED.employee_id, notes = EXCLUDED.notes, creating_document_ref = EXCLUDED.creating_document_ref, extra = EXCLUDED.extra, source_modified_local = EXCLUDED.source_modified_local,
       last_run_id = EXCLUDED.last_run_id, row_hash = EXCLUDED.row_hash, loaded_local = localtimestamp(0), row_version = c.row_version + 1, is_deleted = false;
UPDATE changed_adjustment s SET old_id = d.id FROM core.adjustment_document d WHERE d.source_system_id = current_setting('loader.source')::int AND d.source_company = s.company AND d.source_key = s.key;
ANALYZE changed_adjustment;
INSERT INTO core.adjustment_document_line (id, document_id, source_system_id, line_no, variant_id, orig_value, adj_value, line_qty, doc_line_qty, doc_line_cost, doc_line_price, doc_line_price_wt)
SELECT core.new_id(), s.document_id, current_setting('loader.source')::int, (s.data->>'line_no')::int, (SELECT x.id FROM core.product_variant x WHERE x.source_system_id = current_setting('loader.source')::int AND x.source_company = '' AND x.source_key = s.data->>'variant_key'),
       (s.data->>'orig_value')::numeric, (s.data->>'adj_value')::numeric, (s.data->>'line_qty')::numeric, (s.data->>'line_qty')::numeric, (s.data->>'cost')::numeric, (s.data->>'price')::numeric, (s.data->>'price_wt')::numeric
FROM (SELECT c.old_id AS document_id, l.value AS data FROM changed_adjustment c, jsonb_array_elements(c.data->'lines') l) s;
UPDATE core.adjustment_document d SET total_orig_ext_cost = t.orig, total_adj_ext_cost = t.adj
FROM (SELECT l.document_id, sum(round(l.orig_value * l.doc_line_cost, 2)) orig, sum(round(l.adj_value * l.doc_line_cost, 2)) adj FROM core.adjustment_document_line l JOIN changed_adjustment c ON c.old_id = l.document_id GROUP BY 1) t
WHERE d.id = t.document_id;
CREATE TEMP TABLE touched ON COMMIT DROP AS SELECT old_id AS document_id, data->>'document_type' AS document_type, was_from, was_to FROM changed_adjustment;
CREATE UNIQUE INDEX ON touched (document_id);
ANALYZE touched;

--## replace
-- A changed document's movements are replaced along with its lines. They keep the document's stock date (D13)
-- and the location's place in the hierarchy as it was when they were first posted (D47). New documents have
-- none, so nothing is looked for: it would mean a probe of every year. For the others, their dates say which.
DO $$
DECLARE first date; last date;
BEGIN
    SELECT min(was_from), max(was_to) INTO first, last FROM touched;
    IF first IS NULL THEN RETURN; END IF;
    EXECUTE format($q$
        WITH gone AS (DELETE FROM core.stock_movement m USING touched t
            WHERE t.document_id = m.document_id AND m.document_type_id IN (SELECT id FROM core.document_type WHERE affects_stock) AND m.stock_date BETWEEN %L AND %L
            RETURNING m.document_id, m.site_id, m.stock_date, m.corporation_id, m.subsidiary_id, m.brand_id, m.country_id, m.region_id, m.sector_id)
        INSERT INTO replaced SELECT * FROM gone $q$, first, last);
END $$;

--## sales_document.movements
-- Receipts: the opposite of the sale (D79). Units come back on a return.
INSERT INTO new_movement
SELECT d.id AS document_id, l.id AS line_id, 'ONE'::text AS side, CASE WHEN l.line_qty < 0 THEN 'RETURN' ELSE 'SALE' END AS movement_type,
       d.document_type_id, d.document_no::text, l.line_no, d.business_date, d.occurred_local::timestamp, d.stock_date, d.site_id::text, NULL::text AS counterpart_site_id, d.workstation_id::text, l.variant_id::text,
       d.customer_id::text, coalesce(l.employee_id, d.employee_id)::text AS employee_id, d.cashier_id::text, l.price_level_id, l.tax_code_id::text,
       -l.line_qty::numeric AS qty, l.doc_line_qty::numeric,
       l.line_cost::numeric, l.doc_line_cost::numeric, -l.line_ext_cost::numeric AS line_ext_cost, -l.doc_line_ext_cost::numeric AS doc_line_ext_cost,
       l.line_orig_price::numeric, l.doc_line_orig_price::numeric, l.line_orig_price_wt::numeric, l.doc_line_orig_price_wt::numeric,
       -l.line_ext_orig_price::numeric AS line_ext_orig_price, -l.doc_line_ext_orig_price::numeric AS doc_line_ext_orig_price,
       -l.line_ext_orig_price_wt::numeric AS line_ext_orig_price_wt, -l.doc_line_ext_orig_price_wt::numeric AS doc_line_ext_orig_price_wt,
       -l.line_ext_discount::numeric AS line_ext_discount, -l.doc_line_ext_discount::numeric AS doc_line_ext_discount,
       -l.line_ext_discount_wt::numeric AS line_ext_discount_wt, -l.doc_line_ext_discount_wt::numeric AS doc_line_ext_discount_wt,
       -l.line_ext_price::numeric AS line_ext_price, -l.doc_line_ext_price::numeric AS doc_line_ext_price,
       -l.line_ext_price_wt::numeric AS line_ext_price_wt, -l.doc_line_ext_price_wt::numeric AS doc_line_ext_price_wt,
       -l.line_ext_tax::numeric AS line_ext_tax, -l.line_ext_margin::numeric AS line_ext_margin, -l.doc_line_ext_margin::numeric AS doc_line_ext_margin
FROM touched t JOIN core.sales_document d ON d.id = t.document_id JOIN core.sales_document_line l ON l.document_id = d.id
WHERE l.affects_stock AND l.variant_id IS NOT NULL;
INSERT INTO unknown_item SELECT count(*) FROM touched t JOIN core.sales_document_line l ON l.document_id = t.document_id WHERE l.affects_stock AND l.variant_id IS NULL;

--## receipt_document.movements
-- Cost only, signed like the quantity; the database rounds it (D81).
INSERT INTO new_movement (document_id, line_id, side, movement_type, document_type_id, document_no, line_no, business_date, occurred_local, stock_date, site_id, counterpart_site_id, workstation_id, variant_id, employee_id,
                          qty, doc_line_qty, doc_line_cost, doc_line_ext_cost, line_ext_price, line_ext_price_wt, line_ext_tax)
SELECT d.id, l.id, CASE WHEN d.slip_flag THEN 'IN' ELSE 'ONE' END, CASE WHEN d.slip_flag THEN 'TRANSFER_IN' WHEN t.document_type = 'VENDOR_RETURN' THEN 'VENDOR_RETURN' ELSE 'RECEIPT' END, d.document_type_id, d.document_no, l.line_no, d.business_date, d.occurred_local, d.stock_date, d.site_id,
       CASE WHEN d.slip_flag THEN (SELECT i.site_id FROM changed_receipt c JOIN site_key i ON i.company = c.data->>'slip_company' AND i.key = c.data->>'slip_site_key' WHERE c.old_id = d.id) END, d.workstation_id, l.variant_id, d.employee_id,
       l.line_qty, l.doc_line_qty, l.doc_line_cost, l.doc_line_ext_cost, 0, 0, 0
FROM touched t JOIN core.receipt_document d ON d.id = t.document_id JOIN core.receipt_document_line l ON l.document_id = d.id
WHERE d.transfer_document_id IS NULL;   -- a transfer's slip moves its stock; the voucher only does when there is no slip (D85)

--## transfer_document.movements
INSERT INTO new_movement (document_id, line_id, side, movement_type, document_type_id, document_no, line_no, business_date, occurred_local, stock_date, site_id, counterpart_site_id, workstation_id, variant_id, employee_id,
                          qty, doc_line_qty, doc_line_cost, doc_line_ext_cost, line_ext_price, line_ext_price_wt, line_ext_tax)
-- Transfers leave one location at once...
SELECT d.id, l.id, 'OUT', 'TRANSFER_OUT', d.document_type_id, d.document_no, l.line_no, d.business_date, d.occurred_local, d.stock_date, d.site_id, d.in_site_id, d.workstation_id, l.variant_id, d.employee_id,
       -l.line_qty, l.doc_line_qty, l.doc_line_cost, -l.line_qty * l.doc_line_cost, 0, 0, 0
FROM touched t JOIN core.transfer_document d ON d.id = t.document_id JOIN core.transfer_document_line l ON l.document_id = d.id
UNION ALL   -- ...and reach the other when it receives them (D84). Until then they are in transit.
SELECT d.id, l.id, 'IN', 'TRANSFER_IN', d.document_type_id, d.document_no, l.line_no, d.business_date, d.occurred_local, d.in_stock_date, d.in_site_id, d.site_id, NULL, l.variant_id, d.employee_id,
       l.received_qty, l.doc_line_qty, l.doc_line_cost, l.received_qty * l.doc_line_cost, 0, 0, 0
FROM touched t JOIN core.transfer_document d ON d.id = t.document_id JOIN core.transfer_document_line l ON l.document_id = d.id
WHERE d.in_stock_date IS NOT NULL;

--## adjustment_document.movements
INSERT INTO new_movement (document_id, line_id, side, movement_type, document_type_id, document_no, line_no, business_date, occurred_local, stock_date, site_id, counterpart_site_id, workstation_id, variant_id, employee_id,
                          qty, doc_line_qty, doc_line_cost, doc_line_ext_cost, line_ext_price, line_ext_price_wt, line_ext_tax)
SELECT d.id, l.id, 'ONE', CASE WHEN t.document_type = 'ADJ_COUNT' THEN 'COUNT_ADJUSTMENT' ELSE 'ADJUSTMENT' END, d.document_type_id, d.document_no, l.line_no, d.business_date, d.occurred_local, d.stock_date, d.site_id, NULL, d.workstation_id, l.variant_id, d.employee_id,
       l.line_qty, l.doc_line_qty, l.doc_line_cost, l.line_qty * l.doc_line_cost, 0, 0, 0
FROM touched t JOIN core.adjustment_document d ON d.id = t.document_id JOIN core.adjustment_document_line l ON l.document_id = d.id;

--## post
-- A line whose item the source no longer has can't move stock here; finish says how many there were.
INSERT INTO unknown_item SELECT count(*) FROM new_movement WHERE variant_id IS NULL;
DELETE FROM new_movement WHERE variant_id IS NULL;
-- Items that aren't stocked have no movement on any document. Receipts already say so per line (affects_stock).
DELETE FROM new_movement m USING core.product_variant v WHERE v.id = m.variant_id AND NOT v.is_inventory AND m.movement_type NOT IN ('SALE', 'RETURN');

-- Post them. The partitions were added before the first document; an opening balance can fall in the one before.
ANALYZE new_movement;
SELECT core.ensure_movement_partition(x.month) FROM (SELECT DISTINCT date_trunc('month', stock_date)::date AS month FROM new_movement ORDER BY 1) x;
INSERT INTO core.stock_movement (id, stock_date, side, source_system_id, movement_type_id, document_type_id, doc_class, document_id, document_line_id, document_no, line_no, business_date, occurred_local,
       corporation_id, subsidiary_id, brand_id, country_id, region_id, sector_id, site_id, site_code, workstation_id, counterpart_site_id,
       variant_id, style_id, upc, sku, category_l1_id, category_l1_code, category_l2_id, category_l2_code, category_l3_id, category_l3_code, vendor_id, vendor_code,
       customer_id, employee_id, cashier_id, price_level_id, tax_code_id, qty, doc_line_qty, line_cost, doc_line_cost, line_ext_cost, doc_line_ext_cost,
       line_orig_price, doc_line_orig_price, line_orig_price_wt, doc_line_orig_price_wt, line_ext_orig_price, doc_line_ext_orig_price, line_ext_orig_price_wt, doc_line_ext_orig_price_wt,
       line_ext_discount, doc_line_ext_discount, line_ext_discount_wt, doc_line_ext_discount_wt, line_ext_price, doc_line_ext_price, line_ext_price_wt, doc_line_ext_price_wt,
       line_ext_tax, line_ext_margin, doc_line_ext_margin, last_run_id)
SELECT core.new_id(), m.stock_date, m.side, current_setting('loader.source')::int, mt.id, dt.id, dt.doc_class, m.document_id, m.line_id, m.document_no, m.line_no, m.business_date, m.occurred_local,
       coalesce(r.corporation_id, s.corporation_id), coalesce(r.subsidiary_id, s.subsidiary_id), coalesce(r.brand_id, s.brand_id), coalesce(r.country_id, s.country_id), coalesce(r.region_id, s.region_id), coalesce(r.sector_id, s.sector_id),
       s.id, s.site_code, m.workstation_id, m.counterpart_site_id,
       v.id, v.style_id, v.upc, v.sku,
       CASE c.level WHEN 1 THEN c.id WHEN 2 THEN p1.id WHEN 3 THEN p2.id END, CASE c.level WHEN 1 THEN c.code WHEN 2 THEN p1.code WHEN 3 THEN p2.code END,
       CASE c.level WHEN 2 THEN c.id WHEN 3 THEN p1.id END, CASE c.level WHEN 2 THEN c.code WHEN 3 THEN p1.code END,
       CASE c.level WHEN 3 THEN c.id END, CASE c.level WHEN 3 THEN c.code END, ve.id, ve.vendor_code,
       m.customer_id, coalesce(m.employee_id, '00000000000000000000000000'), m.cashier_id, m.price_level_id, m.tax_code_id, m.qty, m.doc_line_qty, m.line_cost, m.doc_line_cost, m.line_ext_cost, m.doc_line_ext_cost,
       m.line_orig_price, m.doc_line_orig_price, m.line_orig_price_wt, m.doc_line_orig_price_wt, m.line_ext_orig_price, m.doc_line_ext_orig_price, m.line_ext_orig_price_wt, m.doc_line_ext_orig_price_wt,
       m.line_ext_discount, m.doc_line_ext_discount, m.line_ext_discount_wt, m.doc_line_ext_discount_wt, m.line_ext_price, m.doc_line_ext_price, m.line_ext_price_wt, m.doc_line_ext_price_wt,
       m.line_ext_tax, m.line_ext_margin, m.doc_line_ext_margin, current_setting('loader.run')
FROM new_movement m
JOIN core.movement_type mt ON mt.code = m.movement_type
JOIN core.document_type dt ON dt.id = m.document_type_id
JOIN core.site s ON s.id = m.site_id
JOIN core.product_variant v ON v.id = m.variant_id
LEFT JOIN (SELECT DISTINCT ON (document_id, site_id) * FROM replaced ORDER BY document_id, site_id) r ON r.document_id = m.document_id AND r.site_id = m.site_id
LEFT JOIN core.style sy ON sy.id = v.style_id
LEFT JOIN core.product_category c ON c.id = coalesce(v.category_id, sy.category_id)
LEFT JOIN core.product_category p1 ON p1.id = c.parent_id
LEFT JOIN core.product_category p2 ON p2.id = p1.parent_id
LEFT JOIN core.vendor ve ON ve.id = coalesce(v.vendor_id, sy.vendor_id);
INSERT INTO counts SELECT 'stock_movement', (SELECT count(*) FROM new_movement) - (SELECT count(*) FROM replaced), (SELECT count(*) FROM replaced), 0;

-- Days already in a snapshot that this changed: the snapshot routine recalculates them (R8.1 item 7).
INSERT INTO core.stock_snapshot_dirty (site_id, stock_date, reason)
SELECT DISTINCT x.site_id, x.stock_date, 'LATE_POLL' FROM (SELECT site_id, stock_date FROM new_movement UNION SELECT site_id, stock_date FROM replaced) x
JOIN core.site_snapshot_state st ON st.site_id = x.site_id AND x.stock_date <= st.last_snapshot_date
ON CONFLICT DO NOTHING;

--## stock_position
CREATE TEMP TABLE position ON COMMIT DROP AS
SELECT i.site_id::text, v.id::text AS variant_id, s.company, s.data->>'site_key' AS site_key, s.data, s.hash
FROM staged s JOIN site_key i ON i.company = s.company AND i.key = s.data->>'site_key'
JOIN core.product_variant v ON v.source_system_id = current_setting('loader.source')::int AND v.source_company = '' AND v.source_key = s.data->>'variant_key'
WHERE s.entity = 'stock_position';
CREATE UNIQUE INDEX ON position (site_id, variant_id);
ANALYZE position;
WITH x AS (
    INSERT INTO core.stock_position AS c (site_id, variant_id, source_system_id, source_on_hand_qty, on_order_qty, min_qty, max_qty, unit_cost, last_cost, supplier_cost, last_run_id, row_hash)
    SELECT p.site_id, p.variant_id, current_setting('loader.source')::int, (p.data->>'on_hand')::numeric, (p.data->>'on_order')::numeric, (p.data->>'min_qty')::numeric, (p.data->>'max_qty')::numeric,
           (p.data->>'cost')::numeric, (p.data->>'last_cost')::numeric, (p.data->>'supplier_cost')::numeric, current_setting('loader.run'), p.hash
    FROM position p
    ON CONFLICT (site_id, variant_id) DO UPDATE SET
           source_on_hand_qty = EXCLUDED.source_on_hand_qty, on_order_qty = EXCLUDED.on_order_qty, min_qty = EXCLUDED.min_qty, max_qty = EXCLUDED.max_qty,
           unit_cost = EXCLUDED.unit_cost, last_cost = EXCLUDED.last_cost, supplier_cost = EXCLUDED.supplier_cost, last_run_id = EXCLUDED.last_run_id, row_hash = EXCLUDED.row_hash, loaded_local = localtimestamp(0)
    WHERE c.source_system_id = EXCLUDED.source_system_id AND c.row_hash IS DISTINCT FROM EXCLUDED.row_hash RETURNING xmax = 0 AS added)
INSERT INTO counts SELECT 'stock_position', count(*) FILTER (WHERE added), count(*) FILTER (WHERE NOT added), (SELECT count(*) FROM position) - count(*) FROM x;
INSERT INTO seen_position SELECT p.site_id, p.variant_id, p.company, p.site_key, (p.data->>'on_hand')::numeric, (p.data->>'cost')::numeric FROM position p;

--## finish
-- Reversals point at what they reverse, and back. Either may come first, so this waits for all of them.
CREATE TEMP TABLE reversal ON COMMIT DROP AS
SELECT r.id, o.id AS original_id FROM incoming s
JOIN core.sales_document r ON r.source_system_id = current_setting('loader.source')::int AND r.source_company = s.company AND r.source_key = s.key
JOIN core.sales_document o ON o.source_system_id = current_setting('loader.source')::int AND o.source_company = s.company AND o.source_key = s.data->>'reverses_key'
WHERE s.entity = 'sales_document' AND s.data->>'reverses_key' IS NOT NULL;
UPDATE core.sales_document d SET reverses_document_id = v.original_id FROM reversal v WHERE d.id = v.id AND d.reverses_document_id IS DISTINCT FROM v.original_id;
UPDATE core.sales_document d SET reversed_by_document_id = v.id FROM reversal v WHERE d.id = v.original_id AND d.reversed_by_document_id IS DISTINCT FROM v.id;
DROP TABLE reversal;
CREATE TEMP TABLE reversal ON COMMIT DROP AS
SELECT r.id, o.id AS original_id FROM incoming s
JOIN core.receipt_document r ON r.source_system_id = current_setting('loader.source')::int AND r.source_company = s.company AND r.source_key = s.key
JOIN core.receipt_document o ON o.source_system_id = current_setting('loader.source')::int AND o.source_company = s.company AND o.source_key = s.data->>'reverses_key'
WHERE s.entity = 'receipt_document' AND s.data->>'reverses_key' IS NOT NULL;
UPDATE core.receipt_document d SET reverses_document_id = v.original_id FROM reversal v WHERE d.id = v.id AND d.reverses_document_id IS DISTINCT FROM v.original_id;
UPDATE core.receipt_document d SET reversed_by_document_id = v.id FROM reversal v WHERE d.id = v.original_id AND d.reversed_by_document_id IS DISTINCT FROM v.id;
DROP TABLE reversal;
CREATE TEMP TABLE reversal ON COMMIT DROP AS
SELECT r.id, o.id AS original_id FROM incoming s
JOIN core.transfer_document r ON r.source_system_id = current_setting('loader.source')::int AND r.source_company = s.company AND r.source_key = s.key
JOIN core.transfer_document o ON o.source_system_id = current_setting('loader.source')::int AND o.source_company = s.company AND o.source_key = s.data->>'reverses_key'
WHERE s.entity = 'transfer_document' AND s.data->>'reverses_key' IS NOT NULL;
UPDATE core.transfer_document d SET reverses_document_id = v.original_id FROM reversal v WHERE d.id = v.id AND d.reverses_document_id IS DISTINCT FROM v.original_id;
UPDATE core.transfer_document d SET reversed_by_document_id = v.id FROM reversal v WHERE d.id = v.original_id AND d.reversed_by_document_id IS DISTINCT FROM v.id;
DROP TABLE reversal;

-- ASNs gone from the source without being received (D86).
CREATE TEMP TABLE closed_asn ON COMMIT DROP AS
SELECT d.id, NULL::text AS receipt_id FROM asn a JOIN core.order_document d ON d.id = a.id
WHERE d.order_status NOT IN ('FULFILLED', 'CANCELLED')
  AND EXISTS (SELECT 1 FROM incoming s WHERE s.entity = 'subsidiary' AND s.company = d.source_company)   -- a run that read this company
  AND NOT EXISTS (SELECT 1 FROM incoming s WHERE s.entity = 'order_document' AND s.company = d.source_company AND s.key = d.source_key)
  AND NOT EXISTS (SELECT 1 FROM core.receipt_document r WHERE r.asn_document_id = d.id);
UPDATE core.order_document_line l SET fulfilled_qty = x.got, cancelled_qty = greatest(x.ordered_qty - x.got, 0)
FROM (SELECT q.id, q.ordered_qty, CASE WHEN q.is_last THEN greatest(q.received - q.before, 0) ELSE least(q.ordered_qty, greatest(q.received - q.before, 0)) END AS got
      FROM (SELECT l.id, l.ordered_qty, coalesce((SELECT sum(r.line_qty) FROM core.receipt_document_line r WHERE r.document_id = c.receipt_id AND r.variant_id = l.variant_id), 0) AS received,
                   coalesce(sum(l.ordered_qty) OVER (PARTITION BY l.document_id, l.variant_id ORDER BY l.line_no ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS before,
                   lead(l.id) OVER (PARTITION BY l.document_id, l.variant_id ORDER BY l.line_no) IS NULL AS is_last
            FROM closed_asn c JOIN core.order_document_line l ON l.document_id = c.id) q) x
WHERE l.id = x.id;
UPDATE core.order_line_allocation a SET fulfilled_qty = l.fulfilled_qty, cancelled_qty = l.cancelled_qty FROM core.order_document_line l JOIN closed_asn c ON c.id = l.document_id WHERE a.line_id = l.id;
UPDATE core.order_document d SET order_status = CASE WHEN c.receipt_id IS NULL THEN 'CANCELLED' ELSE 'FULFILLED' END, is_active = false, loaded_local = localtimestamp(0), row_version = d.row_version + 1, last_run_id = current_setting('loader.run'), row_hash = NULL
FROM closed_asn c WHERE d.id = c.id;

-- An item the source no longer lists at a store has no on hand there.
DELETE FROM core.stock_position c WHERE c.source_system_id = current_setting('loader.source')::int AND EXISTS (SELECT 1 FROM seen_position p WHERE p.site_id = c.site_id)
    AND NOT EXISTS (SELECT 1 FROM seen_position p WHERE p.site_id = c.site_id AND p.variant_id = c.variant_id);

INSERT INTO sync.sync_error (id, run_id, severity, error_kind, entity, message)
SELECT core.new_id(), current_setting('loader.run'), 'WARNING', 'UNKNOWN_ITEM', 'stock_movement', x.n || ' document lines refer to items the source no longer has. They have no stock movement.'
FROM (SELECT sum(n) AS n FROM unknown_item) x WHERE x.n > 0;

-- Source codes nobody has mapped yet: loaded as Unmapped, and reported.
INSERT INTO sync.sync_error (id, run_id, severity, error_kind, entity, source_key, message)
SELECT core.new_id(), current_setting('loader.run'), 'WARNING', 'UNMAPPED_CODE', 'tender_type', t.source_tender_code, count(*) || ' payments use tender type ' || t.source_tender_code || ', which has no mapping.'
FROM core.sales_tender t WHERE t.source_system_id = current_setting('loader.source')::int AND t.tender_type_id = 0 GROUP BY t.source_tender_code;

--## opening
-- Opening balances: once per location, the difference between the source's on hand and every movement there
-- (so it comes after all of them), dated the day before the first. Later differences show as on_hand_diff.
CREATE TEMP TABLE opening ON COMMIT DROP AS
SELECT core.new_id() AS id, o.*, coalesce((SELECT min(m.stock_date) FROM core.stock_movement m WHERE m.site_id = o.site_id) - 1, current_date) AS opening_date
FROM (SELECT DISTINCT p.site_id, p.company, p.site_key FROM seen_position p) o
WHERE NOT EXISTS (SELECT 1 FROM core.stock_balance_document d WHERE d.site_id = o.site_id AND d.mode = 'OPENING');
INSERT INTO core.stock_balance_document (id, source_system_id, source_company, source_key, last_run_id, document_type_id, document_no, status_id, mode, site_id, business_date, occurred_local, stock_date, notes)
SELECT o.id, current_setting('loader.source')::int, o.company, 'OPENING:' || o.site_key, current_setting('loader.run'), (SELECT id FROM core.document_type WHERE code = 'STOCK_BALANCE'), 'OPENING',
       (SELECT id FROM core.document_status WHERE code = 'POSTED'), 'OPENING', o.site_id, o.opening_date, o.opening_date, o.opening_date, 'Opening balance: the source''s on hand less the documents loaded with it.'
FROM opening o;
INSERT INTO core.stock_balance_document_line (id, document_id, source_system_id, line_no, variant_id, before_qty, target_qty, doc_line_cost, extra)
SELECT core.new_id(), o.id, current_setting('loader.source')::int, row_number() OVER (PARTITION BY o.id ORDER BY x.variant_id), x.variant_id, x.before_qty, coalesce(x.target_qty, 0), x.cost,
       CASE WHEN x.target_qty IS NULL THEN '{"not_in_source": true}'::jsonb END   -- sold here, but the source keeps no quantity for it
FROM opening o JOIN (
    SELECT coalesce(p.site_id, m.site_id) AS site_id, coalesce(p.variant_id, m.variant_id) AS variant_id, coalesce(m.qty, 0) AS before_qty, p.on_hand AS target_qty,
           coalesce(p.cost, (SELECT v.cost FROM core.product_variant v WHERE v.id = m.variant_id), 0) AS cost
    FROM (SELECT p.* FROM seen_position p JOIN opening o ON o.site_id = p.site_id) p FULL JOIN (
        SELECT m.site_id::text, m.variant_id::text, sum(m.qty) AS qty FROM core.stock_movement m JOIN opening o ON o.site_id = m.site_id GROUP BY 1, 2) m ON m.site_id = p.site_id AND m.variant_id = p.variant_id) x ON x.site_id = o.site_id;
UPDATE core.stock_balance_document d SET line_count = t.n, net_qty_change = t.qty
FROM (SELECT l.document_id, count(*) n, sum(l.line_qty) qty FROM core.stock_balance_document_line l JOIN opening o ON o.id = l.document_id GROUP BY 1) t WHERE d.id = t.document_id;
INSERT INTO new_movement (document_id, line_id, side, movement_type, document_type_id, document_no, line_no, business_date, occurred_local, stock_date, site_id, variant_id, qty, doc_line_qty, doc_line_cost, doc_line_ext_cost, line_ext_price, line_ext_price_wt, line_ext_tax)
SELECT d.id, l.id, 'ONE', 'OPENING_BALANCE', d.document_type_id, d.document_no, l.line_no, d.business_date, d.occurred_local, d.stock_date, d.site_id, l.variant_id, l.line_qty, l.line_qty, l.doc_line_cost, l.line_qty * l.doc_line_cost, 0, 0, 0
FROM opening o JOIN core.stock_balance_document d ON d.id = o.id JOIN core.stock_balance_document_line l ON l.document_id = d.id WHERE l.line_qty <> 0;
