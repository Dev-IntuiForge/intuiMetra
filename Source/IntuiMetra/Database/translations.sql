-- =============================================================================
-- Translations (M73, design note §4.8): the site's own words, by type. Included by spike_setup.sql,
-- after field_picker.sql; can be run by itself, as postgres, on a database that has been set up.
-- Safe to run again. Replaces metra.column_caption, whose captions move here as the defaults.
-- Run it before the server that needs it, with the older server stopped.
-- =============================================================================
BEGIN;

CREATE TABLE IF NOT EXISTS metra.translation (
    id              bigint       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    type            varchar(20)  CHECK (btrim(type) <> ''),
    source          varchar(500) NOT NULL CHECK (btrim(source) <> ''),
    view_name       varchar(63)  CHECK (view_name IS NULL OR type = 'column'),
    text            varchar(500) NOT NULL CHECK (btrim(text) <> ''),
    is_default      boolean      NOT NULL DEFAULT false,
    modified_local  core.local_ts NOT NULL DEFAULT localtimestamp(0),
    modified_by     varchar(100)
);
-- Languages (M76): general translations only, so far.
ALTER TABLE metra.translation ADD COLUMN IF NOT EXISTS language varchar(10);
ALTER TABLE metra.translation DROP CONSTRAINT IF EXISTS translation_language_check;
ALTER TABLE metra.translation ADD CONSTRAINT translation_language_check CHECK (language IS NULL OR (type IS NULL AND language ~ '^[a-z]{2}(-[A-Z]{2})?$'));
DROP INDEX IF EXISTS metra.ux_translation_text, metra.ux_translation_default;
CREATE UNIQUE INDEX IF NOT EXISTS ux_translation_words ON metra.translation (type, language, source, view_name, lower(text)) NULLS NOT DISTINCT;
CREATE UNIQUE INDEX IF NOT EXISTS ux_translation_one_default ON metra.translation (type, language, source, view_name) NULLS NOT DISTINCT WHERE is_default;
COMMENT ON TABLE metra.translation IS
    'The site''s words for things (M73). type: NULL = general, column = the captions of a field. A source can have several; at most one is the default. A field with no default is headed by its name.';
COMMENT ON COLUMN metra.translation.language IS 'General translations only: the language of the text, as a code such as es. NULL = the site''s own words, in any language.';
COMMENT ON COLUMN metra.translation.source IS 'What is translated: the field''s name for a column, else the original words.';
COMMENT ON COLUMN metra.translation.view_name IS 'Columns only: the one view in report it is for; NULL = every view. A view''s own default wins.';
GRANT SELECT, INSERT, UPDATE, DELETE ON metra.translation TO intuimetra_app;

DO $$
BEGIN
    IF to_regclass('metra.column_caption') IS NULL THEN RETURN; END IF;
    IF EXISTS (SELECT 1 FROM metra.column_caption WHERE language_code IS NOT NULL) THEN
        RAISE EXCEPTION 'metra.column_caption has captions in other languages, which metra.translation has no place for yet. Nothing was changed.';
    END IF;
    INSERT INTO metra.translation (type, source, view_name, text, is_default, modified_local, modified_by)
        SELECT 'column', column_name, view_name, caption, true, modified_local, modified_by FROM metra.column_caption
        ON CONFLICT DO NOTHING;
    DROP TABLE metra.column_caption;
END $$;

-- IntuiMetra's own captions. A field the site has any caption for is left as it is.
INSERT INTO metra.translation (type, source, text, is_default)
SELECT 'column', v.source, v.text, true FROM (VALUES
    ('business_date', 'Date'), ('site_name', 'Store'), ('site_code', 'Store code'), ('brand_name', 'Brand'), ('category', 'Category'),
    ('units', 'Units'), ('net_sales', 'Net sales'), ('gross_sales', 'Sales incl. tax'), ('cost', 'Cost'), ('margin', 'Margin'),
    ('style_code', 'Style'), ('style_description', 'Description'), ('size', 'Size'), ('attribute', 'Colour'), ('sku', 'SKU'), ('upc', 'Barcode'),
    ('on_hand_qty', 'On hand'), ('on_hand_cost', 'Stock value at cost')) v(source, text)
WHERE NOT EXISTS (SELECT 1 FROM metra.translation t WHERE t.type = 'column' AND t.source = v.source);

COMMIT;
