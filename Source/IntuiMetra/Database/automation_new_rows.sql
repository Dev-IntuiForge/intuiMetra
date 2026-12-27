-- Only when there are new rows (M67, design note §5.2): what each task has sent, so it is sent once.
-- Run as postgres, after automation_printing.sql, with document_rows.sql. Safe to run again.
BEGIN;

ALTER TABLE metra.task_run ADD COLUMN IF NOT EXISTS new_rows integer;
ALTER TABLE metra.task_run ADD COLUMN IF NOT EXISTS seen_rows integer;
COMMENT ON COLUMN metra.task_run.new_rows IS 'A task that sends only new rows: how many there were, of seen_rows altogether.';

-- Rows are known by a hash of what identifies them, so no customer's data is kept here.
CREATE TABLE IF NOT EXISTS metra.task_row_sent (
    view_code       varchar(40) NOT NULL REFERENCES metra.custom_view (code) ON DELETE CASCADE,
    task_id         integer NOT NULL,
    row_key         uuid NOT NULL,
    written_local   timestamp,                              -- the row's loaded_local when it was sent
    seen_by         varchar(40),                            -- the user of the last run that saw it: another's may not be allowed to
    PRIMARY KEY (view_code, task_id, row_key)
);
COMMENT ON TABLE metra.task_row_sent IS 'The rows a task has sent (M67). Written only once its steps have worked.';

-- In a run's files, and not yet known to have been sent. Kept with the run, so it lasts through a print step, a restart and Try again.
CREATE TABLE IF NOT EXISTS metra.task_row_run (
    run_id          bigint NOT NULL REFERENCES metra.task_run (id) ON DELETE CASCADE,
    row_key         uuid NOT NULL,
    written_local   timestamp,
    PRIMARY KEY (run_id, row_key)
);
COMMENT ON TABLE metra.task_row_run IS 'The new rows in a run''s files (M67), until its steps have worked and they move to task_row_sent.';

GRANT SELECT, INSERT, UPDATE, DELETE ON metra.task_row_sent, metra.task_row_run TO intuimetra_app;

COMMIT;
