-- =============================================================================
-- IntuiMetra Central shell spike: database setup (design note M2–M4, §4.2).
-- Run once against the sample database `intuiforge` (PostgreSQL 18, port 5433) as a
-- superuser, with the two login passwords passed as psql variables:
--   psql -h localhost -p 5433 -U postgres -d intuiforge
--        -v app_pw=... -v reader_pw=... -v author_pw=... -f spike_setup.sql
-- Re-runnable. Spike only: the real Custom View tables come with O-M2.
-- =============================================================================

\set ON_ERROR_STOP on

-- 1. Custom Views (spike table) ------------------------------------------------
CREATE TABLE IF NOT EXISTS metra.custom_view (
    code             core.code_t PRIMARY KEY,          -- stable identifier, used in URLs (M33)
    name             varchar(100) NOT NULL,
    folder           varchar(100),                      -- "Category/Subcategory" in the viewer's lists
    dashboard_xml    text,                              -- saved by the designer; what the viewer shows
    created_local    core.local_ts NOT NULL DEFAULT localtimestamp(0),
    modified_local   core.local_ts NOT NULL DEFAULT localtimestamp(0)
);

-- Reporting views (the `IntuiMetra` connection reads only these) and the two spike logins.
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
COMMENT ON COLUMN report.sales_daily.cost          IS 'Cost of the units sold, as the retail system reported it.';
COMMENT ON COLUMN report.sales_daily.margin        IS 'Net sales less cost.';

-- core.v_on_hand calls core.audit_on_hand_set(), which runs with the caller's rights, so
-- the view reads it through a SECURITY DEFINER function: the reader still sees nothing in core.
CREATE OR REPLACE FUNCTION report.on_hand_rows()
RETURNS TABLE (site_id core.id_t, variant_id core.id_t, on_hand_qty core.qty_t)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, core
-- A SQL-standard body (not a quoted string) makes PostgreSQL record that this reads
-- core.v_on_hand, so automatic refresh (M36) can trace changes through to report.on_hand.
BEGIN ATOMIC
    SELECT site_id, variant_id, on_hand_qty FROM core.v_on_hand;
END;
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
COMMENT ON COLUMN report.on_hand.on_hand_cost      IS 'Units on hand at the item''s current cost.';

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

-- Owners (M11, O-M13): every user, user group and location that can own a Custom View, with
-- one name space. A name is unique across all three kinds, so a view's owner list needs no
-- prefixes; the type says what the owner is. ref_id points back at the source row.
CREATE TABLE IF NOT EXISTS metra.owner (
    id               bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    owner_type       varchar(10) NOT NULL CHECK (owner_type IN ('user', 'group', 'location')),
    name             varchar(100) NOT NULL,
    ref_id           varchar(40) NOT NULL,              -- app_user.id, user_group.id or site.id
    created_local    core.local_ts NOT NULL DEFAULT localtimestamp(0),
    UNIQUE (owner_type, ref_id)
);
CREATE UNIQUE INDEX IF NOT EXISTS owner_name_uq ON metra.owner (lower(name));
COMMENT ON TABLE metra.owner IS
    'Spike: users, user groups and locations that can own a Custom View. Names are unique across all three (case ignored), so an owner is identified by name alone.';

-- Who a Custom View is for. No rows = published, visible to all users. Several owners widen
-- the audience: a user sees the view if they are an owner, are in an owner group or work at
-- an owner location.
DO $$
BEGIN
    -- Earlier spike layout keyed owners as text with UG_ / LOC_ prefixes.
    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_schema = 'metra' AND table_name = 'custom_view_owner' AND column_name = 'owner') THEN
        ALTER TABLE metra.custom_view_owner RENAME TO custom_view_owner_old;
    END IF;
END $$;

CREATE TABLE IF NOT EXISTS metra.custom_view_owner (
    custom_view_code core.code_t NOT NULL REFERENCES metra.custom_view (code) ON DELETE CASCADE,
    owner_id         bigint NOT NULL REFERENCES metra.owner (id),
    PRIMARY KEY (custom_view_code, owner_id)
);
COMMENT ON TABLE metra.custom_view_owner IS
    'Spike: the owners of each Custom View. None = published to all users.';

-- Registers any user, group or location not yet in metra.owner. Preferred names: login_name,
-- group code, site code. A name already taken (by any kind) is never reused: a location
-- falls back to its site name, then anything falls back to name_type (and a number).
-- Users and groups made in IntuiMetra itself should be refused a taken name when created.
CREATE OR REPLACE FUNCTION metra.sync_owners() RETURNS integer
LANGUAGE plpgsql SECURITY DEFINER SET search_path = metra, core, pg_temp AS $fn$
DECLARE
    r record;
    candidate text;
    added integer := 0;
    n integer;
BEGIN
    FOR r IN
        SELECT 'group' AS owner_type, g.id AS ref_id, g.code AS name1, g.name AS name2, 1 AS ord FROM metra.user_group g
        UNION ALL
        SELECT 'location', s.id, s.site_code, s.name, 2 FROM core.site s
        UNION ALL
        SELECT 'user', u.id, u.login_name, NULL, 3 FROM metra.app_user u
        ORDER BY 5, 3
    LOOP
        CONTINUE WHEN EXISTS (SELECT 1 FROM metra.owner o WHERE o.owner_type = r.owner_type AND o.ref_id = r.ref_id);
        candidate := r.name1;
        IF EXISTS (SELECT 1 FROM metra.owner WHERE lower(name) = lower(candidate)) AND r.owner_type = 'location' AND r.name2 IS NOT NULL THEN
            candidate := r.name2;
        END IF;
        IF EXISTS (SELECT 1 FROM metra.owner WHERE lower(name) = lower(candidate)) THEN
            candidate := r.name1 || '_' || r.owner_type;
            n := 2;
            WHILE EXISTS (SELECT 1 FROM metra.owner WHERE lower(name) = lower(candidate)) LOOP
                candidate := r.name1 || '_' || r.owner_type || n;
                n := n + 1;
            END LOOP;
        END IF;
        INSERT INTO metra.owner (owner_type, name, ref_id) VALUES (r.owner_type, candidate, r.ref_id);
        added := added + 1;
    END LOOP;
    RETURN added;
END
$fn$;
REVOKE ALL ON FUNCTION metra.sync_owners() FROM PUBLIC;

SELECT metra.sync_owners();

DO $$
BEGIN
    IF to_regclass('metra.custom_view_owner_old') IS NOT NULL THEN
        INSERT INTO metra.custom_view_owner (custom_view_code, owner_id)
        SELECT x.custom_view_code, o.id
        FROM metra.custom_view_owner_old x
        JOIN metra.owner o ON
             (x.owner ILIKE 'UG\_%'  AND o.owner_type = 'group'    AND lower(o.name) = lower(substr(x.owner, 4))) OR
             (x.owner ILIKE 'LOC\_%' AND o.owner_type = 'location' AND lower(o.name) = lower(substr(x.owner, 5))) OR
             (x.owner NOT ILIKE 'UG\_%' AND x.owner NOT ILIKE 'LOC\_%' AND o.owner_type = 'user' AND lower(o.name) = lower(x.owner))
        ON CONFLICT DO NOTHING;
        DROP TABLE metra.custom_view_owner_old;
    END IF;
END $$;

COMMENT ON TABLE metra.custom_view IS
    'Spike: IntuiMetra Custom Views. Saved by IntuiMetra Central''s web designer. A view with no owners (metra.custom_view_owner) is published, visible to all users.';
GRANT SELECT, INSERT, UPDATE, DELETE ON metra.custom_view, metra.custom_view_owner TO intuimetra_app;
GRANT SELECT ON metra.owner TO intuimetra_app;
GRANT EXECUTE ON FUNCTION metra.sync_owners() TO intuimetra_app;
-- Owner choices in the designer's Settings.
GRANT SELECT ON metra.app_user, metra.user_group, metra.user_group_member TO intuimetra_app;
GRANT USAGE ON SCHEMA core TO intuimetra_app;
GRANT SELECT ON core.site TO intuimetra_app;

-- Dashboard role (the `IntuiMetra` connection, M6a): the reporting views, and core read-only
-- (M47, section at the end). Never metra, sync, stage or pos: metra holds users' password hashes.
REVOKE ALL ON SCHEMA metra, sync, stage, pos FROM intuimetra_reader;
GRANT USAGE ON SCHEMA report TO intuimetra_reader;
GRANT SELECT ON ALL TABLES IN SCHEMA report TO intuimetra_reader;
GRANT EXECUTE ON FUNCTION report.on_hand_rows() TO intuimetra_reader;

-- Automatic refresh (M36). Off by default; 'changes' = when a data agent's run changes data
-- the view reads; 'interval' = every refresh_minutes.
ALTER TABLE metra.custom_view
    ADD COLUMN IF NOT EXISTS refresh_mode    varchar(10) NOT NULL DEFAULT 'off',
    ADD COLUMN IF NOT EXISTS refresh_minutes smallint;
ALTER TABLE metra.custom_view DROP CONSTRAINT IF EXISTS custom_view_refresh_ck;
ALTER TABLE metra.custom_view ADD CONSTRAINT custom_view_refresh_ck CHECK (
    refresh_mode IN ('off', 'changes', 'interval') AND
    (refresh_mode <> 'interval' OR refresh_minutes BETWEEN 1 AND 1440));

