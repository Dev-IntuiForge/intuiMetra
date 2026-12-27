-- Print steps (M66, design note §5.2). The server's service can't print, so a run that reaches a print step is
-- parked until the tray app on the server's PC has done it, while other tasks run. And each user's Printer 1 to 3 (§5.1a).
-- Run as postgres, after automation_schedule.sql. Safe to run again.
BEGIN;

ALTER TABLE metra.task_run DROP CONSTRAINT IF EXISTS task_run_status_ck;
ALTER TABLE metra.task_run ADD CONSTRAINT task_run_status_ck CHECK (status IN ('queued', 'running', 'parked', 'success', 'failed', 'nothing', 'missed'));
ALTER TABLE metra.task_run ADD COLUMN IF NOT EXISTS wait_until_local timestamp;
ALTER TABLE metra.task_run ADD COLUMN IF NOT EXISTS claim_token varchar(32);
ALTER TABLE metra.task_run ADD COLUMN IF NOT EXISTS claimed_local timestamp;
COMMENT ON COLUMN metra.task_run.wait_until_local IS 'Parked: when it gives up waiting for the tray app. Kept while the run goes on, so its earlier steps aren''t checked again.';
COMMENT ON COLUMN metra.task_run.claim_token IS 'Parked: given to the tray app that took the step; only its holder can fetch the files and say how it went.';
COMMENT ON COLUMN metra.task_run.claimed_local IS 'Parked: when that tray app was last heard from.';
-- One run of a task at a time, a parked one included.
DROP INDEX IF EXISTS metra.task_run_one_uq;
CREATE UNIQUE INDEX task_run_one_uq ON metra.task_run (view_code, task_id) WHERE status IN ('queued', 'running', 'parked');

CREATE TABLE IF NOT EXISTS metra.user_printer (
    user_id         varchar(40) NOT NULL REFERENCES metra.app_user (id) ON DELETE CASCADE,
    number          smallint NOT NULL,
    printer         varchar(260) NOT NULL,                  -- as Windows names it on the server's PC
    tray            varchar(100),                           -- none = as the printer is set up
    paper           varchar(100),
    modified_by     varchar(100),
    modified_local  timestamp NOT NULL DEFAULT localtimestamp(0),
    PRIMARY KEY (user_id, number),
    CONSTRAINT user_printer_number_ck CHECK (number BETWEEN 1 AND 3)
);
COMMENT ON TABLE metra.user_printer IS
    'What Printer 1 to 3 in a task mean for each user (M66). A run uses those of the user it runs as. No Printer 1 = the default printer of whoever is signed in to the server''s PC.';
GRANT SELECT, INSERT, UPDATE, DELETE ON metra.user_printer TO intuimetra_app;

COMMIT;
