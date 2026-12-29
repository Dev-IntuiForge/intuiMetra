-- Data Sets (M68, design note §4.9a), Explore's successor: a Custom View over a database view, with named layouts.
-- Run as postgres. Safe to run again. The kind stays 'explore'.
BEGIN;

ALTER TABLE metra.custom_view ADD COLUMN IF NOT EXISTS main_view varchar(63);
ALTER TABLE metra.custom_view ADD COLUMN IF NOT EXISTS date_column varchar(63);
COMMENT ON COLUMN metra.custom_view.main_view IS
    'A Data Set''s view in report, without the schema. Its SQL is in metra.ud_view when it is the site''s own; sql_text is then NULL. NULL: the SQL stays in sql_text, because it uses the date parameters itself or was saved before Data Sets.';
COMMENT ON COLUMN metra.custom_view.date_column IS 'The column of main_view that the date range applies to; NULL = none.';
ALTER TABLE metra.custom_view ADD COLUMN IF NOT EXISTS details_json text;
COMMENT ON COLUMN metra.custom_view.details_json IS
    'A Data Set''s details: [ { "id", "name", "view" (det_..., in report), "parent" (a detail''s id; null = the main rows), "links": [ { "from", "to" } ] } ].';
COMMENT ON COLUMN metra.custom_view.layout_json IS
    'A Data Set''s named layouts: { "nextId", "default", "layouts": [ { "id", "name", "layout" } ] }. Saved before M68: the one layout by itself.';
COMMENT ON COLUMN metra.custom_view.kind IS 'dashboard (dashboard_xml) or explore (a Data Set, M48 and M68).';

ALTER TABLE metra.ud_view ADD COLUMN IF NOT EXISTS show_in_dashboards boolean NOT NULL DEFAULT true;
COMMENT ON COLUMN metra.ud_view.show_in_dashboards IS 'Offered in the designer''s Add element (M68). Elements that use the view already aren''t affected.';

COMMIT;
