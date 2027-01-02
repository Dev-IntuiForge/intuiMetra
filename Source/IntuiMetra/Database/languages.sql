-- =============================================================================
-- Each user's language (M77, design note §4.8). Included by spike_setup.sql, after translations_es.sql;
-- can be run by itself, as postgres. Safe to run again. Run it before the server that needs it.
-- The site's own language is metra.app_setting 'language'. None chosen = English.
-- =============================================================================
BEGIN;
ALTER TABLE metra.app_user ADD COLUMN IF NOT EXISTS language varchar(10);
ALTER TABLE metra.app_user DROP CONSTRAINT IF EXISTS app_user_language_check;
ALTER TABLE metra.app_user ADD CONSTRAINT app_user_language_check CHECK (language ~ '^[a-z]{2}(-[A-Z]{2})?$');
COMMENT ON COLUMN metra.app_user.language IS 'The language the user reads IntuiMetra in, as a code such as es. NULL = the site''s. It changes words only, never currencies.';
COMMIT;
