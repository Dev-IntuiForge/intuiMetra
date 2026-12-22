-- IntuiMetra.Loader: staged agent rows -> core. One transaction, set-based, re-runnable.
-- A row whose content hash hasn't changed is left alone. Changed documents replace their lines.
-- Only rows of the run's own source system are ever touched. {src} is its src_* schema.
CREATE TEMP TABLE staged ON COMMIT DROP AS
SELECT seq, entity, coalesce(company, '') AS company, key, data, sha256(convert_to(data::text, 'UTF8')) AS hash FROM incoming;
CREATE UNIQUE INDEX ON staged (entity, company, key);
ANALYZE staged;

-- Lookups the source owns by code ------------------------------------------------
WITH x AS (
    INSERT INTO core.season (code, name, start_date, end_date)
    SELECT s.data->>'code', coalesce(s.data->>'name', s.data->>'code'), (s.data->>'start_date')::date, (s.data->>'end_date')::date FROM staged s WHERE s.entity = 'season'
    ON CONFLICT (code) DO UPDATE SET name = EXCLUDED.name, start_date = EXCLUDED.start_date, end_date = EXCLUDED.end_date, row_version = season.row_version + 1
    WHERE (season.name, season.start_date, season.end_date) IS DISTINCT FROM (EXCLUDED.name, EXCLUDED.start_date, EXCLUDED.end_date) RETURNING xmax = 0 AS added)
INSERT INTO counts SELECT 'season', count(*) FILTER (WHERE added), count(*) FILTER (WHERE NOT added), (SELECT count(*) FROM staged WHERE entity = 'season') - count(*) FROM x;

WITH x AS (
    INSERT INTO core.subsidiary (code, name) SELECT s.company, s.data->>'name' FROM staged s WHERE s.entity = 'subsidiary'
    ON CONFLICT (code) DO UPDATE SET name = EXCLUDED.name, row_version = subsidiary.row_version + 1 WHERE subsidiary.name <> EXCLUDED.name RETURNING xmax = 0 AS added)
INSERT INTO counts SELECT 'subsidiary', count(*) FILTER (WHERE added), count(*) FILTER (WHERE NOT added), (SELECT count(*) FROM staged WHERE entity = 'subsidiary') - count(*) FROM x;

-- Sites: found through their source identifier (D69), so an admin can merge or rename them ---------
CREATE TEMP TABLE site_key ON COMMIT DROP AS
SELECT i.source_company::text AS company, i.value::text AS key, i.site_id FROM core.site_identifier i
JOIN core.site_identifier_type t ON t.id = i.identifier_type_id AND t.code = 'SOURCE_STORE_NO' WHERE i.source_system_id = current_setting('loader.source')::int AND i.valid_to IS NULL;
CREATE UNIQUE INDEX ON site_key (company, key);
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

-- Masters -----------------------------------------------------------------------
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

WITH x AS (
    INSERT INTO core.product_variant AS c (id, source_system_id, source_company, source_key, last_run_id, row_hash, style_id, item_no, upc, sku, description, size, attribute, category_id, vendor_id, cost, last_cost, supplier_cost, first_received_local, last_received_local, last_sold_local, is_active, source_modified_local)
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
           (s.data->>'source_modified')::timestamp
    FROM staged s WHERE s.entity = 'product_variant'
    ON CONFLICT (source_system_id, source_company, source_key) DO UPDATE SET
           style_id = EXCLUDED.style_id, item_no = EXCLUDED.item_no, upc = EXCLUDED.upc, sku = EXCLUDED.sku, description = EXCLUDED.description, size = EXCLUDED.size, attribute = EXCLUDED.attribute, category_id = EXCLUDED.category_id, vendor_id = EXCLUDED.vendor_id, cost = EXCLUDED.cost, last_cost = EXCLUDED.last_cost, supplier_cost = EXCLUDED.supplier_cost, first_received_local = EXCLUDED.first_received_local, last_received_local = EXCLUDED.last_received_local, last_sold_local = EXCLUDED.last_sold_local, is_active = EXCLUDED.is_active, source_modified_local = EXCLUDED.source_modified_local,
           last_run_id = EXCLUDED.last_run_id, row_hash = EXCLUDED.row_hash, loaded_local = localtimestamp(0), row_version = c.row_version + 1, is_placeholder = false, is_deleted = false
    WHERE c.row_hash IS DISTINCT FROM EXCLUDED.row_hash RETURNING xmax = 0 AS added)
INSERT INTO counts SELECT 'product_variant', count(*) FILTER (WHERE added), count(*) FILTER (WHERE NOT added), (SELECT count(*) FROM staged s WHERE s.entity = 'product_variant') - count(*) FROM x;

-- A document can't wait for its site: stop rather than drop it silently.
DO $$
DECLARE missing text;
BEGIN
    SELECT string_agg(DISTINCT s.company || '/' || (s.data->>'site_key'), ', ') INTO missing FROM staged s
    WHERE s.entity IN ('order_document', 'sales_document') AND NOT EXISTS (SELECT 1 FROM site_key k WHERE k.company = s.company AND k.key = s.data->>'site_key');
    IF missing IS NOT NULL THEN RAISE EXCEPTION 'Documents refer to stores that were not loaded: %', missing; END IF;
END $$;

-- Orders (D83) -------------------------------------------------------------------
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
       (s.data->>'ship_date')::date,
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
       (SELECT x.id FROM core.season x JOIN staged z ON z.entity = 'season' AND z.key = s.data->>'season_key' AND x.code = z.data->>'code'),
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
       jsonb_strip_nulls(jsonb_build_object('approval_code', s.data->'approval_code'))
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

-- Receipts -----------------------------------------------------------------------
CREATE TEMP TABLE changed_sale ON COMMIT DROP AS
SELECT s.*, d.id AS old_id FROM staged s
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
       (s.data->>'received_at_hq')::date,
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
           WHERE l.counts_as_sale OR (c.data->>'till_event' = 'true' AND coalesce(l.kit_role, '') NOT IN ('PACKAGE_ITEM', 'BROKEN_KIT')) GROUP BY 1) t ON t.document_id = c.old_id
WHERE d.id = c.old_id;
-- Reversals point at what they reverse, and back. The original may have arrived in an earlier run.
UPDATE core.sales_document r SET reverses_document_id = o.id
FROM changed_sale c JOIN core.sales_document o ON o.source_system_id = current_setting('loader.source')::int AND o.source_company = c.company AND o.source_key = c.data->>'reverses_key'
WHERE r.id = c.old_id;
UPDATE core.sales_document o SET reversed_by_document_id = r.id FROM core.sales_document r
WHERE r.reverses_document_id = o.id AND r.source_system_id = current_setting('loader.source')::int AND o.reversed_by_document_id IS DISTINCT FROM r.id;

-- Source codes nobody has mapped yet: loaded as Unmapped, and reported.
INSERT INTO sync.sync_error (id, run_id, severity, error_kind, entity, source_key, message)
SELECT core.new_id(), current_setting('loader.run'), 'WARNING', 'UNMAPPED_CODE', 'tender_type', t.source_tender_code, count(*) || ' payments use tender type ' || t.source_tender_code || ', which has no mapping.'
FROM core.sales_tender t WHERE t.source_system_id = current_setting('loader.source')::int AND t.tender_type_id = 0 GROUP BY t.source_tender_code;
