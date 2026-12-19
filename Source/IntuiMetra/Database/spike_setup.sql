-- =============================================================================
-- IntuiMetra Central shell spike: database setup (design note M2–M4, §4.2).
-- Run once against the sample database `intuiforge` (PostgreSQL 18, port 5433) as a
-- superuser, with the two login passwords passed as psql variables:
--   psql -h localhost -p 5433 -U postgres -d intuiforge
--        -v app_pw=... -v reader_pw=... -f spike_setup.sql
-- Re-runnable. Spike only: the real Custom View tables come with O-M2.
-- =============================================================================

\set ON_ERROR_STOP on

-- 1. Custom Views (spike table) ------------------------------------------------
CREATE TABLE IF NOT EXISTS metra.custom_view (
    code             core.code_t PRIMARY KEY,          -- stable identifier, used in URLs (M33)
    name             varchar(100) NOT NULL,
    folder           varchar(100),
    draft_xml        text,                              -- edited by the designer
    published_xml    text,                              -- what the viewer and automation use
    created_local    core.local_ts NOT NULL DEFAULT localtimestamp(0),
    modified_local   core.local_ts NOT NULL DEFAULT localtimestamp(0),
    published_local  core.local_ts
);
COMMENT ON TABLE metra.custom_view IS
    'Spike: IntuiMetra Custom Views. Draft edited by IntuiMetra Central''s web designer; published copy shown by the web viewer.';

-- 2. Reporting views (§4.2): the only objects dashboards can see --------------------
CREATE SCHEMA IF NOT EXISTS report;
COMMENT ON SCHEMA report IS 'IntuiMetra reporting views: the semantic layer dashboards and AI agents use.';

CREATE OR REPLACE VIEW report.sales_daily AS
SELECT s.business_date,
       s.site_code,
       st.name                         AS site_name,
       b.name                          AS brand_name,
       s.category_l1_code              AS category,
       sum(s.units)::numeric(19,3)     AS units,
       sum(s.net_sales)::numeric(19,2) AS net_sales,
       sum(s.gross_sales)::numeric(19,2) AS gross_sales,
       sum(s.cost)::numeric(19,2)      AS cost,
       sum(s.margin)::numeric(19,2)    AS margin
FROM core.v_sales_line s
JOIN core.site st ON st.id = s.site_id
LEFT JOIN core.brand b ON b.id = s.brand_id
GROUP BY s.business_date, s.site_code, st.name, b.name, s.category_l1_code;

COMMENT ON VIEW report.sales_daily IS
    'Sales by business day, site and top-level category. One row per day x site x category. Amounts are positive for sales, negative for returns; sums of rounded lines (D79).';
COMMENT ON COLUMN report.sales_daily.business_date IS 'Trading day of the sale (the store''s business date, local time).';
COMMENT ON COLUMN report.sales_daily.site_code     IS 'Store code, e.g. ALB.';
COMMENT ON COLUMN report.sales_daily.site_name     IS 'Store name.';
COMMENT ON COLUMN report.sales_daily.brand_name    IS 'Brand (chain or franchise) the sale was made under.';
COMMENT ON COLUMN report.sales_daily.category      IS 'Top-level product category code.';
COMMENT ON COLUMN report.sales_daily.units         IS 'Units sold, net of returns.';
COMMENT ON COLUMN report.sales_daily.net_sales     IS 'Sales excluding tax, after discounts, in the site''s currency.';
COMMENT ON COLUMN report.sales_daily.gross_sales   IS 'Sales including tax.';
COMMENT ON COLUMN report.sales_daily.cost          IS 'Cost of the units sold, as the source system reported it (D11).';
COMMENT ON COLUMN report.sales_daily.margin        IS 'net_sales minus cost.';

-- core.v_on_hand calls core.audit_on_hand_set(), which runs with the caller's rights, so
-- the view reads it through a SECURITY DEFINER function: the reader still sees nothing in core.
CREATE OR REPLACE FUNCTION report.on_hand_rows()
RETURNS TABLE (site_id core.id_t, variant_id core.id_t, on_hand_qty core.qty_t)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, core AS $$
    SELECT site_id, variant_id, on_hand_qty FROM core.v_on_hand
$$;
REVOKE ALL ON FUNCTION report.on_hand_rows() FROM PUBLIC;

CREATE OR REPLACE VIEW report.on_hand AS
SELECT st.site_code,
       st.name               AS site_name,
       sy.style_code,
       sy.description1       AS style_description,
       v.size,
       v.attribute,
       v.sku,
       v.upc,
       oh.on_hand_qty::numeric(19,3) AS on_hand_qty,
       (oh.on_hand_qty * v.cost)::numeric(19,2) AS on_hand_cost
FROM report.on_hand_rows() oh
JOIN core.site st ON st.id = oh.site_id
JOIN core.product_variant v ON v.id = oh.variant_id
LEFT JOIN core.style sy ON sy.id = v.style_id;

COMMENT ON VIEW report.on_hand IS
    'Current stock on hand by site and item (variant). One row per site x item. Uses the source system''s figure where it reports one, else the stock audit.';
COMMENT ON COLUMN report.on_hand.site_code         IS 'Store code, e.g. ALB.';
COMMENT ON COLUMN report.on_hand.site_name         IS 'Store name.';
COMMENT ON COLUMN report.on_hand.style_code        IS 'Style code (the product, before size and colour).';
COMMENT ON COLUMN report.on_hand.style_description IS 'Style description.';
COMMENT ON COLUMN report.on_hand.size              IS 'Size.';
COMMENT ON COLUMN report.on_hand.attribute         IS 'Colour or other attribute.';
COMMENT ON COLUMN report.on_hand.sku               IS 'SKU (ALU).';
COMMENT ON COLUMN report.on_hand.upc               IS 'Barcode.';
COMMENT ON COLUMN report.on_hand.on_hand_qty       IS 'Units on hand now.';
COMMENT ON COLUMN report.on_hand.on_hand_cost      IS 'on_hand_qty x current item cost.';

-- 3. Login roles ---------------------------------------------------------------------
DO $$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'intuimetra_app') THEN
        CREATE ROLE intuimetra_app LOGIN;
    END IF;
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'intuimetra_reader') THEN
        CREATE ROLE intuimetra_reader LOGIN;
    END IF;
END $$;
ALTER ROLE intuimetra_app    PASSWORD :'app_pw';
ALTER ROLE intuimetra_reader PASSWORD :'reader_pw';

-- Server metadata role: Custom Views only.
GRANT CONNECT ON DATABASE intuiforge TO intuimetra_app, intuimetra_reader;
GRANT USAGE ON SCHEMA metra TO intuimetra_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON metra.custom_view TO intuimetra_app;

-- Dashboard role (the `IntuiMetra` connection, M6a): the reporting views and nothing else.
-- Views run with their owner's rights, so the role needs no access to core.
REVOKE ALL ON SCHEMA core, metra, sync, stage, pos FROM intuimetra_reader;
GRANT USAGE ON SCHEMA report TO intuimetra_reader;
GRANT SELECT ON ALL TABLES IN SCHEMA report TO intuimetra_reader;
GRANT EXECUTE ON FUNCTION report.on_hand_rows() TO intuimetra_reader;
