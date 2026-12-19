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

-- Owners limit who sees a view (M11). No rows = published, visible to all users.
-- The owner key says what it is: a user's login_name, UG_ + user_group.code, or LOC_ + site_code.
CREATE TABLE IF NOT EXISTS metra.custom_view_owner (
    custom_view_code core.code_t NOT NULL REFERENCES metra.custom_view (code) ON DELETE CASCADE,
    owner            varchar(100) NOT NULL,
    PRIMARY KEY (custom_view_code, owner)
);

-- Earlier spike layouts: a draft and a published copy, then an is_published flag. Keep the
-- latest saved design; a published view stays owner-less (visible to all), anything else
-- goes to the ADMIN group until someone gives it an owner.
DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_schema = 'metra' AND table_name = 'custom_view' AND column_name = 'draft_xml') THEN
        ALTER TABLE metra.custom_view ADD COLUMN IF NOT EXISTS is_published boolean NOT NULL DEFAULT false;
        UPDATE metra.custom_view SET is_published = published_xml IS NOT NULL,
                                     draft_xml = COALESCE(draft_xml, published_xml);
        ALTER TABLE metra.custom_view RENAME COLUMN draft_xml TO dashboard_xml;
        ALTER TABLE metra.custom_view DROP COLUMN published_xml, DROP COLUMN published_local;
    END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_schema = 'metra' AND table_name = 'custom_view' AND column_name = 'is_published') THEN
        INSERT INTO metra.custom_view_owner (custom_view_code, owner)
        SELECT code, 'UG_ADMIN' FROM metra.custom_view WHERE NOT is_published ON CONFLICT DO NOTHING;
        ALTER TABLE metra.custom_view DROP COLUMN is_published;
    END IF;
    IF EXISTS (SELECT 1 FROM information_schema.columns
               WHERE table_schema = 'metra' AND table_name = 'custom_view' AND column_name = 'owner_type') THEN
        INSERT INTO metra.custom_view_owner (custom_view_code, owner)
        SELECT code, CASE owner_type WHEN 'group' THEN 'UG_' WHEN 'location' THEN 'LOC_' ELSE '' END || owner_code
        FROM metra.custom_view WHERE owner_type IS NOT NULL ON CONFLICT DO NOTHING;
        ALTER TABLE metra.custom_view DROP CONSTRAINT IF EXISTS custom_view_owner_ck,
                                      DROP COLUMN owner_type, DROP COLUMN owner_code;
    END IF;
END $$;

COMMENT ON TABLE metra.custom_view IS
    'Spike: IntuiMetra Custom Views. Saved by IntuiMetra Central''s web designer. A view with no owners (metra.custom_view_owner) is published, visible to all users.';
COMMENT ON TABLE metra.custom_view_owner IS
    'Spike: who a Custom View is for. owner = login_name (a user), UG_ + user_group.code (a group) or LOC_ + site_code (a location). Several owners widen the audience; none = published.';
GRANT SELECT, INSERT, UPDATE, DELETE ON metra.custom_view, metra.custom_view_owner TO intuimetra_app;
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
