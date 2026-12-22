-- =============================================================================
-- IntuiForge database — cluster-level roles (DRAFT v0, for review)
-- Run once per PostgreSQL cluster by the installer, as a superuser, at every
-- Postgres tier (store server and POA). Assumes PostgreSQL 15+.
--
-- Default authentication is Windows SSPI (D23): pg_hba.conf uses `sspi` for the
-- service account and a pg_ident map ties it to intui_loader. No passwords are
-- created here. A per-install, DPAPI-protected password is the fallback only
-- (Analysis §4.3), set by the installer with ALTER ROLE ... PASSWORD.
-- =============================================================================

CREATE DATABASE intuiforge;   -- D37

-- Owns every schema and object; used only by the installer / migrations.
CREATE ROLE intui_owner  NOLOGIN;

-- IntuiMetra agents + loader, and the replication service: DML only. Partitions are
-- created through core.ensure_month_partition and core.ensure_movement_partition (SECURITY DEFINER), not by DDL rights.
CREATE ROLE intui_loader NOLOGIN;

-- IntuiPOS (D16): DML on core, limited to rows with source_system = INTUIPOS
-- (enforced in the application now, row-level security later).
CREATE ROLE intui_pos    NOLOGIN;

-- Dashboards, report writers, consultants: read-only.
CREATE ROLE intui_reader NOLOGIN;

-- Login roles are created per install and granted a group role, e.g.:
--   CREATE ROLE "intui_svc" LOGIN;       -- mapped from the Windows service account via pg_ident
--   GRANT intui_loader TO "intui_svc";
--   CREATE ROLE "intui_install" LOGIN;   -- mapped from the installing administrator
--   GRANT intui_owner TO "intui_install";
--   ALTER DATABASE intuiforge OWNER TO intui_owner;
