-- =============================================================================
-- The field picker (M54, design note §4.10, §4.11): canned queries, what their fields are, and
-- default captions (M37, §4.8). Included by spike_setup.sql; re-runnable, and can be run by itself
-- on a database that has been set up. A re-run refreshes the canned queries and field details
-- IntuiMetra supplies, and never changes a caption that is already there.
-- =============================================================================

-- A canned query is a report view, sometimes with one fixed condition (sales lines only; stock below zero).
CREATE TABLE IF NOT EXISTS metra.canned_query (
    code            core.code_t  PRIMARY KEY,
    name            varchar(100) NOT NULL,
    folder          varchar(200),
    description     text,
    view_name       varchar(63)  NOT NULL,
    filter_column   varchar(63),
    filter_operator varchar(2)   CHECK (filter_operator IN ('=', '<>', '<', '>', '<=', '>=')),
    filter_value    varchar(100),
    sort_order      int          NOT NULL DEFAULT 100,
    is_active       boolean      NOT NULL DEFAULT true,
    CHECK (num_nonnulls(filter_column, filter_operator, filter_value) IN (0, 3))
);
COMMENT ON TABLE metra.canned_query IS
    'Ready-made queries the field picker offers (M54): a report view, optionally with one fixed condition. folder is Category/Subcategory, as for Custom Views; Alerts holds the ones where every row needs attention.';

-- What a view's field is. A view or field with no row here still works: the picker goes by the column's type.
CREATE TABLE IF NOT EXISTS metra.view_field (
    view_name       varchar(63)  NOT NULL,
    column_name     varchar(63)  NOT NULL,
    field_group     varchar(50),
    role            varchar(10)  NOT NULL CHECK (role IN ('dimension', 'measure')),
    format          varchar(10)  CHECK (format IN ('money', 'qty')),
    default_summary varchar(20)  NOT NULL DEFAULT 'Sum',
    sort_order      int          NOT NULL DEFAULT 100,
    PRIMARY KEY (view_name, column_name)
);
COMMENT ON TABLE metra.view_field IS
    'What each field of a report view is, for the field picker (M54): dimension or measure, its group, format and usual summary. Descriptions are the columns'' COMMENT ON; names are in metra.column_caption.';

-- Captions (M37). No view: the field in every view. No language: the default.
CREATE TABLE IF NOT EXISTS metra.column_caption (
    column_name     varchar(63)  NOT NULL,
    view_name       varchar(63),
    language_code   varchar(10),
    caption         varchar(100) NOT NULL CHECK (btrim(caption) <> ''),
    modified_local  core.local_ts NOT NULL DEFAULT localtimestamp(0),
    modified_by     varchar(100),
    UNIQUE NULLS NOT DISTINCT (column_name, view_name, language_code)
);
COMMENT ON TABLE metra.column_caption IS
    'Default captions by field name (M37, M54). The field picker fills a caption in from here, else the field name. view_name null = every view; language_code null = the default language. A site''s caption is never replaced by an update.';

GRANT SELECT ON metra.canned_query, metra.view_field TO intuimetra_app;
GRANT SELECT, INSERT, UPDATE ON metra.column_caption TO intuimetra_app;

INSERT INTO metra.canned_query (code, name, folder, description, view_name, filter_column, filter_operator, filter_value, sort_order) VALUES
    ('DAILY_SALES',    'Daily sales',    'Sales',            'Units, sales, cost and margin by trading day, store, brand and category.', 'sales_daily', NULL, NULL, NULL, 10),
    ('STOCK_ON_HAND',  'Stock on hand',  'Inventory',        'What each store has now, item by item, with its value at cost.', 'on_hand', NULL, NULL, NULL, 20),
    ('NEGATIVE_STOCK', 'Negative stock', 'Alerts/Inventory', 'Items a store has sold or sent more of than it had. Every row needs attention; no rows means all is well.', 'on_hand', 'on_hand_qty', '<', '0', 30)
ON CONFLICT (code) DO UPDATE SET name = EXCLUDED.name, folder = EXCLUDED.folder, description = EXCLUDED.description, view_name = EXCLUDED.view_name,
    filter_column = EXCLUDED.filter_column, filter_operator = EXCLUDED.filter_operator, filter_value = EXCLUDED.filter_value, sort_order = EXCLUDED.sort_order;

INSERT INTO metra.view_field (view_name, column_name, field_group, role, format, sort_order) VALUES
    ('sales_daily', 'business_date',     'Dates',   'dimension', NULL,    10),
    ('sales_daily', 'site_name',         'Store',   'dimension', NULL,    20),
    ('sales_daily', 'site_code',         'Store',   'dimension', NULL,    21),
    ('sales_daily', 'brand_name',        'Store',   'dimension', NULL,    22),
    ('sales_daily', 'category',          'Item',    'dimension', NULL,    30),
    ('sales_daily', 'units',             'Amounts', 'measure',   'qty',   40),
    ('sales_daily', 'net_sales',         'Amounts', 'measure',   'money', 41),
    ('sales_daily', 'gross_sales',       'Amounts', 'measure',   'money', 42),
    ('sales_daily', 'cost',              'Amounts', 'measure',   'money', 43),
    ('sales_daily', 'margin',            'Amounts', 'measure',   'money', 44),
    ('on_hand',     'site_name',         'Store',   'dimension', NULL,    10),
    ('on_hand',     'site_code',         'Store',   'dimension', NULL,    11),
    ('on_hand',     'style_code',        'Item',    'dimension', NULL,    20),
    ('on_hand',     'style_description', 'Item',    'dimension', NULL,    21),
    ('on_hand',     'size',              'Item',    'dimension', NULL,    22),
    ('on_hand',     'attribute',         'Item',    'dimension', NULL,    23),
    ('on_hand',     'sku',               'Item',    'dimension', NULL,    24),
    ('on_hand',     'upc',               'Item',    'dimension', NULL,    25),
    ('on_hand',     'on_hand_qty',       'Amounts', 'measure',   'qty',   30),
    ('on_hand',     'on_hand_cost',      'Amounts', 'measure',   'money', 31)
ON CONFLICT (view_name, column_name) DO UPDATE SET field_group = EXCLUDED.field_group, role = EXCLUDED.role, format = EXCLUDED.format, sort_order = EXCLUDED.sort_order;

INSERT INTO metra.column_caption (column_name, caption) VALUES
    ('business_date', 'Date'), ('site_name', 'Store'), ('site_code', 'Store code'), ('brand_name', 'Brand'), ('category', 'Category'),
    ('units', 'Units'), ('net_sales', 'Net sales'), ('gross_sales', 'Sales incl. tax'), ('cost', 'Cost'), ('margin', 'Margin'),
    ('style_code', 'Style'), ('style_description', 'Description'), ('size', 'Size'), ('attribute', 'Colour'), ('sku', 'SKU'), ('upc', 'Barcode'),
    ('on_hand_qty', 'On hand'), ('on_hand_cost', 'Stock value at cost')
ON CONFLICT DO NOTHING;
