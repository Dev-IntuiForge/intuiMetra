-- When automation tasks run (M61, M65, design note §5.2). The server keeps the schedule and runs it; it is
-- planned in IntuiMetra's schedule window, opened from the tray app on the server's PC.
-- Replaces the first spike's jobs, runners and runs (M40), and removes their tables if no job was ever kept.
-- Run as postgres, after automation_alerts.sql. Safe to run again.
BEGIN;

CREATE TABLE IF NOT EXISTS metra.task_schedule (
    id                   bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- Task ids are only unique within a view, so a schedule never outlives its view.
    view_code            core.code_t NOT NULL REFERENCES metra.custom_view (code) ON DELETE CASCADE,
    task_ids             integer[] NOT NULL DEFAULT '{}',   -- none = every task the view has
    start_local          timestamp NOT NULL,                -- the first run, and the time of day of every run
    rrule                text,                              -- iCalendar RRULE; none = runs once
    recurrence_exception text,                              -- runs taken out in the calendar
    enabled              boolean NOT NULL DEFAULT true,
    run_as_user_id       varchar(40) NOT NULL,              -- whose data the runs hold: whoever last saved it (M50)
    user_name            varchar(100),
    from_local           timestamp NOT NULL,                -- when its times were last set: earlier ones aren't due
    last_local           timestamp,                         -- the latest time dealt with, run or missed
    created_local        timestamp NOT NULL DEFAULT localtimestamp(0),
    modified_local       timestamp NOT NULL DEFAULT localtimestamp(0)
);
CREATE INDEX IF NOT EXISTS task_schedule_view_ix ON metra.task_schedule (view_code);
COMMENT ON TABLE metra.task_schedule IS
    'When Custom Views'' automation tasks run (M65). All times are local wall-clock times, so 07:00 stays 07:00 across daylight saving.';
GRANT SELECT, INSERT, UPDATE, DELETE ON metra.task_schedule TO intuimetra_app;

ALTER TABLE metra.task_run ADD COLUMN IF NOT EXISTS schedule_id bigint;
ALTER TABLE metra.task_run ADD COLUMN IF NOT EXISTS occurrence_local timestamp;
COMMENT ON COLUMN metra.task_run.occurrence_local IS 'The time it was planned for; NULL when someone chose Run now.';
ALTER TABLE metra.task_run DROP CONSTRAINT IF EXISTS task_run_status_ck;
ALTER TABLE metra.task_run ADD CONSTRAINT task_run_status_ck CHECK (status IN ('queued', 'running', 'parked', 'success', 'failed', 'nothing', 'missed'));
-- A planned time runs each task once, whatever restarts.
CREATE UNIQUE INDEX IF NOT EXISTS task_run_occurrence_uq ON metra.task_run (schedule_id, task_id, occurrence_local) WHERE schedule_id IS NOT NULL;

-- The spike's tables, only when they hold nothing anyone planned.
DO $$
DECLARE kept bigint := 0;
BEGIN
    IF to_regclass('metra.automation_job') IS NULL THEN RETURN; END IF;
    EXECUTE 'SELECT (SELECT count(*) FROM metra.automation_job) + (SELECT count(*) FROM metra.automation_run)' INTO kept;
    IF kept > 0 THEN RAISE NOTICE 'metra.automation_job and its runs are no longer used, but hold % rows, so they were left', kept; RETURN; END IF;
    DROP TABLE metra.automation_run, metra.automation_job, metra.automation_runner;
END $$;

COMMIT;
