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
COMMENT ON COLUMN report.sales_daily.cost          IS 'Cost of the units sold, as the source system reported it (D11).';
COMMENT ON COLUMN report.sales_daily.margin        IS 'net_sales minus cost.';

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
