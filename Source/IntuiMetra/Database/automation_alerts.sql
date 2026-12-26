-- Alerts to IntuiPortal through IFAgent's relay (M64, design note §5.2). The event log is also the queue:
-- an alert, and later its all-clear, is marked once the relay has it safely.
-- Run as postgres, after automation_runs.sql. Safe to run again.
BEGIN;

ALTER TABLE metra.event_log ADD COLUMN IF NOT EXISTS relayed_local timestamp;
ALTER TABLE metra.event_log ADD COLUMN IF NOT EXISTS clear_relayed_local timestamp;
COMMENT ON COLUMN metra.event_log.relayed_local IS 'Alerts only: when IFAgent took it for IntuiPortal.';
COMMENT ON COLUMN metra.event_log.clear_relayed_local IS 'Alerts only: when IFAgent took the news that it was put right.';
CREATE INDEX IF NOT EXISTS event_log_relay_ix ON metra.event_log (id)
    WHERE level = 'alert' AND (relayed_local IS NULL OR (cleared_local IS NOT NULL AND clear_relayed_local IS NULL));

COMMIT;
