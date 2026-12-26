-- Running automation tasks (M62, design note §5.2): each run of a task, and one log of everything that
-- happens. An alert is an event that needs someone to act; it goes to IntuiPortal from this log (not built).
-- Run as postgres, after automation_tasks.sql. Safe to run again.
BEGIN;

CREATE TABLE IF NOT EXISTS metra.task_run (
    id               bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    view_code        varchar(40) NOT NULL,                  -- kept after the view is deleted, so no foreign key
    view_name        varchar(100) NOT NULL,
    task_id          integer NOT NULL,
    task_name        varchar(100) NOT NULL,
    trigger          varchar(10) NOT NULL DEFAULT 'manual',
    run_as_user_id   varchar(40),                           -- whose data it holds (M50)
    user_name        varchar(100),
    status           varchar(10) NOT NULL DEFAULT 'queued',
    queued_local     timestamp NOT NULL DEFAULT localtimestamp(0),
    started_local    timestamp,
    finished_local   timestamp,
    message          text,
    definition       jsonb NOT NULL,                        -- the task as it was when it was asked to run
    steps            jsonb NOT NULL DEFAULT '[]',           -- each step's result, by its id
    files            jsonb NOT NULL DEFAULT '[]',           -- name, bytes, rows
    kept_in          text,                                  -- the folder the files are in now; NULL when there are none
    CONSTRAINT task_run_status_ck CHECK (status IN ('queued', 'running', 'success', 'failed', 'nothing')),
    CONSTRAINT task_run_trigger_ck CHECK (trigger IN ('manual', 'schedule'))
);
-- One run of a task at a time, whoever asks.
CREATE UNIQUE INDEX IF NOT EXISTS task_run_one_uq ON metra.task_run (view_code, task_id) WHERE status IN ('queued', 'running');
CREATE INDEX IF NOT EXISTS task_run_task_ix ON metra.task_run (view_code, task_id, id DESC);
COMMENT ON TABLE metra.task_run IS 'Runs of Custom Views'' automation tasks (M62): the files made and each step''s result. Never a file''s contents.';

CREATE TABLE IF NOT EXISTS metra.event_log (
    id               bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    at_local         timestamp NOT NULL DEFAULT localtimestamp(0),
    at_utc           timestamptz NOT NULL DEFAULT now(),
    level            varchar(10) NOT NULL,
    code             varchar(40) NOT NULL,                  -- UPPER_SNAKE, as IntuiPortal's alerts
    subject          varchar(100),                          -- what it is about: an alert is cleared by its code and subject
    message          text NOT NULL,
    run_id           bigint,
    step_id          integer,
    user_name        varchar(100),
    cleared_local    timestamp,                             -- alerts only: when it was put right
    CONSTRAINT event_log_level_ck CHECK (level IN ('info', 'warning', 'alert'))
);
CREATE INDEX IF NOT EXISTS event_log_run_ix ON metra.event_log (run_id);
CREATE INDEX IF NOT EXISTS event_log_open_ix ON metra.event_log (code, subject) WHERE level = 'alert' AND cleared_local IS NULL;
COMMENT ON TABLE metra.event_log IS 'What the server did (M62), automation first. Never passwords or the contents of a file.';

GRANT SELECT, INSERT, UPDATE, DELETE ON metra.task_run, metra.event_log TO intuimetra_app;

COMMIT;
