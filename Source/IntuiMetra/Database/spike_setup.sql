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
    folder           varchar(100),                      -- "Category/Subcategory" in the viewer's lists
    dashboard_xml    text,                              -- saved by the designer; what the viewer shows
    created_local    core.local_ts NOT NULL DEFAULT localtimestamp(0),
    modified_local   core.local_ts NOT NULL DEFAULT localtimestamp(0)
);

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

-- Dashboard role (the `IntuiMetra` connection, M6a): the reporting views and nothing else.
-- Views run with their owner's rights, so the role needs no access to core.
REVOKE ALL ON SCHEMA core, metra, sync, stage, pos FROM intuimetra_reader;
GRANT USAGE ON SCHEMA report TO intuimetra_reader;
GRANT SELECT ON ALL TABLES IN SCHEMA report TO intuimetra_reader;
GRANT EXECUTE ON FUNCTION report.on_hand_rows() TO intuimetra_reader;