-- The reporting views that read any of the given tables or views, directly or through other
-- views and functions (PostgreSQL's own dependency records). A data agent's NOTIFY names the
-- entities it changed; IntuiMetra Server asks this which reporting views are affected.
CREATE OR REPLACE FUNCTION metra.report_views_reading(entities text[]) RETURNS SETOF text
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog AS $fn$
    WITH RECURSIVE walk (classid, objid) AS (
        SELECT 'pg_class'::regclass::oid, to_regclass(e)::oid
        FROM unnest(entities) AS e WHERE to_regclass(e) IS NOT NULL
        UNION
        SELECT CASE WHEN d.classid = 'pg_rewrite'::regclass THEN 'pg_class'::regclass::oid ELSE d.classid END,
               CASE WHEN d.classid = 'pg_rewrite'::regclass THEN r.ev_class ELSE d.objid END
        FROM walk w
        JOIN pg_depend d ON d.refclassid = w.classid AND d.refobjid = w.objid AND d.deptype = 'n'
        LEFT JOIN pg_rewrite r ON d.classid = 'pg_rewrite'::regclass AND r.oid = d.objid
        WHERE d.classid IN ('pg_rewrite'::regclass, 'pg_proc'::regclass)
    )
    SELECT DISTINCT n.nspname || '.' || c.relname
    FROM walk w
    JOIN pg_class c ON w.classid = 'pg_class'::regclass AND c.oid = w.objid
    JOIN pg_namespace n ON n.oid = c.relnamespace
    WHERE n.nspname = 'report' AND c.relkind IN ('v', 'm');
$fn$;
GRANT EXECUTE ON FUNCTION metra.report_views_reading(text[]) TO intuimetra_app;

-- Appearance (M38): the site's theme and custom CSS for the viewer and the designer,
-- set in IntuiMetra Central's Options. One row per setting; a missing row is the standard.
CREATE TABLE IF NOT EXISTS metra.app_setting (
    key            varchar(60) PRIMARY KEY,
    value          text NOT NULL,
    modified_local timestamp NOT NULL DEFAULT now()
);
COMMENT ON TABLE metra.app_setting IS
    'Site-wide IntuiMetra settings by key, e.g. viewer.theme, designer.theme, viewer.css, designer.css (M38). A missing key means the standard value.';
GRANT SELECT, INSERT, UPDATE, DELETE ON metra.app_setting TO intuimetra_app;

-- Site images (M38): the loading image (key 'spinner') replaces the spinning IntuiMetra mark,
-- e.g. with the company's own logo turning. GIF, PNG or WebP; none means the standard one.
CREATE TABLE IF NOT EXISTS metra.app_asset (
    key            varchar(60) PRIMARY KEY,
    content_type   varchar(40) NOT NULL,
    data           bytea NOT NULL,
    modified_local timestamp NOT NULL DEFAULT now()
);
COMMENT ON TABLE metra.app_asset IS
    'Site images by key, e.g. spinner: the loading image shown while dashboards load (M38). A missing key means the standard image.';
GRANT SELECT, INSERT, UPDATE, DELETE ON metra.app_asset TO intuimetra_app;

-- Automation (M12, M40): jobs planned in Central's Automation page and run by the automation
-- runner, a tray app on the job's PC. The server works out when each job is due (its RRULE)
-- and builds the exports; the runner delivers them. All times are local wall-clock times.
CREATE TABLE IF NOT EXISTS metra.automation_job (
    id                   bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    name                 varchar(100) NOT NULL,
    runner_pc            varchar(64) NOT NULL,              -- the one PC whose runner runs it
    start_local          timestamp NOT NULL,                -- first run, and the time of day of every run
    end_local            timestamp NOT NULL,                -- only for the calendar: how long it shows
    rrule                text,                              -- iCalendar RRULE; none = runs once
    recurrence_exception text,                              -- occurrences removed in the calendar
    enabled              boolean NOT NULL DEFAULT true,
    views                text[] NOT NULL DEFAULT '{}',      -- Custom View codes, run in this order
    format               varchar(10) NOT NULL DEFAULT 'pdf',
    output_folder        text,                              -- where the runner saves the files
    created_local        timestamp NOT NULL DEFAULT now(),
    modified_local       timestamp NOT NULL DEFAULT now(),  -- runs due before this are not missed
    CONSTRAINT automation_job_format_ck CHECK (format IN ('pdf', 'xlsx', 'png'))
);
COMMENT ON TABLE metra.automation_job IS
    'Automation jobs (M12, M40): a schedule (RRULE), Custom Views run in order, an output, and the PC whose automation runner runs them.';

CREATE TABLE IF NOT EXISTS metra.automation_runner (
    pc                   varchar(64) PRIMARY KEY,
    user_name            varchar(128),
    version              varchar(40),
    started_local        timestamp,
    last_heartbeat_local timestamp,
    paused               boolean NOT NULL DEFAULT false,
    running_job_id       bigint,
    licence_status       varchar(40),
    last_failure         text,
    last_failure_local   timestamp
);
COMMENT ON TABLE metra.automation_runner IS
    'Automation runners (M40): one per PC, registered by the tray app; its heartbeat shows it is online.';

CREATE TABLE IF NOT EXISTS metra.automation_run (
    id               bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    job_id           bigint REFERENCES metra.automation_job (id) ON DELETE SET NULL,
    job_name         varchar(100) NOT NULL,
    occurrence_local timestamp NOT NULL,                    -- the scheduled time it ran for
    trigger          varchar(10) NOT NULL DEFAULT 'schedule',
    runner_pc        varchar(64),
    user_name        varchar(128),
    status           varchar(10) NOT NULL DEFAULT 'running',
    started_local    timestamp,
    finished_local   timestamp,
    message          text,
    files            text[],
    CONSTRAINT automation_run_status_ck CHECK (status IN ('running', 'success', 'failed', 'missed')),
    CONSTRAINT automation_run_trigger_ck CHECK (trigger IN ('schedule', 'manual'))
);
-- One run per scheduled time: a second claim of the same occurrence is refused, so a job
-- never runs twice even if a runner restarts.
CREATE UNIQUE INDEX IF NOT EXISTS automation_run_occurrence_uq
    ON metra.automation_run (job_id, occurrence_local) WHERE trigger = 'schedule';
CREATE INDEX IF NOT EXISTS automation_run_started_ix ON metra.automation_run (started_local DESC);
COMMENT ON TABLE metra.automation_run IS
    'Automation run log (M40, §6.7): each run with its user, PC, result and files; missed runs too.';

GRANT SELECT, INSERT, UPDATE, DELETE ON metra.automation_job, metra.automation_runner, metra.automation_run TO intuimetra_app;

-- Sign-in (M45): the server sets users' passwords (Options, until user management is built).
-- Only the credential and its change stamps; users are still set up elsewhere.
GRANT UPDATE (credential, row_version, modified_local, change_seq) ON metra.app_user TO intuimetra_app;
GRANT USAGE ON SEQUENCE core.change_seq_seq TO intuimetra_app;   -- its change-stamp trigger

-- M45: an administrator renames users (a new installation's admin, for one); the owner name follows.
GRANT UPDATE (login_name) ON metra.app_user TO intuimetra_app;
GRANT UPDATE (name) ON metra.owner TO intuimetra_app;

-- M45: a new installation ships with one administrator, "admin", and no password. Central lets it
-- sign in with the password blank until an administrator has a password; admin then sets passwords
-- (and may rename itself) in Options -> Sign-in. Only when there is no administrator at all, so a
-- rerun after admin has been renamed adds nobody.
INSERT INTO metra.app_user (id, login_name, display_name, access_level)
SELECT core.new_id(), 'admin', 'Administrator', 'ADMIN'
WHERE NOT EXISTS (SELECT 1 FROM metra.app_user WHERE access_level = 'ADMIN');
SELECT metra.sync_owners();

-- M46: user management in Options (administrators): users, groups, members and owner names.
GRANT INSERT, UPDATE, DELETE ON metra.app_user, metra.user_group TO intuimetra_app;
GRANT INSERT, DELETE ON metra.user_group_member TO intuimetra_app;
GRANT INSERT, UPDATE, DELETE ON metra.owner TO intuimetra_app;
GRANT SELECT ON core.brand, metra.custom_view_owner TO intuimetra_app;

-- M47 (§7.1a): the reader reads core as well as report; the author login saves views (M48,
-- Explore's Save as view, and AI agents) as report.ud_*. Both get their rights directly, never
-- through intui_reader, which can read metra (users' password hashes). Neither writes data.
DO $$ BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'intuimetra_author') THEN
        CREATE ROLE intuimetra_author LOGIN;
    END IF;
END $$;
ALTER ROLE intuimetra_author PASSWORD :'author_pw';
GRANT CONNECT ON DATABASE intuiforge TO intuimetra_author;
REVOKE ALL ON SCHEMA metra, sync, stage, pos FROM intuimetra_author;

GRANT USAGE ON SCHEMA core TO intuimetra_reader, intuimetra_author;
GRANT SELECT ON ALL TABLES IN SCHEMA core TO intuimetra_reader, intuimetra_author;
ALTER DEFAULT PRIVILEGES FOR ROLE intui_owner IN SCHEMA core GRANT SELECT ON TABLES TO intuimetra_reader, intuimetra_author;

GRANT USAGE, CREATE ON SCHEMA report TO intuimetra_author;
GRANT SELECT ON ALL TABLES IN SCHEMA report TO intuimetra_author;
GRANT EXECUTE ON FUNCTION report.on_hand_rows() TO intuimetra_author;
-- A view the author saves can be used by dashboards straight away.
ALTER DEFAULT PRIVILEGES FOR ROLE intuimetra_author IN SCHEMA report GRANT SELECT ON TABLES TO intuimetra_reader;
-- Views IntuiMetra ships stay owned by the setup login, so the author can't replace or drop them.

-- With USAGE on core, the two logins could call core functions granted to PUBLIC (the default).
-- ensure_month_partition is SECURITY DEFINER and creates partitions as its owner: only the loader
-- needs it. The other core functions run with the caller's rights, so they can't write for these logins.
REVOKE EXECUTE ON FUNCTION core.ensure_month_partition(regclass, date) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION core.ensure_month_partition(regclass, date) TO intui_loader;

-- CREATE on report would also let the author make tables and functions; only views are allowed.
CREATE OR REPLACE FUNCTION metra.author_views_only() RETURNS event_trigger
LANGUAGE plpgsql AS $fn$
BEGIN
    IF session_user = 'intuimetra_author' AND tg_tag NOT IN ('CREATE VIEW', 'DROP VIEW', 'COMMENT') THEN
        RAISE EXCEPTION 'intuimetra_author may only create, comment on and drop views (%)', tg_tag;
    END IF;
END
$fn$;
DROP EVENT TRIGGER IF EXISTS intuimetra_author_views_only;
CREATE EVENT TRIGGER intuimetra_author_views_only ON ddl_command_start EXECUTE FUNCTION metra.author_views_only();

-- M48 (§4.9): Explore Custom Views keep their SQL and grid layout instead of dashboard XML.
ALTER TABLE metra.custom_view
    ADD COLUMN IF NOT EXISTS kind        varchar(10) NOT NULL DEFAULT 'dashboard',
    ADD COLUMN IF NOT EXISTS sql_text    text,
    ADD COLUMN IF NOT EXISTS layout_json text;
ALTER TABLE metra.custom_view DROP CONSTRAINT IF EXISTS custom_view_kind_ck;
ALTER TABLE metra.custom_view ADD CONSTRAINT custom_view_kind_ck CHECK (kind IN ('dashboard', 'explore'));
COMMENT ON COLUMN metra.custom_view.kind IS 'dashboard (dashboard_xml) or explore (sql_text and layout_json, M48).';

-- The site's own report.ud_* views: the SQL as typed (pg_get_viewdef gives PostgreSQL's rewrite),
-- the description (also the view's COMMENT ON) and who made it.
CREATE TABLE IF NOT EXISTS metra.ud_view (
    view_name      varchar(63) PRIMARY KEY,            -- without the schema, e.g. ud_sales_by_week
    sql_text       text NOT NULL,
    description    text,
    made_by        varchar(10) NOT NULL DEFAULT 'user' CHECK (made_by IN ('user', 'ai')),
    created_by     core.id_t,
    created_local  core.local_ts NOT NULL DEFAULT localtimestamp(0),
    modified_by    core.id_t,
    modified_local core.local_ts NOT NULL DEFAULT localtimestamp(0)
);
COMMENT ON TABLE metra.ud_view IS
    'User-defined reporting views (M48): report.ud_* saved from Explore or by an AI agent, owned by intuimetra_author.';
GRANT SELECT, INSERT, UPDATE, DELETE ON metra.ud_view TO intuimetra_app;

-- M49 (§5.6a): a designer can set a user defined Custom View or view read-only, and set it back.
-- While read-only it can be opened, run and copied (Save as), not saved over or deleted.
ALTER TABLE metra.custom_view ADD COLUMN IF NOT EXISTS read_only boolean NOT NULL DEFAULT false;
COMMENT ON COLUMN metra.custom_view.read_only IS 'Set read-only by a designer (M49): Save as only until set back.';
ALTER TABLE metra.ud_view ADD COLUMN IF NOT EXISTS read_only boolean NOT NULL DEFAULT false;
COMMENT ON COLUMN metra.ud_view.read_only IS 'Set read-only by a designer (M49): the author login can''t replace, comment on or drop the view.';

-- Every change of the setting: who, when, on or off.
CREATE TABLE IF NOT EXISTS metra.read_only_change (
    id            bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    item_kind     varchar(12) NOT NULL CHECK (item_kind IN ('custom_view', 'view')),
    item          varchar(63) NOT NULL,                -- Custom View code, or view name without the schema
    read_only     boolean NOT NULL,
    changed_by    core.id_t,                           -- the signed-in user, when there is one
    changed_by_name varchar(100) NOT NULL,
    changed_local core.local_ts NOT NULL DEFAULT localtimestamp(0)
);
COMMENT ON TABLE metra.read_only_change IS 'Each time a designer set a Custom View or view read-only or back (M49).';
GRANT SELECT, INSERT ON metra.read_only_change TO intuimetra_app;

-- The database keeps a read-only view as it is, whoever uses the author login: Central, an AI
-- agent or a tech in pgAdmin. Raising here undoes the statement. SECURITY DEFINER: the author
-- can't read metra.
CREATE OR REPLACE FUNCTION metra.author_read_only_end() RETURNS event_trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog AS $fn$
DECLARE r record;
BEGIN
    IF session_user <> 'intuimetra_author' THEN RETURN; END IF;
    FOR r IN SELECT * FROM pg_event_trigger_ddl_commands() LOOP
        IF r.schema_name = 'report' AND EXISTS (SELECT 1 FROM metra.ud_view u
                WHERE u.read_only AND 'report.' || u.view_name = r.object_identity) THEN
            RAISE EXCEPTION '% is read-only. A designer can set it back in Explore.', r.object_identity
                USING ERRCODE = '42501';
        END IF;
    END LOOP;
END
$fn$;
DROP EVENT TRIGGER IF EXISTS intuimetra_author_read_only_end;
CREATE EVENT TRIGGER intuimetra_author_read_only_end ON ddl_command_end
    WHEN TAG IN ('CREATE VIEW', 'COMMENT') EXECUTE FUNCTION metra.author_read_only_end();

CREATE OR REPLACE FUNCTION metra.author_read_only_drop() RETURNS event_trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog AS $fn$
DECLARE r record;
BEGIN
    IF session_user <> 'intuimetra_author' THEN RETURN; END IF;
    FOR r IN SELECT * FROM pg_event_trigger_dropped_objects() WHERE object_type = 'view' AND schema_name = 'report' LOOP
        IF EXISTS (SELECT 1 FROM metra.ud_view u WHERE u.read_only AND u.view_name = r.object_name) THEN
            RAISE EXCEPTION 'report.% is read-only. A designer can set it back in Explore.', r.object_name
                USING ERRCODE = '42501';
        END IF;
    END LOOP;
END
$fn$;
DROP EVENT TRIGGER IF EXISTS intuimetra_author_read_only_drop;
CREATE EVENT TRIGGER intuimetra_author_read_only_drop ON sql_drop
    WHEN TAG IN ('DROP VIEW') EXECUTE FUNCTION metra.author_read_only_drop();

-- M34/M49 (§5.6): Custom View packages. A package is a .impkg file (a zip: manifest.json plus one
-- file per item) made by Export in Central and installed by Import, or by the server's drop folder.
-- What this site has exported, so a later export can be a new version of the same package.
CREATE TABLE IF NOT EXISTS metra.package_export (
    id             uuid PRIMARY KEY,
    name           varchar(100) NOT NULL,
    version        varchar(20) NOT NULL,
    author_name    varchar(100) NOT NULL,
    author_kind    varchar(12) NOT NULL CHECK (author_kind IN ('intuiforge', 'partner', 'head_office', 'customer')),
    description    text,
    items          text NOT NULL,                        -- what the last version held, for the next export
    exported_by    varchar(100) NOT NULL,
    exported_local core.local_ts NOT NULL DEFAULT localtimestamp(0)
);
-- What this site has installed: one row per package, the version now installed.
CREATE TABLE IF NOT EXISTS metra.package_install (
    id              uuid PRIMARY KEY,
    name            varchar(100) NOT NULL,
    version         varchar(20) NOT NULL,
    author_name     varchar(100) NOT NULL,
    author_kind     varchar(12) NOT NULL,
    description     text,
    installed_by    varchar(100) NOT NULL,               -- a user, or "drop folder"
    installed_local core.local_ts NOT NULL DEFAULT localtimestamp(0)
);
-- Each item a package installed, with a hash of it as installed: unchanged since then means a newer
-- version replaces it without asking; changed means the site chooses (keep, take, keep both).
CREATE TABLE IF NOT EXISTS metra.package_item (
    item_kind       varchar(12) NOT NULL CHECK (item_kind IN ('custom_view', 'view')),
    item            varchar(63) NOT NULL,                -- Custom View code, or view name without the schema
    package_id      uuid NOT NULL REFERENCES metra.package_install (id) ON DELETE CASCADE,
    version         varchar(20) NOT NULL,                -- the package version that installed it
    content_hash    char(64) NOT NULL,                   -- SHA-256 of the item as installed
    installed_local core.local_ts NOT NULL DEFAULT localtimestamp(0),
    PRIMARY KEY (item_kind, item)
);
-- A history of installs: every package version, who and when, and what happened to each item.
CREATE TABLE IF NOT EXISTS metra.package_log (
    id            bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    package_id    uuid NOT NULL,
    name          varchar(100) NOT NULL,
    version       varchar(20) NOT NULL,
    installed_by  varchar(100) NOT NULL,
    result        text NOT NULL,                         -- one line per item
    logged_local  core.local_ts NOT NULL DEFAULT localtimestamp(0)
);
GRANT SELECT, INSERT, UPDATE, DELETE ON metra.package_export, metra.package_install, metra.package_item TO intuimetra_app;
GRANT SELECT, INSERT ON metra.package_log TO intuimetra_app;

-- Installing a package replaces read-only views it delivered (§5.6a): the server sets this for its
-- own install transaction. Read-only guards against accidents, not against someone determined.
CREATE OR REPLACE FUNCTION metra.author_read_only_end() RETURNS event_trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog AS $fn$
DECLARE r record;
BEGIN
    IF session_user <> 'intuimetra_author' OR coalesce(current_setting('intuimetra.package_install', true), '') <> '' THEN RETURN; END IF;
    FOR r IN SELECT * FROM pg_event_trigger_ddl_commands() LOOP
        IF r.schema_name = 'report' AND EXISTS (SELECT 1 FROM metra.ud_view u
                WHERE u.read_only AND 'report.' || u.view_name = r.object_identity) THEN
            RAISE EXCEPTION '% is read-only. A designer can set it back in Explore.', r.object_identity
                USING ERRCODE = '42501';
        END IF;
    END LOOP;
END
$fn$;
CREATE OR REPLACE FUNCTION metra.author_read_only_drop() RETURNS event_trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog AS $fn$
DECLARE r record;
BEGIN
    IF session_user <> 'intuimetra_author' OR coalesce(current_setting('intuimetra.package_install', true), '') <> '' THEN RETURN; END IF;
    FOR r IN SELECT * FROM pg_event_trigger_dropped_objects() WHERE object_type = 'view' AND schema_name = 'report' LOOP
        IF EXISTS (SELECT 1 FROM metra.ud_view u WHERE u.read_only AND u.view_name = r.object_name) THEN
            RAISE EXCEPTION 'report.% is read-only. A designer can set it back in Explore.', r.object_name
                USING ERRCODE = '42501';
        END IF;
    END LOOP;
END
$fn$;

-- ---------------------------------------------------------------------------
-- Users at a glance (2026-12-21): one user table for everyone; the access level
-- is the IntuiMetra Central flag (ADMIN or DESIGNER = a Central user, VIEWER =
-- a standard user, browser dashboards only). The view says so in one place, for
-- Options' Users list, reports and the data scope (M50). No credential column:
-- only whether a password is set.
-- ---------------------------------------------------------------------------
DROP VIEW IF EXISTS metra.v_app_user;   -- a re-run: the fuller version below has more columns
CREATE OR REPLACE VIEW metra.v_app_user AS
SELECT u.id,
       u.login_name,
       u.display_name,
       u.access_level,
       CASE WHEN u.access_level IN ('ADMIN', 'DESIGNER') THEN 'central' ELSE 'standard' END AS user_kind,
       u.access_level IN ('ADMIN', 'DESIGNER') AS uses_central,
       u.site_id,
       s.site_code,
       u.brand_id,
       u.is_active,
       u.credential IS NOT NULL AS has_password,
       COALESCE((SELECT array_agg(g.code ORDER BY lower(g.code))
                 FROM metra.user_group_member m JOIN metra.user_group g ON g.id = m.user_group_id
                 WHERE m.app_user_id = u.id), '{}') AS group_codes,
       u.modified_local
FROM metra.app_user u
LEFT JOIN core.site s ON s.id = u.site_id;

COMMENT ON VIEW metra.v_app_user IS 'Every user, with user_kind central (Administrator, Designer: IntuiMetra Central) or standard (Viewer: browser dashboards). No credential.';
GRANT SELECT ON metra.v_app_user TO intuimetra_app;

-- ===========================================================================
-- M50 (2026-12-21): a user's data scope. Users and groups carry a scope over the
-- site hierarchy (corporation, subsidiary, country, brand, region, sector, channel,
-- site type, site). Within an identifier any checked value; across identifiers all
-- of them; a principal with no rows doesn't narrow. A user sees the union of the
-- sites of their own scope and their active groups' scopes; with none anywhere,
-- every site. PostgreSQL enforces it for the reader and author logins: the server
-- puts a signed scope token in the connection (intuimetra.scope), which only the
-- app login can issue, so SQL typed in Explore or a dashboard can't widen it.
-- ===========================================================================
CREATE EXTENSION IF NOT EXISTS pgcrypto SCHEMA public;

CREATE TABLE IF NOT EXISTS metra.data_scope (
    principal_type varchar(5)  NOT NULL CHECK (principal_type IN ('user', 'group')),
    principal_id   core.id_t   NOT NULL,
    identifier     varchar(20) NOT NULL CHECK (identifier IN ('corporation', 'subsidiary', 'country', 'brand', 'region', 'sector', 'channel', 'site_type', 'site')),
    value          varchar(40) NOT NULL,
    PRIMARY KEY (principal_type, principal_id, identifier, value)
);
COMMENT ON TABLE metra.data_scope IS 'M50: which data a user or group sees, one row per identifier and checked value. Values are core ids (site ids, brand ids...).';
GRANT SELECT, INSERT, DELETE ON metra.data_scope TO intuimetra_app;
-- The single location a user had before M50 becomes their site scope.
INSERT INTO metra.data_scope (principal_type, principal_id, identifier, value)
SELECT 'user', id, 'site', site_id FROM metra.app_user WHERE site_id IS NOT NULL
ON CONFLICT DO NOTHING;

-- The sites one user's or group's own scope covers (none if it has no scope rows).
CREATE OR REPLACE FUNCTION metra.principal_sites(p_type text, p_id text)
RETURNS SETOF text LANGUAGE sql STABLE SET search_path = pg_catalog AS $$
    WITH sc AS (SELECT identifier, value FROM metra.data_scope WHERE principal_type = p_type AND principal_id = p_id)
    SELECT s.id::text FROM core.site s
    WHERE EXISTS (SELECT 1 FROM sc)
      AND (NOT EXISTS (SELECT 1 FROM sc WHERE identifier = 'corporation') OR s.corporation_id::text IN (SELECT value FROM sc WHERE identifier = 'corporation'))
      AND (NOT EXISTS (SELECT 1 FROM sc WHERE identifier = 'subsidiary')  OR s.subsidiary_id::text  IN (SELECT value FROM sc WHERE identifier = 'subsidiary'))
      AND (NOT EXISTS (SELECT 1 FROM sc WHERE identifier = 'country')     OR s.country_id::text     IN (SELECT value FROM sc WHERE identifier = 'country'))
      AND (NOT EXISTS (SELECT 1 FROM sc WHERE identifier = 'brand')       OR s.brand_id::text       IN (SELECT value FROM sc WHERE identifier = 'brand'))
      AND (NOT EXISTS (SELECT 1 FROM sc WHERE identifier = 'region')      OR s.region_id::text      IN (SELECT value FROM sc WHERE identifier = 'region'))
      AND (NOT EXISTS (SELECT 1 FROM sc WHERE identifier = 'sector')      OR s.sector_id::text      IN (SELECT value FROM sc WHERE identifier = 'sector'))
      AND (NOT EXISTS (SELECT 1 FROM sc WHERE identifier = 'channel')     OR s.channel_id::text     IN (SELECT value FROM sc WHERE identifier = 'channel'))
      AND (NOT EXISTS (SELECT 1 FROM sc WHERE identifier = 'site_type')   OR s.site_type_id::text   IN (SELECT value FROM sc WHERE identifier = 'site_type'))
      AND (NOT EXISTS (SELECT 1 FROM sc WHERE identifier = 'site')        OR s.id::text             IN (SELECT value FROM sc WHERE identifier = 'site'))
$$;

-- A user's sites: their own scope's plus their active groups' scopes. NULL = every site
-- (nobody in the chain has a scope). A group with no scope adds nothing.
CREATE OR REPLACE FUNCTION metra.user_scope_sites(p_user text)
RETURNS text[] LANGUAGE sql STABLE SET search_path = pg_catalog AS $$
    WITH p AS (
        SELECT 'user'::text AS t, p_user AS id
        UNION ALL
        SELECT 'group', m.user_group_id::text
        FROM metra.user_group_member m JOIN metra.user_group g ON g.id = m.user_group_id AND g.is_active
        WHERE m.app_user_id = p_user),
    scoped AS (SELECT p.t, p.id FROM p WHERE EXISTS (SELECT 1 FROM metra.data_scope d WHERE d.principal_type = p.t AND d.principal_id = p.id))
    SELECT CASE WHEN NOT EXISTS (SELECT 1 FROM scoped) THEN NULL
                ELSE COALESCE((SELECT array_agg(DISTINCT x ORDER BY x) FROM scoped, metra.principal_sites(scoped.t, scoped.id) AS x), '{}') END
$$;
GRANT EXECUTE ON FUNCTION metra.principal_sites(text, text), metra.user_scope_sites(text) TO intuimetra_app;

-- Signing: a key nobody but the owner can read, and the site sets the server has issued.
CREATE TABLE IF NOT EXISTS core.scope_key (id int PRIMARY KEY CHECK (id = 1), key bytea NOT NULL);
CREATE TABLE IF NOT EXISTS core.scope_set (token char(64) PRIMARY KEY, all_sites boolean NOT NULL, sites text[] NOT NULL,
                                           issued_local timestamp NOT NULL DEFAULT localtimestamp(0));
ALTER TABLE core.scope_key OWNER TO intui_owner;
ALTER TABLE core.scope_set OWNER TO intui_owner;
REVOKE ALL ON core.scope_key, core.scope_set FROM PUBLIC, intui_reader, intui_loader, intuimetra_reader, intuimetra_author, intuimetra_app;
INSERT INTO core.scope_key (id, key) VALUES (1, public.gen_random_bytes(32)) ON CONFLICT DO NOTHING;

-- Issue a scope token for a site set (NULL = every site). For the app login only.
CREATE OR REPLACE FUNCTION core.scope_issue(p_sites text[])
RETURNS text LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog AS $$
DECLARE
    v_all  boolean := p_sites IS NULL;
    v_list text[]  := CASE WHEN p_sites IS NULL THEN '{}'::text[] ELSE ARRAY(SELECT DISTINCT x FROM unnest(p_sites) x ORDER BY x) END;
    v_tok  text    := encode(sha256(convert_to(CASE WHEN v_all THEN '*' ELSE array_to_string(v_list, ',') END, 'UTF8')), 'hex');
BEGIN
    INSERT INTO core.scope_set (token, all_sites, sites) VALUES (v_tok, v_all, v_list) ON CONFLICT (token) DO NOTHING;
    RETURN 'v1.' || v_tok || '.' || encode(public.hmac(convert_to('v1.' || v_tok, 'UTF8'), (SELECT key FROM core.scope_key WHERE id = 1), 'sha256'), 'hex');
END $$;
ALTER FUNCTION core.scope_issue(text[]) OWNER TO intui_owner;
REVOKE ALL ON FUNCTION core.scope_issue(text[]) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION core.scope_issue(text[]) TO intuimetra_app;

-- The connection's sites, from its signed token: '{*}' for every site, '{}' for none (no
-- token, a forged one, or an empty scope). Fails closed.
CREATE OR REPLACE FUNCTION core.scope_sites()
RETURNS text[] LANGUAGE plpgsql STABLE SECURITY DEFINER SET search_path = pg_catalog AS $$
DECLARE
    v text := current_setting('intuimetra.scope', true);
    p text[];
    r record;
BEGIN
    IF v IS NULL OR v = '' THEN RETURN '{}'; END IF;
    p := string_to_array(v, '.');
    IF array_length(p, 1) <> 3 OR p[1] <> 'v1' THEN RETURN '{}'; END IF;
    IF encode(public.hmac(convert_to('v1.' || p[2], 'UTF8'), (SELECT key FROM core.scope_key WHERE id = 1), 'sha256'), 'hex') <> p[3] THEN RETURN '{}'; END IF;
    SELECT all_sites, sites INTO r FROM core.scope_set WHERE token = p[2];
    IF NOT FOUND THEN RETURN '{}'; END IF;
    RETURN CASE WHEN r.all_sites THEN ARRAY['*'] ELSE r.sites END;
END $$;
ALTER FUNCTION core.scope_sites() OWNER TO intui_owner;

-- Policies. intuimetra_open lets every other login (loader, app, intui_reader) through as
-- before; intuimetra_scope is restrictive, for the reader and author logins only. The scope
-- is read once per query ((SELECT ...) is an InitPlan), not once per row.
CREATE OR REPLACE FUNCTION core.scope_expr(p_cols text[])
RETURNS text LANGUAGE sql IMMUTABLE AS $$
    SELECT '(''*''::text = ANY ((SELECT core.scope_sites())::text[]) OR '
        || string_agg(format('%I::text = ANY ((SELECT core.scope_sites())::text[])', c), ' OR ') || ')'
    FROM unnest(p_cols) c
$$;

CREATE OR REPLACE FUNCTION core.apply_scope_policy(p_table regclass, p_using text)
RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    EXECUTE format('ALTER TABLE %s ENABLE ROW LEVEL SECURITY', p_table);
    EXECUTE format('DROP POLICY IF EXISTS intuimetra_open ON %s', p_table);
    EXECUTE format('DROP POLICY IF EXISTS intuimetra_scope ON %s', p_table);
    EXECUTE format('CREATE POLICY intuimetra_open ON %s FOR ALL TO PUBLIC USING (true) WITH CHECK (true)', p_table);
    EXECUTE format('CREATE POLICY intuimetra_scope ON %s AS RESTRICTIVE FOR SELECT TO intuimetra_reader, intuimetra_author USING (%s)', p_table, p_using);
    -- A partitioned table's policy doesn't cover a query naming a partition: give each the same.
    PERFORM core.apply_scope_policy(i.inhrelid::regclass, p_using) FROM pg_inherits i WHERE i.inhparent = p_table;
END $$;

DO $$
DECLARE t text;
BEGIN
    -- One site.
    FOREACH t IN ARRAY ARRAY['adjustment_document', 'document_sequence', 'price_change_document', 'receipt_document', 'sales_document',
                             'site_snapshot_state', 'stock_balance_document', 'stock_position', 'stock_snapshot_daily', 'stock_snapshot_dirty',
                             'stock_snapshot_monthly', 'workstation'] LOOP
        PERFORM core.apply_scope_policy(('core.' || t)::regclass, core.scope_expr(ARRAY['site_id']));
    END LOOP;
    -- Two sites: seen from either end (Jeff: related data, e.g. transfers in and out).
    PERFORM core.apply_scope_policy('core.order_document', core.scope_expr(ARRAY['site_id', 'counterpart_site_id']));
    PERFORM core.apply_scope_policy('core.transfer_document', core.scope_expr(ARRAY['site_id', 'in_site_id']));
    PERFORM core.apply_scope_policy('core.stock_movement', core.scope_expr(ARRAY['site_id', 'counterpart_site_id']));
    -- Prices for every site (no site) stay visible.
    PERFORM core.apply_scope_policy('core.product_price', '(site_id IS NULL OR ' || core.scope_expr(ARRAY['site_id']) || ')');
    -- Lines follow their header, whose own policy applies inside (interim: copying site_id onto
    -- the lines is the recommended, faster form, for the data agents).
    FOREACH t IN ARRAY ARRAY['adjustment_document', 'order_document', 'price_change_document', 'receipt_document', 'sales_document',
                             'stock_balance_document', 'transfer_document'] LOOP
        PERFORM core.apply_scope_policy(('core.' || t || '_line')::regclass,
            format('EXISTS (SELECT 1 FROM core.%I h WHERE h.id = document_id)', t));
    END LOOP;
    PERFORM core.apply_scope_policy('core.sales_tender', 'EXISTS (SELECT 1 FROM core.sales_document h WHERE h.id = document_id)');
    PERFORM core.apply_scope_policy('core.sales_line_discount', 'EXISTS (SELECT 1 FROM core.sales_document_line l WHERE l.id = line_id)');
    PERFORM core.apply_scope_policy('core.sales_line_tax', 'EXISTS (SELECT 1 FROM core.sales_document_line l WHERE l.id = line_id)');
END $$;

-- New partitions get their parent's policies.
CREATE OR REPLACE FUNCTION core.add_range_partition(parent regclass, child text, from_d date, to_d date)
RETURNS void LANGUAGE plpgsql SECURITY DEFINER SET search_path TO 'core', 'pg_temp' AS $function$
DECLARE
    nsp     text;
    rel     text;
    pol     record;
BEGIN
    SELECT n.nspname, c.relname INTO nsp, rel
    FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE c.oid = parent;
    EXECUTE format('CREATE TABLE %I.%I PARTITION OF %s FOR VALUES FROM (%L) TO (%L)', nsp, child, parent, from_d, to_d);
    -- M50: the parent's row-level security, so a query naming the partition is filtered too.
    IF (SELECT relrowsecurity FROM pg_class WHERE oid = parent) THEN
        EXECUTE format('ALTER TABLE %I.%I ENABLE ROW LEVEL SECURITY', nsp, child);
        FOR pol IN SELECT * FROM pg_policies WHERE schemaname = nsp AND tablename = rel LOOP
            EXECUTE format('CREATE POLICY %I ON %I.%I AS %s FOR %s TO %s USING (%s)%s', pol.policyname, nsp, child, pol.permissive, pol.cmd,
                (SELECT string_agg(quote_ident(r), ', ') FROM unnest(pol.roles) r), pol.qual,
                CASE WHEN pol.with_check IS NOT NULL THEN format(' WITH CHECK (%s)', pol.with_check) ELSE '' END);
        END LOOP;
    END IF;
END $function$;
ALTER FUNCTION core.add_range_partition(regclass, text, date, date) OWNER TO intui_owner;   -- not whoever runs this script: it runs with its owner's rights
REVOKE EXECUTE ON FUNCTION core.add_range_partition(regclass, text, date, date) FROM PUBLIC;

CREATE OR REPLACE FUNCTION core.ensure_month_partition(parent regclass, month_start date)
RETURNS void LANGUAGE plpgsql SECURITY DEFINER SET search_path TO 'core', 'pg_temp' AS $function$
DECLARE
    from_d  date := date_trunc('month', month_start)::date;
    nsp     text;
    child   text;
BEGIN
    SELECT n.nspname, format('%s_%s', c.relname, to_char(from_d, 'YYYYMM')) INTO nsp, child
    FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE c.oid = parent;
    IF to_regclass(format('%I.%I', nsp, child)) IS NULL THEN
        PERFORM core.add_range_partition(parent, child, from_d, (from_d + interval '1 month')::date);
    END IF;
END $function$;

-- Stock movements are partitioned by year (D88). Sales reports filter on the business date, which can't rule a
-- partition out, so every one of them is planned and locked with all its indexes: with months, ten years cost
-- more to plan than to read, and a few users at once could run the server out of locks.
CREATE OR REPLACE FUNCTION core.ensure_movement_partition(day date) RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = core, pg_temp AS $$
DECLARE
    y text := to_char(day, 'YYYY');
BEGIN
    IF to_regclass('core.stock_movement_' || y) IS NOT NULL THEN RETURN; END IF;
    -- A year that was started in months stays in months.
    IF EXISTS (SELECT 1 FROM pg_inherits i JOIN pg_class c ON c.oid = i.inhrelid
               WHERE i.inhparent = 'core.stock_movement'::regclass AND c.relname ~ ('^stock_movement_' || y || '[0-9]{2}$')) THEN
        PERFORM core.ensure_month_partition('core.stock_movement'::regclass, day);
        RETURN;
    END IF;
    PERFORM core.add_range_partition('core.stock_movement'::regclass, 'stock_movement_' || y, date_trunc('year', day)::date, (date_trunc('year', day) + interval '1 year')::date);
END $$;
ALTER FUNCTION core.ensure_movement_partition(date) OWNER TO intui_owner;
REVOKE EXECUTE ON FUNCTION core.ensure_movement_partition(date) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION core.ensure_movement_partition(date) TO intui_loader;

-- Indexes on stock movements (D88): these didn't earn what they cost in every partition.
DROP INDEX IF EXISTS core.ix_sm_brand_date;
DROP INDEX IF EXISTS core.ix_sm_region_date;
DROP INDEX IF EXISTS core.ix_sm_category_site;
DROP INDEX IF EXISTS core.ix_sm_type_date;
DROP INDEX IF EXISTS core.ix_sm_product_date;
DO $$ BEGIN
    IF pg_get_indexdef(to_regclass('core.ix_sm_document')) LIKE '%document_type_id%' THEN
        DROP INDEX core.ix_sm_document;
        CREATE INDEX ix_sm_document ON core.stock_movement (document_id);
    END IF;
END $$;

-- Views read with the caller's rights, so the policies apply through them (a view otherwise
-- runs as its owner, and the owners here bypass row-level security).
DO $$
DECLARE v record;
BEGIN
    FOR v IN SELECT n.nspname, c.relname FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
             WHERE n.nspname IN ('core', 'report') AND c.relkind = 'v' AND c.relname NOT LIKE 'ud\_%' LOOP
        EXECUTE format('ALTER VIEW %I.%I SET (security_invoker = true)', v.nspname, v.relname);
    END LOOP;
END $$;
-- report.on_hand_rows ran as its owner (before M47 the reader couldn't read core); now as the caller.
ALTER FUNCTION report.on_hand_rows() SECURITY INVOKER;
GRANT EXECUTE ON FUNCTION report.on_hand_rows() TO intuimetra_reader, intuimetra_author;

-- Who switched an administrator's override on or off in Central (compliance first).
CREATE TABLE IF NOT EXISTS metra.scope_override_log (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    app_user_id core.id_t NOT NULL,
    login_name varchar(100) NOT NULL,
    all_data boolean NOT NULL,
    logged_local timestamp NOT NULL DEFAULT localtimestamp(0)
);
GRANT SELECT, INSERT ON metra.scope_override_log TO intuimetra_app;
-- Automation jobs run with their user's scope.
ALTER TABLE metra.automation_job ADD COLUMN IF NOT EXISTS run_as_user_id core.id_t;
-- Options → Users lists the scope identifiers' values, and finds this PC's location by workstation.
GRANT SELECT ON core.corporation, core.subsidiary, core.country, core.brand, core.region, core.channel, core.site_type, core.site, core.workstation TO intuimetra_app;
-- M50: the users view shows each user's data scope as resolved (their own and their groups'); NULL = every site.
CREATE OR REPLACE VIEW metra.v_app_user AS
SELECT u.id,
       u.login_name,
       u.display_name,
       u.access_level,
       CASE WHEN u.access_level IN ('ADMIN', 'DESIGNER') THEN 'central' ELSE 'standard' END AS user_kind,
       u.access_level IN ('ADMIN', 'DESIGNER') AS uses_central,
       u.site_id,
       s.site_code,
       u.brand_id,
       u.is_active,
       u.credential IS NOT NULL AS has_password,
       COALESCE((SELECT array_agg(g.code ORDER BY lower(g.code))
                 FROM metra.user_group_member m JOIN metra.user_group g ON g.id = m.user_group_id
                 WHERE m.app_user_id = u.id), '{}') AS group_codes,
       u.modified_local,
       (SELECT array_agg(st.site_code ORDER BY st.site_code) FROM core.site st WHERE st.id = ANY(metra.user_scope_sites(u.id))) AS scope_site_codes,
       metra.user_scope_sites(u.id) IS NULL AS sees_all_sites
FROM metra.app_user u
LEFT JOIN core.site s ON s.id = u.site_id;
-- M50: only the value the connection started with counts. SQL in a dashboard or Explore can read its own
-- token and could set another one it learnt (the public session's, say); RESET goes back to the startup
-- value (-c intuimetra.scope=…, set by IntuiMetra Server), so a token changed after start gives no rows.
-- VOLATILE because it runs RESET; policies call it as (SELECT core.scope_sites()), still once per query.
CREATE OR REPLACE FUNCTION core.scope_sites() RETURNS text[]
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog AS $$
DECLARE
    v text := current_setting('intuimetra.scope', true);
    p text[];
    r record;
BEGIN
    RESET intuimetra.scope;
    IF current_setting('intuimetra.scope', true) IS DISTINCT FROM v THEN RETURN '{}'; END IF;
    IF v IS NULL OR v = '' THEN RETURN '{}'; END IF;
    p := string_to_array(v, '.');
    IF array_length(p, 1) <> 3 OR p[1] <> 'v1' THEN RETURN '{}'; END IF;
    IF encode(public.hmac(convert_to('v1.' || p[2], 'UTF8'), (SELECT key FROM core.scope_key WHERE id = 1), 'sha256'), 'hex') <> p[3] THEN RETURN '{}'; END IF;
    SELECT all_sites, sites INTO r FROM core.scope_set WHERE token = p[2];
    IF NOT FOUND THEN RETURN '{}'; END IF;
    RETURN CASE WHEN r.all_sites THEN ARRAY['*'] ELSE r.sites END;
END $$;

-- ============================================================================================
-- M50: sign-out ends everything (Jeff 2026-12-21: "once signed out, any active connections
-- should be terminated"). Each sign-in is a row; the auth cookie names it, and a closed row
-- signs that cookie out everywhere at once. Database connections opened for a session carry
-- its id in application_name, so signing out terminates them, running queries included.
-- ============================================================================================
CREATE TABLE IF NOT EXISTS metra.app_session (
    id              text PRIMARY KEY,
    app_user_id     core.id_t NOT NULL,
    login_name      text NOT NULL,
    pc_name         text,
    central         boolean NOT NULL DEFAULT false,
    started_local   timestamp NOT NULL DEFAULT localtimestamp,
    ended_local     timestamp,
    ended_how       text
);
CREATE INDEX IF NOT EXISTS app_session_open ON metra.app_session (app_user_id) WHERE ended_local IS NULL;
GRANT SELECT, INSERT, UPDATE ON metra.app_session TO intuimetra_app;

-- Only this role may end other logins' connections, and only through the function below.
DO $$ BEGIN
    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'intuimetra_signal') THEN CREATE ROLE intuimetra_signal NOLOGIN; END IF;
END $$;
GRANT pg_signal_backend, pg_read_all_stats TO intuimetra_signal;

-- plpgsql with the filter in the loop's query, so termination can never be applied to a row the
-- filter would drop (in plain SQL the planner may evaluate pg_terminate_backend first).
CREATE OR REPLACE FUNCTION metra.end_session_connections(p_session text) RETURNS integer
LANGUAGE plpgsql VOLATILE SECURITY DEFINER SET search_path = pg_catalog AS $$
DECLARE
    b record;
    n integer := 0;
BEGIN
    IF p_session IS NULL OR p_session = '' THEN RETURN 0; END IF;
    FOR b IN SELECT pid FROM pg_stat_activity
             WHERE backend_type = 'client backend'
               AND usename IN ('intuimetra_reader', 'intuimetra_author')
               AND application_name = 'IntuiMetra s:' || p_session
               AND pid <> pg_backend_pid()
    LOOP
        IF pg_terminate_backend(b.pid) THEN n := n + 1; END IF;
    END LOOP;
    RETURN n;
END $$;
ALTER FUNCTION metra.end_session_connections(text) OWNER TO intuimetra_signal;
REVOKE ALL ON FUNCTION metra.end_session_connections(text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION metra.end_session_connections(text) TO intuimetra_app;

-- ============================================================================================
-- M50: the header's location on every line, tender, discount and tax row (Jeff 2026-12-21).
-- The scope filter becomes a plain column test an index can serve, instead of a header lookup
-- per row. Every store-level identifier (corporation, company, country, brand, region, sector,
-- channel, location type) is resolved to locations before the token is issued, so site_id is
-- all the filter needs. Orders and transfers also carry their second location, so both ends
-- still see them. Triggers fill the columns from the header (whatever a loader sends), and a
-- header that moves location takes its rows with it.
-- ============================================================================================
DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['sales_document_line', 'sales_tender', 'sales_line_discount', 'sales_line_tax',
        'order_document_line', 'transfer_document_line', 'receipt_document_line', 'adjustment_document_line',
        'price_change_document_line', 'stock_balance_document_line'] LOOP
        EXECUTE format('ALTER TABLE core.%I ADD COLUMN IF NOT EXISTS site_id core.id_t', t);
    END LOOP;
END $$;
ALTER TABLE core.order_document_line ADD COLUMN IF NOT EXISTS counterpart_site_id core.id_t;
ALTER TABLE core.transfer_document_line ADD COLUMN IF NOT EXISTS in_site_id core.id_t;

-- A line row's locations from its header. TG_ARGV[0] = the header table; TG_ARGV[1] = a second
-- location column with the same name on both (order counterpart, transfer in-site), or none.
CREATE OR REPLACE FUNCTION core.line_site_from_header() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE
    s text;
    s2 text;
BEGIN
    IF TG_NARGS > 1 THEN
        EXECUTE format('SELECT site_id, %I FROM core.%I WHERE id = $1', TG_ARGV[1], TG_ARGV[0]) INTO s, s2 USING NEW.document_id;
        NEW := jsonb_populate_record(NEW, jsonb_build_object('site_id', s, TG_ARGV[1], s2));
    ELSE
        EXECUTE format('SELECT site_id FROM core.%I WHERE id = $1', TG_ARGV[0]) INTO s USING NEW.document_id;
        NEW.site_id := s;
    END IF;
    RETURN NEW;
END $$;

-- Discounts and taxes hang off a sales line: its location.
CREATE OR REPLACE FUNCTION core.line_site_from_sales_line() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    SELECT l.site_id INTO NEW.site_id FROM core.sales_document_line l WHERE l.id = NEW.line_id;
    RETURN NEW;
END $$;

-- A header (or sales line) that changes location takes its rows with it. TG_ARGV = child tables.
-- The update names site_id so that the child's own triggers fire (UPDATE OF fires only for columns
-- the statement names): its BEFORE trigger reads the new value, and a sales line passes it on.
CREATE OR REPLACE FUNCTION core.header_site_to_lines() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY TG_ARGV LOOP
        IF t IN ('sales_line_discount', 'sales_line_tax') THEN
            EXECUTE format('UPDATE core.%I SET site_id = site_id WHERE line_id = $1', t) USING NEW.id;
        ELSE
            EXECUTE format('UPDATE core.%I SET site_id = site_id WHERE document_id = $1', t) USING NEW.id;
        END IF;
    END LOOP;
    RETURN NULL;
END $$;

DO $$
DECLARE r record;
BEGIN
    FOR r IN SELECT * FROM (VALUES
        ('sales_document_line', 'sales_document', NULL),
        ('sales_tender', 'sales_document', NULL),
        ('order_document_line', 'order_document', 'counterpart_site_id'),
        ('transfer_document_line', 'transfer_document', 'in_site_id'),
        ('receipt_document_line', 'receipt_document', NULL),
        ('adjustment_document_line', 'adjustment_document', NULL),
        ('price_change_document_line', 'price_change_document', NULL),
        ('stock_balance_document_line', 'stock_balance_document', NULL)) v(child, header, second) LOOP
        EXECUTE format('DROP TRIGGER IF EXISTS trg_line_site ON core.%I', r.child);
        EXECUTE format('CREATE TRIGGER trg_line_site BEFORE INSERT OR UPDATE OF document_id, site_id%s ON core.%I FOR EACH ROW EXECUTE FUNCTION core.line_site_from_header(%L%s)',
            CASE WHEN r.second IS NULL THEN '' ELSE ', ' || r.second END, r.child, r.header,
            CASE WHEN r.second IS NULL THEN '' ELSE format(', %L', r.second) END);
    END LOOP;
    FOR r IN SELECT * FROM (VALUES ('sales_line_discount'), ('sales_line_tax')) v(child) LOOP
        EXECUTE format('DROP TRIGGER IF EXISTS trg_line_site ON core.%I', r.child);
        EXECUTE format('CREATE TRIGGER trg_line_site BEFORE INSERT OR UPDATE OF line_id, site_id ON core.%I FOR EACH ROW EXECUTE FUNCTION core.line_site_from_sales_line()', r.child);
    END LOOP;
    FOR r IN SELECT * FROM (VALUES
        ('sales_document', 'site_id', ARRAY['sales_document_line', 'sales_tender']),
        ('order_document', 'site_id, counterpart_site_id', ARRAY['order_document_line']),
        ('transfer_document', 'site_id, in_site_id', ARRAY['transfer_document_line']),
        ('receipt_document', 'site_id', ARRAY['receipt_document_line']),
        ('adjustment_document', 'site_id', ARRAY['adjustment_document_line']),
        ('price_change_document', 'site_id', ARRAY['price_change_document_line']),
        ('stock_balance_document', 'site_id', ARRAY['stock_balance_document_line']),
        ('sales_document_line', 'site_id', ARRAY['sales_line_discount', 'sales_line_tax'])) v(header, cols, children) LOOP
        EXECUTE format('DROP TRIGGER IF EXISTS trg_site_to_lines ON core.%I', r.header);
        EXECUTE format('CREATE TRIGGER trg_site_to_lines AFTER UPDATE OF %s ON core.%I FOR EACH ROW WHEN (%s) EXECUTE FUNCTION core.header_site_to_lines(%s)',
            r.cols, r.header,
            (SELECT string_agg(format('OLD.%1$I IS DISTINCT FROM NEW.%1$I', c), ' OR ') FROM unnest(string_to_array(replace(r.cols, ' ', ''), ',')) c),
            (SELECT string_agg(quote_literal(c), ', ') FROM unnest(r.children) c));
    END LOOP;
END $$;

-- Fill what's there (the triggers do it: touching the key re-reads the header), sales lines before
-- their discounts and taxes. Then every row must have its location, and each gets an index.
UPDATE core.sales_document_line SET document_id = document_id WHERE site_id IS NULL;
UPDATE core.sales_tender SET document_id = document_id WHERE site_id IS NULL;
UPDATE core.sales_line_discount SET line_id = line_id WHERE site_id IS NULL;
UPDATE core.sales_line_tax SET line_id = line_id WHERE site_id IS NULL;
UPDATE core.order_document_line SET document_id = document_id WHERE site_id IS NULL;
UPDATE core.transfer_document_line SET document_id = document_id WHERE site_id IS NULL;
UPDATE core.receipt_document_line SET document_id = document_id WHERE site_id IS NULL;
UPDATE core.adjustment_document_line SET document_id = document_id WHERE site_id IS NULL;
UPDATE core.price_change_document_line SET document_id = document_id WHERE site_id IS NULL;
UPDATE core.stock_balance_document_line SET document_id = document_id WHERE site_id IS NULL;
DO $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY ARRAY['sales_document_line', 'sales_tender', 'sales_line_discount', 'sales_line_tax',
        'order_document_line', 'transfer_document_line', 'receipt_document_line', 'adjustment_document_line',
        'price_change_document_line', 'stock_balance_document_line'] LOOP
        EXECUTE format('ALTER TABLE core.%I ALTER COLUMN site_id SET NOT NULL', t);
        EXECUTE format('CREATE INDEX IF NOT EXISTS %I ON core.%I (site_id)', t || '_site', t);
    END LOOP;
END $$;
ALTER TABLE core.transfer_document_line ALTER COLUMN in_site_id SET NOT NULL;
CREATE INDEX IF NOT EXISTS transfer_document_line_in_site ON core.transfer_document_line (in_site_id);
CREATE INDEX IF NOT EXISTS order_document_line_counterpart_site ON core.order_document_line (counterpart_site_id);

-- The scope filter on the row's own columns (replaces the header lookups above).
SELECT core.apply_scope_policy(('core.' || t)::regclass, core.scope_expr(ARRAY['site_id']))
FROM unnest(ARRAY['sales_document_line', 'sales_tender', 'sales_line_discount', 'sales_line_tax', 'receipt_document_line',
    'adjustment_document_line', 'price_change_document_line', 'stock_balance_document_line']) t;
SELECT core.apply_scope_policy('core.order_document_line', core.scope_expr(ARRAY['site_id', 'counterpart_site_id']));
SELECT core.apply_scope_policy('core.transfer_document_line', core.scope_expr(ARRAY['site_id', 'in_site_id']));

-- ============================================================================================
-- M51: dashboard views per document type (Jeff 2026-12-21). One row per document (HEADER, line 0,
-- header totals once), per line (LINE) and, for sales, per tender (TENDER); every row carries the
-- document's identifiers and each measure lives on one row kind only, so a dashboard can take the
-- view unchanged and DevExpress totals by anything, header totals included, and lines can be set
-- against header totals. Generated by gen_document_rows.mjs into document_rows.sql.
-- ============================================================================================
-- A location's identifiers, codes and names (master data: unfiltered, like core.site).
CREATE OR REPLACE VIEW core.v_site_context WITH (security_invoker = true) AS
SELECT s.id AS site_id, s.site_code::text AS site_code, s.name::text AS site_name,
       co.code::text AS corporation_code, co.name::text AS corporation_name,
       su.code::text AS company_code, su.name::text AS company_name,
       cn.code::text AS country_code, cn.name::text AS country_name,
       b.code::text AS brand_code, b.name::text AS brand_name,
       r.code::text AS region_code, r.name::text AS region_name,
       se.code::text AS sector_code, se.name::text AS sector_name,
       ch.code::text AS channel_code, ch.name::text AS channel_name,
       st.code::text AS site_type_code, st.name::text AS site_type_name
FROM core.site s
LEFT JOIN core.corporation co ON co.id = s.corporation_id
LEFT JOIN core.subsidiary su ON su.id = s.subsidiary_id
LEFT JOIN core.country cn ON cn.id = s.country_id
LEFT JOIN core.brand b ON b.id = s.brand_id
LEFT JOIN core.region r ON r.id = s.region_id
LEFT JOIN core.region se ON se.id = s.sector_id
LEFT JOIN core.channel ch ON ch.id = s.channel_id
LEFT JOIN core.site_type st ON st.id = s.site_type_id;

-- An item's identifiers: the variant's category (else its style's) at levels 1 to 3, and vendor.
CREATE OR REPLACE VIEW core.v_variant_context WITH (security_invoker = true) AS
SELECT v.id AS variant_id, v.sku::text AS sku, v.upc::text AS upc,
       coalesce(nullif(v.description, ''), sy.description1)::text AS item_description,
       sy.style_code::text AS style_code, sy.description1::text AS style_description,
       v.size::text AS size, v.attribute::text AS attribute,
       (CASE c.level WHEN 1 THEN c.code WHEN 2 THEN p1.code WHEN 3 THEN p2.code END)::text AS category_l1_code,
       (CASE c.level WHEN 1 THEN c.name WHEN 2 THEN p1.name WHEN 3 THEN p2.name END)::text AS category_l1_name,
       (CASE c.level WHEN 2 THEN c.code WHEN 3 THEN p1.code END)::text AS category_l2_code,
       (CASE c.level WHEN 2 THEN c.name WHEN 3 THEN p1.name END)::text AS category_l2_name,
       (CASE c.level WHEN 3 THEN c.code END)::text AS category_l3_code,
       (CASE c.level WHEN 3 THEN c.name END)::text AS category_l3_name,
       ve.vendor_code::text AS vendor_code, ve.name::text AS vendor_name
FROM core.product_variant v
LEFT JOIN core.style sy ON sy.id = v.style_id
LEFT JOIN core.product_category c ON c.id = coalesce(v.category_id, sy.category_id)
LEFT JOIN core.product_category p1 ON p1.id = c.parent_id
LEFT JOIN core.product_category p2 ON p2.id = p1.parent_id
LEFT JOIN core.vendor ve ON ve.id = coalesce(v.vendor_id, sy.vendor_id);
GRANT SELECT ON core.v_site_context, core.v_variant_context TO intuimetra_reader, intuimetra_author, intui_reader;

-- ============================================================================================
-- D83: purchase and transfer orders as Retail Pro holds them (Jeff 2026-12-21). PO / TO types
-- (drop ship or marked for; one subsidiary or several), the header's stores, approval and links,
-- the source subsidiary per line, and store allocations under every line, even for a single
-- store. Multi-store is read from the allocations. Same columns as the schema draft.
-- ============================================================================================
ALTER TABLE core.order_type
    ADD COLUMN IF NOT EXISTS delivery varchar(20) CHECK (delivery IN ('DROP_SHIP','MARKED_FOR')),
    ADD COLUMN IF NOT EXISTS subsidiary_span varchar(10) CHECK (subsidiary_span IN ('SINGLE','MULTI'));
INSERT INTO core.order_type (code, name, applies_to, delivery, subsidiary_span, sort_order, is_system) VALUES
    ('PO_DROP_SHIP',            'Drop ship PO',                    'PURCHASE_ORDER', 'DROP_SHIP',  'SINGLE', 70, true),
    ('PO_MARKED_FOR',           'Marked for PO',                   'PURCHASE_ORDER', 'MARKED_FOR', 'SINGLE', 71, true),
    ('PO_MULTI_SUB_DROP_SHIP',  'Multi-subsidiary drop ship PO',   'PURCHASE_ORDER', 'DROP_SHIP',  'MULTI',  72, true),
    ('PO_MULTI_SUB_MARKED_FOR', 'Multi-subsidiary marked for PO',  'PURCHASE_ORDER', 'MARKED_FOR', 'MULTI',  73, true),
    ('TO_SINGLE_SUB',           'Transfer order',                  'TRANSFER_ORDER', NULL,         'SINGLE', 80, true),
    ('TO_MULTI_SUB',            'Multi-subsidiary transfer order', 'TRANSFER_ORDER', NULL,         'MULTI',  81, true)
ON CONFLICT (code) DO NOTHING;

ALTER TABLE core.order_document
    ADD COLUMN IF NOT EXISTS ship_to_site_id    core.id_t REFERENCES core.site,
    ADD COLUMN IF NOT EXISTS bill_to_site_id    core.id_t REFERENCES core.site,
    ADD COLUMN IF NOT EXISTS marked_for_site_id core.id_t REFERENCES core.site,
    ADD COLUMN IF NOT EXISTS approval_status    varchar(20) CHECK (approval_status IN ('APPROVED','REJECTED','WAITING','ON_HOLD')),
    ADD COLUMN IF NOT EXISTS approved_by        core.id_t REFERENCES core.employee,
    ADD COLUMN IF NOT EXISTS approved_local     core.local_ts,
    ADD COLUMN IF NOT EXISTS is_pending         boolean NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS is_held            boolean NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS is_active          boolean NOT NULL DEFAULT true,
    ADD COLUMN IF NOT EXISTS is_verified        boolean NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS season_id          int REFERENCES core.season,
    ADD COLUMN IF NOT EXISTS reason_id          int REFERENCES core.reason_code,
    ADD COLUMN IF NOT EXISTS sent_date          date,
    ADD COLUMN IF NOT EXISTS submitted_date     date,
    ADD COLUMN IF NOT EXISTS activate_date      date,
    ADD COLUMN IF NOT EXISTS carrier            varchar(100),
    ADD COLUMN IF NOT EXISTS sales_order_id     core.id_t REFERENCES core.order_document,
    ADD COLUMN IF NOT EXISTS ref_order_id       core.id_t REFERENCES core.order_document,
    ADD COLUMN IF NOT EXISTS ref_receipt_id     core.id_t REFERENCES core.receipt_document,
    ADD COLUMN IF NOT EXISTS ref_doc_type       varchar(20),
    ADD COLUMN IF NOT EXISTS ref_doc_no         core.code_t;
ALTER TABLE core.order_document_line ADD COLUMN IF NOT EXISTS source_subsidiary_id int REFERENCES core.subsidiary;

-- Created as the schema owner so the default grants apply (as for every core table).
SET ROLE intui_owner;
CREATE TABLE IF NOT EXISTS core.order_line_allocation (
    id                  core.id_t PRIMARY KEY,
    line_id             core.id_t NOT NULL REFERENCES core.order_document_line ON DELETE CASCADE,
    document_id         core.id_t NOT NULL,
    source_system_id    int NOT NULL REFERENCES core.source_system,
    site_id             core.id_t NOT NULL,
    dest_site_id        core.id_t NOT NULL REFERENCES core.site,
    ordered_qty         core.qty_t NOT NULL,
    fulfilled_qty       core.qty_t NOT NULL DEFAULT 0,
    cancelled_qty       core.qty_t NOT NULL DEFAULT 0,
    outstanding_qty     core.qty_t GENERATED ALWAYS AS (ordered_qty - fulfilled_qty - cancelled_qty) STORED,
    from_allocation_id  core.id_t REFERENCES core.order_line_allocation ON DELETE SET NULL,
    extra               jsonb,
    UNIQUE (line_id, dest_site_id)
);
RESET ROLE;
GRANT SELECT, INSERT, UPDATE ON core.order_line_allocation TO intui_pos;   -- as the other order tables
-- On a fresh install the schema draft has already created the table, without site_id.
ALTER TABLE core.order_line_allocation ADD COLUMN IF NOT EXISTS site_id core.id_t NOT NULL;
CREATE INDEX IF NOT EXISTS ix_order_line_allocation_doc ON core.order_line_allocation (document_id, dest_site_id);
CREATE INDEX IF NOT EXISTS ix_order_line_allocation_dest ON core.order_line_allocation (dest_site_id);
CREATE INDEX IF NOT EXISTS order_line_allocation_site ON core.order_line_allocation (site_id);

-- An allocation's order and location from its line; a line that changes location takes its
-- allocations with it (header_site_to_lines handles line_id children).
CREATE OR REPLACE FUNCTION core.allocation_site_from_line() RETURNS trigger
LANGUAGE plpgsql AS $$
BEGIN
    SELECT l.document_id, l.site_id INTO NEW.document_id, NEW.site_id FROM core.order_document_line l WHERE l.id = NEW.line_id;
    RETURN NEW;
END $$;
DROP TRIGGER IF EXISTS trg_line_site ON core.order_line_allocation;
CREATE TRIGGER trg_line_site BEFORE INSERT OR UPDATE OF line_id, document_id, site_id ON core.order_line_allocation
    FOR EACH ROW EXECUTE FUNCTION core.allocation_site_from_line();

CREATE OR REPLACE FUNCTION core.header_site_to_lines() RETURNS trigger
LANGUAGE plpgsql AS $$
DECLARE t text;
BEGIN
    FOREACH t IN ARRAY TG_ARGV LOOP
        IF t IN ('sales_line_discount', 'sales_line_tax', 'order_line_allocation') THEN
            EXECUTE format('UPDATE core.%I SET site_id = site_id WHERE line_id = $1', t) USING NEW.id;
        ELSE
            EXECUTE format('UPDATE core.%I SET site_id = site_id WHERE document_id = $1', t) USING NEW.id;
        END IF;
    END LOOP;
    RETURN NULL;
END $$;
DROP TRIGGER IF EXISTS trg_site_to_lines ON core.order_document_line;
CREATE TRIGGER trg_site_to_lines AFTER UPDATE OF site_id ON core.order_document_line FOR EACH ROW
    WHEN (OLD.site_id IS DISTINCT FROM NEW.site_id) EXECUTE FUNCTION core.header_site_to_lines('order_line_allocation');

-- How many stores an order allocates to, whatever the reader's scope: a store on a multi-store
-- PO sees that it is multi-store (the count only, not the other stores).
CREATE OR REPLACE FUNCTION core.order_store_count(p_document_id core.id_t) RETURNS int
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog AS $$
    SELECT count(DISTINCT a.dest_site_id)::int FROM core.order_line_allocation a WHERE a.document_id = p_document_id
$$;
REVOKE ALL ON FUNCTION core.order_store_count(core.id_t) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION core.order_store_count(core.id_t) TO intuimetra_reader, intuimetra_author, intui_reader;

-- Who sees an order (M50, seen from either end): the raising location, the counterpart, the
-- ship-to and marked-for locations, and every store with an allocation on it. A line is seen
-- by its own locations or when its order is; an allocation by the raising location or its own
-- store only (its policy must not read the header: the header's reads it).
SELECT core.apply_scope_policy('core.order_line_allocation', core.scope_expr(ARRAY['site_id', 'dest_site_id']));
SELECT core.apply_scope_policy('core.order_document',
    '(' || core.scope_expr(ARRAY['site_id', 'counterpart_site_id', 'ship_to_site_id', 'marked_for_site_id'])
    || ' OR EXISTS (SELECT 1 FROM core.order_line_allocation a WHERE a.document_id = order_document.id AND '
    || replace(core.scope_expr(ARRAY['dest_site_id']), 'dest_site_id', 'a.dest_site_id') || '))');
SELECT core.apply_scope_policy('core.order_document_line',
    '(' || core.scope_expr(ARRAY['site_id', 'counterpart_site_id'])
    || ' OR EXISTS (SELECT 1 FROM core.order_document h WHERE h.id = order_document_line.document_id))');

-- Kits and packages (2026-12-22): which receipt lines are sales, and which move stock.
ALTER TABLE core.sales_document_line
    ADD COLUMN IF NOT EXISTS kit_role varchar(20) CHECK (kit_role IN ('KIT','BROKEN_KIT','PACKAGE','KIT_ITEM','PACKAGE_ITEM')),
    ADD COLUMN IF NOT EXISTS parent_line_id core.id_t REFERENCES core.sales_document_line ON DELETE CASCADE,
    ADD COLUMN IF NOT EXISTS counts_as_sale boolean NOT NULL DEFAULT true,
    ADD COLUMN IF NOT EXISTS affects_stock boolean NOT NULL DEFAULT true;
CREATE INDEX IF NOT EXISTS ix_sales_document_line_parent ON core.sales_document_line (parent_line_id) WHERE parent_line_id IS NOT NULL;

-- Till events (2026-12-22): high-security receipts and employee check-in/out, in sales_document but not sales.
ALTER TABLE core.document_type DROP CONSTRAINT IF EXISTS document_type_doc_class_check;
ALTER TABLE core.document_type ADD CONSTRAINT document_type_doc_class_check
    CHECK (doc_class IN ('SALES','TILL_EVENT','RECEIPT','TRANSFER','ADJUSTMENT','ORDER','PRICE_CHANGE','STOCK_BALANCE'));
INSERT INTO core.document_type (code, name, doc_class, affects_stock, sort_order, is_system) VALUES
    ('CHECK_IN',         'Employee check-in',            'TILL_EVENT', false, 70, true),
    ('CHECK_OUT',        'Employee check-out',           'TILL_EVENT', false, 71, true),
    ('REGISTER_OPEN',    'Register opened',              'TILL_EVENT', false, 72, true),
    ('REGISTER_CLOSE',   'Register closed',              'TILL_EVENT', false, 73, true),
    ('DRAWER_OPEN',      'Drawer opened',                'TILL_EVENT', false, 74, true),
    ('MISC_DRAWER_OPEN', 'Drawer opened, with a reason', 'TILL_EVENT', false, 75, true),
    ('CASH_DROP',        'Cash drop',                    'TILL_EVENT', false, 76, true),
    ('PAID_IN',          'Paid in',                      'TILL_EVENT', false, 77, true),
    ('PAID_OUT',         'Paid out',                     'TILL_EVENT', false, 78, true),
    ('EXIT_POS',         'Receipt abandoned (Exit POS)', 'TILL_EVENT', false, 79, true),
    ('REBOOT',           'Reboot during a receipt',      'TILL_EVENT', false, 80, true),
    ('MANAGER_OVERRIDE', 'Manager override',             'TILL_EVENT', false, 81, true),
    ('SECURITY_OTHER',   'Other security event',         'TILL_EVENT', false, 82, true)
ON CONFLICT (code) DO NOTHING;
CREATE OR REPLACE VIEW core.v_document_header WITH (security_invoker = true) AS
SELECT id AS document_id, (SELECT t.doc_class FROM core.document_type t WHERE t.id = document_type_id)::varchar(20) AS doc_class, document_type_id, document_no, status_id, site_id, workstation_id,
       business_date, occurred_local, stock_date, customer_id, NULL::core.id_t AS vendor_id, employee_id, source_system_id
FROM core.sales_document
UNION ALL SELECT id, 'RECEIPT', document_type_id, document_no, status_id, site_id, workstation_id,
       business_date, occurred_local, stock_date, NULL, vendor_id, employee_id, source_system_id FROM core.receipt_document
UNION ALL SELECT id, 'TRANSFER', document_type_id, document_no, status_id, site_id, workstation_id,
       business_date, occurred_local, stock_date, NULL, NULL, employee_id, source_system_id FROM core.transfer_document
UNION ALL SELECT id, 'ADJUSTMENT', document_type_id, document_no, status_id, site_id, workstation_id,
       business_date, occurred_local, stock_date, NULL, NULL, employee_id, source_system_id FROM core.adjustment_document
UNION ALL SELECT id, 'ORDER', document_type_id, document_no, status_id, site_id, workstation_id,
       business_date, occurred_local, NULL, customer_id, vendor_id, employee_id, source_system_id FROM core.order_document
UNION ALL SELECT id, 'PRICE_CHANGE', document_type_id, document_no, status_id, site_id, workstation_id,
       business_date, occurred_local, NULL, NULL, NULL, employee_id, source_system_id FROM core.price_change_document
UNION ALL SELECT id, 'STOCK_BALANCE', document_type_id, document_no, status_id, site_id, workstation_id,
       business_date, occurred_local, stock_date, NULL, NULL, employee_id, source_system_id FROM core.stock_balance_document;

-- Stock movements from RP9 (2026-12-22) --------------------------------------------------------------
-- A transfer arrives when the source says so (D84), and items that are sold but not stocked are still sales.
ALTER TABLE core.transfer_document ADD COLUMN IF NOT EXISTS in_stock_date date;
ALTER TABLE core.transfer_document_line ADD COLUMN IF NOT EXISTS received_qty core.qty_t;
-- Vouchers that receive a transfer are kept, but flagged: their slip carries the transfer (D85).
ALTER TABLE core.receipt_document ADD COLUMN IF NOT EXISTS slip_flag boolean NOT NULL DEFAULT false,
    ADD COLUMN IF NOT EXISTS transfer_document_id core.id_t REFERENCES core.transfer_document;
-- ... and the advance shipping notice each voucher was made from, which Retail Pro replaces on receipt (D86).
ALTER TABLE core.receipt_document ADD COLUMN IF NOT EXISTS asn_no core.code_t,
    ADD COLUMN IF NOT EXISTS asn_document_id core.id_t REFERENCES core.order_document;
-- The loader refreshes the statistics as a big first load fills the tables, and starts at a fixed date (D87).
GRANT MAINTAIN ON ALL TABLES IN SCHEMA core, sync TO intui_loader;
ALTER DEFAULT PRIVILEGES FOR ROLE intui_owner IN SCHEMA core GRANT MAINTAIN ON TABLES TO intui_loader;
ALTER TABLE sync.agent ADD COLUMN IF NOT EXISTS history_from date;
CREATE INDEX IF NOT EXISTS ix_receipt_document_asn ON core.receipt_document (asn_document_id) WHERE asn_document_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_receipt_document_transfer ON core.receipt_document (transfer_document_id) WHERE transfer_document_id IS NOT NULL;
CREATE INDEX IF NOT EXISTS ix_sales_document_line_not_stocked ON core.sales_document_line (document_id) WHERE counts_as_sale AND (NOT affects_stock OR variant_id IS NULL);
CREATE OR REPLACE VIEW core.v_sales_line WITH (security_invoker = true) AS
SELECT m.business_date, m.business_time, m.stock_date, m.occurred_local,
       m.document_id, m.document_no, m.document_line_id, m.line_no, mt.code AS movement_type_code,
       m.corporation_id, m.subsidiary_id, m.brand_id, m.country_id, m.region_id, m.sector_id,
       m.site_id, m.site_code, m.workstation_id,
       m.variant_id, m.style_id, m.upc, m.sku,
       m.category_l1_id, m.category_l1_code, m.category_l2_id, m.category_l2_code,
       m.category_l3_id, m.category_l3_code, m.vendor_id, m.vendor_code,
       m.customer_id, m.employee_id, m.cashier_id, m.price_level_id, m.tax_code_id, m.tax_rate,
       -m.qty                                AS units,
       -m.line_ext_price                     AS net_sales,          -- excl. tax, rounded lines (D79)
       -m.line_ext_price_wt                  AS gross_sales,        -- incl. tax
       -m.line_ext_tax                       AS tax,
       -m.line_ext_discount                  AS discount,
       -m.line_ext_cost                      AS cost,
       -m.line_ext_margin                    AS margin,
       m.source_system_id
FROM core.stock_movement m
JOIN core.movement_type mt ON mt.id = m.movement_type_id
WHERE m.doc_class = 'SALES'
UNION ALL
-- Sold but not stocked (services, fees, loyalty items), or an item the source no longer has: no movement,
-- so read from the receipt line.
SELECT d.business_date, d.business_time, d.stock_date, d.occurred_local,
       d.id, d.document_no, l.id, l.line_no, (CASE WHEN l.line_qty < 0 THEN 'RETURN' ELSE 'SALE' END)::core.code_t,
       s.corporation_id, s.subsidiary_id, s.brand_id, s.country_id, s.region_id, s.sector_id,
       d.site_id, s.site_code, d.workstation_id,
       l.variant_id, v.style_id, v.upc, v.sku,
       (CASE c.level WHEN 1 THEN c.id WHEN 2 THEN p1.id WHEN 3 THEN p2.id END)::core.id_t,
       (CASE c.level WHEN 1 THEN c.code WHEN 2 THEN p1.code WHEN 3 THEN p2.code END)::core.code_t,
       (CASE c.level WHEN 2 THEN c.id WHEN 3 THEN p1.id END)::core.id_t, (CASE c.level WHEN 2 THEN c.code WHEN 3 THEN p1.code END)::core.code_t,
       (CASE c.level WHEN 3 THEN c.id END)::core.id_t, (CASE c.level WHEN 3 THEN c.code END)::core.code_t, ve.id, ve.vendor_code,
       d.customer_id, coalesce(l.employee_id, d.employee_id)::core.id_t, d.cashier_id, l.price_level_id, l.tax_code_id, NULL::core.rate_t,
       l.line_qty::numeric, l.line_ext_price::numeric, l.line_ext_price_wt::numeric, l.line_ext_tax::numeric,
       l.line_ext_discount::numeric, l.line_ext_cost::numeric, l.line_ext_margin::numeric, d.source_system_id
FROM core.sales_document_line l
JOIN core.sales_document d ON d.id = l.document_id
JOIN core.document_type dt ON dt.id = d.document_type_id AND dt.doc_class = 'SALES'
JOIN core.site s ON s.id = d.site_id
LEFT JOIN core.product_variant v ON v.id = l.variant_id
LEFT JOIN core.style sy ON sy.id = v.style_id
LEFT JOIN core.product_category c ON c.id = coalesce(v.category_id, sy.category_id)
LEFT JOIN core.product_category p1 ON p1.id = c.parent_id
LEFT JOIN core.product_category p2 ON p2.id = p1.parent_id
LEFT JOIN core.vendor ve ON ve.id = coalesce(v.vendor_id, sy.vendor_id)
WHERE l.counts_as_sale AND (NOT l.affects_stock OR l.variant_id IS NULL);

\ir document_rows.sql

-- M59 (§5.12): date ranges by name, for dashboards and Explore.
\ir date_ranges.sql

-- M54 (§4.10): the field picker's canned queries, fields and captions.
\ir field_picker.sql
