-- Automation task lists (M60, M61, design note §5.2). A Custom View's tasks are part of its definition:
-- a dashboard's are in its dashboard_xml, an Explore view's (it has no XML) in settings_xml. They name
-- the site's email lists, FTP sites and folders, which are kept here, so a definition never holds an
-- address, a path or a password.
-- Run as postgres. Safe to run again.
BEGIN;

ALTER TABLE metra.custom_view ADD COLUMN IF NOT EXISTS settings_xml text;
COMMENT ON COLUMN metra.custom_view.settings_xml IS
    'An Explore view''s own settings, such as its automation tasks: the same <Custom> node a dashboard keeps inside its XML (M56, M60). NULL for dashboards.';

CREATE TABLE IF NOT EXISTS metra.email_list (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    name            varchar(60) NOT NULL,
    to_addresses    text[] NOT NULL DEFAULT '{}',
    cc_addresses    text[] NOT NULL DEFAULT '{}',
    bcc_addresses   text[] NOT NULL DEFAULT '{}',
    modified_by     varchar(100),
    modified_local  timestamp NOT NULL DEFAULT localtimestamp(0)
);
CREATE UNIQUE INDEX IF NOT EXISTS email_list_name_uq ON metra.email_list (lower(name));
COMMENT ON TABLE metra.email_list IS 'Named email lists (M60): a task picks one by name, so changing a list changes every task that uses it.';

CREATE TABLE IF NOT EXISTS metra.ftp_site (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    name            varchar(60) NOT NULL,
    protocol        varchar(5) NOT NULL DEFAULT 'sftp',
    host            varchar(255) NOT NULL,
    port            integer,                                -- none = the protocol's usual port
    folder          text,
    user_name       varchar(128),
    password_enc    text,                                   -- encrypted by the server, with keys kept outside the database
    modified_by     varchar(100),
    modified_local  timestamp NOT NULL DEFAULT localtimestamp(0),
    CONSTRAINT ftp_site_protocol_ck CHECK (protocol IN ('sftp', 'ftps', 'ftp')),
    CONSTRAINT ftp_site_port_ck CHECK (port BETWEEN 1 AND 65535)
);
CREATE UNIQUE INDEX IF NOT EXISTS ftp_site_name_uq ON metra.ftp_site (lower(name));
COMMENT ON TABLE metra.ftp_site IS 'Named FTP sites (M60). The password is encrypted and is never sent to a page.';

CREATE TABLE IF NOT EXISTS metra.output_folder (
    id              bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    name            varchar(60) NOT NULL,
    path            text NOT NULL,
    modified_by     varchar(100),
    modified_local  timestamp NOT NULL DEFAULT localtimestamp(0)
);
CREATE UNIQUE INDEX IF NOT EXISTS output_folder_name_uq ON metra.output_folder (lower(name));
COMMENT ON TABLE metra.output_folder IS 'Named folders (M60) the server writes files to: full paths, as a Windows service has no mapped drives.';

GRANT SELECT, INSERT, UPDATE, DELETE ON metra.email_list, metra.ftp_site, metra.output_folder TO intuimetra_app;

COMMIT;
