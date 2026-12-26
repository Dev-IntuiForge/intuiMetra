-- Sending by email and FTP (M63, design note §5.2): the site's mail server, and how each FTP site is
-- recognised. Passwords are encrypted by the server, with keys kept outside the database.
-- Run as postgres, after automation_runs.sql. Safe to run again.
BEGIN;

ALTER TABLE metra.ftp_site ADD COLUMN IF NOT EXISTS trusted_key text;
ALTER TABLE metra.ftp_site ADD COLUMN IF NOT EXISTS rename_after boolean NOT NULL DEFAULT true;
COMMENT ON COLUMN metra.ftp_site.trusted_key IS
    'SHA-256 of the server''s SSH key (SFTP), or of a certificate Windows doesn''t trust (FTPS), as someone approved it. Nothing is sent to a server that shows another.';
COMMENT ON COLUMN metra.ftp_site.rename_after IS 'Upload under a temporary name, then rename, so nothing picks up half a file.';

CREATE TABLE IF NOT EXISTS metra.mail_server (
    id              smallint PRIMARY KEY DEFAULT 1,
    host            varchar(255) NOT NULL,
    port            integer,                                -- none = the usual port for its security
    security        varchar(10) NOT NULL DEFAULT 'starttls',
    sign_in         varchar(10) NOT NULL DEFAULT 'password',
    user_name       varchar(255),                           -- Microsoft 365: the mailbox it sends as
    tenant          varchar(255),
    client_id       varchar(64),
    secret_enc      text,                                   -- the password, or the Microsoft 365 app's client secret
    from_address    varchar(255) NOT NULL,
    from_name       varchar(100),
    trusted_key     text,                                   -- SHA-256 of a certificate Windows doesn't trust, once approved
    modified_by     varchar(100),
    modified_local  timestamp NOT NULL DEFAULT localtimestamp(0),
    CONSTRAINT mail_server_one_ck CHECK (id = 1),
    CONSTRAINT mail_server_port_ck CHECK (port BETWEEN 1 AND 65535),
    CONSTRAINT mail_server_security_ck CHECK (security IN ('tls', 'starttls', 'none')),
    CONSTRAINT mail_server_sign_in_ck CHECK (sign_in IN ('none', 'password', 'microsoft')),
    -- A password never goes over an open connection.
    CONSTRAINT mail_server_open_ck CHECK (security <> 'none' OR sign_in = 'none')
);
COMMENT ON TABLE metra.mail_server IS 'The site''s one mail server (M63), set by an administrator. The secret is encrypted and is never sent to a page.';

GRANT SELECT, INSERT, UPDATE, DELETE ON metra.mail_server TO intuimetra_app;

COMMIT;
