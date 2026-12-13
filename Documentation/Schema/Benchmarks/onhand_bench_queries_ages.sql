-- Snapshot-age variant: on hand = snapshot at :snap + all movements with stock_date > :snap.
-- Run with: psql -v snap="'2026-12-06'" -f bench_age.sql
\timing on
\set hot  '\'V0000000000000000000000001\''
\set mid  '\'V0000000000000000000015000\''
\set loc  '\'L0000000000000000000000007\''
\echo '########## snapshot' :snap
SELECT count(*) AS movements_after_snapshot FROM stock_movement WHERE stock_date > :snap;
\echo '--- correctness vs full history (expect 0)'
SELECT count(*) AS mismatches FROM (
  SELECT location_id, variant_id, sum(qty) q FROM stock_movement GROUP BY 1,2) f
FULL JOIN (
  SELECT location_id, variant_id, sum(q) q FROM (
    SELECT location_id, variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date = :snap
    UNION ALL SELECT location_id, variant_id, qty FROM stock_movement WHERE stock_date > :snap) x GROUP BY 1,2) s
USING (location_id, variant_id) WHERE f.q IS DISTINCT FROM s.q;
\echo '--- A1 hot item, one store'
SELECT sum(q) FROM (SELECT audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date=:snap AND location_id=:loc AND variant_id=:hot UNION ALL SELECT qty FROM stock_movement WHERE stock_date>:snap AND location_id=:loc AND variant_id=:hot) x;
SELECT sum(q) FROM (SELECT audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date=:snap AND location_id=:loc AND variant_id=:hot UNION ALL SELECT qty FROM stock_movement WHERE stock_date>:snap AND location_id=:loc AND variant_id=:hot) x;
SELECT sum(q) FROM (SELECT audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date=:snap AND location_id=:loc AND variant_id=:hot UNION ALL SELECT qty FROM stock_movement WHERE stock_date>:snap AND location_id=:loc AND variant_id=:hot) x;
\echo '--- A2 hot item, all stores'
SELECT count(*), sum(q) FROM (SELECT location_id, sum(q) q FROM (SELECT location_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date=:snap AND variant_id=:hot UNION ALL SELECT location_id, qty FROM stock_movement WHERE stock_date>:snap AND variant_id=:hot) y GROUP BY 1) x;
SELECT count(*), sum(q) FROM (SELECT location_id, sum(q) q FROM (SELECT location_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date=:snap AND variant_id=:hot UNION ALL SELECT location_id, qty FROM stock_movement WHERE stock_date>:snap AND variant_id=:hot) y GROUP BY 1) x;
SELECT count(*), sum(q) FROM (SELECT location_id, sum(q) q FROM (SELECT location_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date=:snap AND variant_id=:hot UNION ALL SELECT location_id, qty FROM stock_movement WHERE stock_date>:snap AND variant_id=:hot) y GROUP BY 1) x;
\echo '--- A3 50-item grid, one store'
SELECT count(*), sum(q) FROM (SELECT variant_id, sum(q) q FROM (SELECT variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date=:snap AND location_id=:loc AND variant_id IN (SELECT 'V'||lpad(n::text,25,'0') FROM generate_series(1,50) n) UNION ALL SELECT variant_id, qty FROM stock_movement WHERE stock_date>:snap AND location_id=:loc AND variant_id IN (SELECT 'V'||lpad(n::text,25,'0') FROM generate_series(1,50) n)) y GROUP BY 1) x;
SELECT count(*), sum(q) FROM (SELECT variant_id, sum(q) q FROM (SELECT variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date=:snap AND location_id=:loc AND variant_id IN (SELECT 'V'||lpad(n::text,25,'0') FROM generate_series(1,50) n) UNION ALL SELECT variant_id, qty FROM stock_movement WHERE stock_date>:snap AND location_id=:loc AND variant_id IN (SELECT 'V'||lpad(n::text,25,'0') FROM generate_series(1,50) n)) y GROUP BY 1) x;
SELECT count(*), sum(q) FROM (SELECT variant_id, sum(q) q FROM (SELECT variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date=:snap AND location_id=:loc AND variant_id IN (SELECT 'V'||lpad(n::text,25,'0') FROM generate_series(1,50) n) UNION ALL SELECT variant_id, qty FROM stock_movement WHERE stock_date>:snap AND location_id=:loc AND variant_id IN (SELECT 'V'||lpad(n::text,25,'0') FROM generate_series(1,50) n)) y GROUP BY 1) x;
\echo '--- A4 whole store'
SELECT count(*), sum(q) FROM (SELECT variant_id, sum(q) q FROM (SELECT variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date=:snap AND location_id=:loc UNION ALL SELECT variant_id, qty FROM stock_movement WHERE stock_date>:snap AND location_id=:loc) y GROUP BY 1) x;
SELECT count(*), sum(q) FROM (SELECT variant_id, sum(q) q FROM (SELECT variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date=:snap AND location_id=:loc UNION ALL SELECT variant_id, qty FROM stock_movement WHERE stock_date>:snap AND location_id=:loc) y GROUP BY 1) x;
SELECT count(*), sum(q) FROM (SELECT variant_id, sum(q) q FROM (SELECT variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date=:snap AND location_id=:loc UNION ALL SELECT variant_id, qty FROM stock_movement WHERE stock_date>:snap AND location_id=:loc) y GROUP BY 1) x;
\echo '--- A5 whole chain'
SELECT count(*), sum(q) FROM (SELECT location_id, variant_id, sum(q) q FROM (SELECT location_id, variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date=:snap UNION ALL SELECT location_id, variant_id, qty FROM stock_movement WHERE stock_date>:snap) y GROUP BY 1,2) x;
SELECT count(*), sum(q) FROM (SELECT location_id, variant_id, sum(q) q FROM (SELECT location_id, variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date=:snap UNION ALL SELECT location_id, variant_id, qty FROM stock_movement WHERE stock_date>:snap) y GROUP BY 1,2) x;
SELECT count(*), sum(q) FROM (SELECT location_id, variant_id, sum(q) q FROM (SELECT location_id, variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date=:snap UNION ALL SELECT location_id, variant_id, qty FROM stock_movement WHERE stock_date>:snap) y GROUP BY 1,2) x;
