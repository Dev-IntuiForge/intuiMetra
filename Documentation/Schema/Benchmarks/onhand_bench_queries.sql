-- On-hand benchmark queries. "Now" = 2026-12-13; latest snapshot = 2026-12-12.
\timing on
\set hot  '\'V0000000000000000000000001\''
\set mid  '\'V0000000000000000000015000\''
\set loc  '\'L0000000000000000000000007\''

\echo '=== Daily job: build 2026-12-12 snapshot from 2026-12-11 snapshot + that day''s movements'
INSERT INTO stock_snapshot_daily
SELECT date '2026-12-12', location_id, variant_id, sum(q) FROM (
    SELECT location_id, variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date = '2026-12-11'
    UNION ALL
    SELECT location_id, variant_id, qty FROM stock_movement WHERE stock_date = '2026-12-12') x
GROUP BY location_id, variant_id;
ANALYZE stock_snapshot_daily;

SELECT count(*) AS movements, pg_size_pretty(pg_total_relation_size('stock_movement')) FROM stock_movement;
SELECT count(*) AS snapshot_rows_per_day FROM stock_snapshot_daily WHERE snapshot_date = '2026-12-12';
SELECT count(*) AS hot_item_rows_one_store FROM stock_movement WHERE variant_id = :hot AND location_id = :loc;
SELECT count(*) AS mid_item_rows_one_store FROM stock_movement WHERE variant_id = :mid AND location_id = :loc;

\echo '=== Correctness: full history vs snapshot + today, every location x variant (expect 0 mismatches)'
SELECT count(*) AS mismatches FROM (
  SELECT location_id, variant_id, sum(qty) q FROM stock_movement GROUP BY 1,2) f
FULL JOIN (
  SELECT location_id, variant_id, sum(q) q FROM (
    SELECT location_id, variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date = '2026-12-12'
    UNION ALL SELECT location_id, variant_id, qty FROM stock_movement WHERE stock_date > '2026-12-12') x GROUP BY 1,2) s
USING (location_id, variant_id)
WHERE f.q IS DISTINCT FROM s.q;

\echo '########## FULL HISTORY (sum of all movements) — each run 3x'
\echo '--- F1a hot item, one store'
SELECT sum(qty) FROM stock_movement WHERE variant_id = :hot AND location_id = :loc;
SELECT sum(qty) FROM stock_movement WHERE variant_id = :hot AND location_id = :loc;
SELECT sum(qty) FROM stock_movement WHERE variant_id = :hot AND location_id = :loc;
\echo '--- F1b mid item, one store'
SELECT sum(qty) FROM stock_movement WHERE variant_id = :mid AND location_id = :loc;
SELECT sum(qty) FROM stock_movement WHERE variant_id = :mid AND location_id = :loc;
SELECT sum(qty) FROM stock_movement WHERE variant_id = :mid AND location_id = :loc;
\echo '--- F2 hot item, all stores'
SELECT count(*), sum(q) FROM (SELECT location_id, sum(qty) q FROM stock_movement WHERE variant_id = :hot GROUP BY 1) x;
SELECT count(*), sum(q) FROM (SELECT location_id, sum(qty) q FROM stock_movement WHERE variant_id = :hot GROUP BY 1) x;
SELECT count(*), sum(q) FROM (SELECT location_id, sum(qty) q FROM stock_movement WHERE variant_id = :hot GROUP BY 1) x;
\echo '--- F3 50-item grid, one store (items 1..50 = the busiest)'
SELECT count(*), sum(q) FROM (SELECT variant_id, sum(qty) q FROM stock_movement WHERE location_id = :loc AND variant_id IN (SELECT 'V'||lpad(n::text,25,'0') FROM generate_series(1,50) n) GROUP BY 1) x;
SELECT count(*), sum(q) FROM (SELECT variant_id, sum(qty) q FROM stock_movement WHERE location_id = :loc AND variant_id IN (SELECT 'V'||lpad(n::text,25,'0') FROM generate_series(1,50) n) GROUP BY 1) x;
SELECT count(*), sum(q) FROM (SELECT variant_id, sum(qty) q FROM stock_movement WHERE location_id = :loc AND variant_id IN (SELECT 'V'||lpad(n::text,25,'0') FROM generate_series(1,50) n) GROUP BY 1) x;
\echo '--- F4 whole store (all variants)'
SELECT count(*), sum(q) FROM (SELECT variant_id, sum(qty) q FROM stock_movement WHERE location_id = :loc GROUP BY 1) x;
SELECT count(*), sum(q) FROM (SELECT variant_id, sum(qty) q FROM stock_movement WHERE location_id = :loc GROUP BY 1) x;
SELECT count(*), sum(q) FROM (SELECT variant_id, sum(qty) q FROM stock_movement WHERE location_id = :loc GROUP BY 1) x;
\echo '--- F5 whole chain (every store x variant)'
SELECT count(*), sum(q) FROM (SELECT location_id, variant_id, sum(qty) q FROM stock_movement GROUP BY 1,2) x;
SELECT count(*), sum(q) FROM (SELECT location_id, variant_id, sum(qty) q FROM stock_movement GROUP BY 1,2) x;

\echo '########## SNAPSHOT (2026-12-12) + TODAY''S MOVEMENTS — each run 3x'
\echo '--- S1a hot item, one store'
SELECT sum(q) FROM (SELECT audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date='2026-12-12' AND location_id=:loc AND variant_id=:hot UNION ALL SELECT qty FROM stock_movement WHERE stock_date>'2026-12-12' AND location_id=:loc AND variant_id=:hot) x;
SELECT sum(q) FROM (SELECT audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date='2026-12-12' AND location_id=:loc AND variant_id=:hot UNION ALL SELECT qty FROM stock_movement WHERE stock_date>'2026-12-12' AND location_id=:loc AND variant_id=:hot) x;
SELECT sum(q) FROM (SELECT audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date='2026-12-12' AND location_id=:loc AND variant_id=:hot UNION ALL SELECT qty FROM stock_movement WHERE stock_date>'2026-12-12' AND location_id=:loc AND variant_id=:hot) x;
\echo '--- S1b mid item, one store'
SELECT sum(q) FROM (SELECT audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date='2026-12-12' AND location_id=:loc AND variant_id=:mid UNION ALL SELECT qty FROM stock_movement WHERE stock_date>'2026-12-12' AND location_id=:loc AND variant_id=:mid) x;
SELECT sum(q) FROM (SELECT audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date='2026-12-12' AND location_id=:loc AND variant_id=:mid UNION ALL SELECT qty FROM stock_movement WHERE stock_date>'2026-12-12' AND location_id=:loc AND variant_id=:mid) x;
SELECT sum(q) FROM (SELECT audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date='2026-12-12' AND location_id=:loc AND variant_id=:mid UNION ALL SELECT qty FROM stock_movement WHERE stock_date>'2026-12-12' AND location_id=:loc AND variant_id=:mid) x;
\echo '--- S2 hot item, all stores'
SELECT count(*), sum(q) FROM (SELECT location_id, sum(q) q FROM (SELECT location_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date='2026-12-12' AND variant_id=:hot UNION ALL SELECT location_id, qty FROM stock_movement WHERE stock_date>'2026-12-12' AND variant_id=:hot) y GROUP BY 1) x;
SELECT count(*), sum(q) FROM (SELECT location_id, sum(q) q FROM (SELECT location_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date='2026-12-12' AND variant_id=:hot UNION ALL SELECT location_id, qty FROM stock_movement WHERE stock_date>'2026-12-12' AND variant_id=:hot) y GROUP BY 1) x;
SELECT count(*), sum(q) FROM (SELECT location_id, sum(q) q FROM (SELECT location_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date='2026-12-12' AND variant_id=:hot UNION ALL SELECT location_id, qty FROM stock_movement WHERE stock_date>'2026-12-12' AND variant_id=:hot) y GROUP BY 1) x;
\echo '--- S3 50-item grid, one store'
SELECT count(*), sum(q) FROM (SELECT variant_id, sum(q) q FROM (SELECT variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date='2026-12-12' AND location_id=:loc AND variant_id IN (SELECT 'V'||lpad(n::text,25,'0') FROM generate_series(1,50) n) UNION ALL SELECT variant_id, qty FROM stock_movement WHERE stock_date>'2026-12-12' AND location_id=:loc AND variant_id IN (SELECT 'V'||lpad(n::text,25,'0') FROM generate_series(1,50) n)) y GROUP BY 1) x;
SELECT count(*), sum(q) FROM (SELECT variant_id, sum(q) q FROM (SELECT variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date='2026-12-12' AND location_id=:loc AND variant_id IN (SELECT 'V'||lpad(n::text,25,'0') FROM generate_series(1,50) n) UNION ALL SELECT variant_id, qty FROM stock_movement WHERE stock_date>'2026-12-12' AND location_id=:loc AND variant_id IN (SELECT 'V'||lpad(n::text,25,'0') FROM generate_series(1,50) n)) y GROUP BY 1) x;
SELECT count(*), sum(q) FROM (SELECT variant_id, sum(q) q FROM (SELECT variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date='2026-12-12' AND location_id=:loc AND variant_id IN (SELECT 'V'||lpad(n::text,25,'0') FROM generate_series(1,50) n) UNION ALL SELECT variant_id, qty FROM stock_movement WHERE stock_date>'2026-12-12' AND location_id=:loc AND variant_id IN (SELECT 'V'||lpad(n::text,25,'0') FROM generate_series(1,50) n)) y GROUP BY 1) x;
\echo '--- S4 whole store'
SELECT count(*), sum(q) FROM (SELECT variant_id, sum(q) q FROM (SELECT variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date='2026-12-12' AND location_id=:loc UNION ALL SELECT variant_id, qty FROM stock_movement WHERE stock_date>'2026-12-12' AND location_id=:loc) y GROUP BY 1) x;
SELECT count(*), sum(q) FROM (SELECT variant_id, sum(q) q FROM (SELECT variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date='2026-12-12' AND location_id=:loc UNION ALL SELECT variant_id, qty FROM stock_movement WHERE stock_date>'2026-12-12' AND location_id=:loc) y GROUP BY 1) x;
SELECT count(*), sum(q) FROM (SELECT variant_id, sum(q) q FROM (SELECT variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date='2026-12-12' AND location_id=:loc UNION ALL SELECT variant_id, qty FROM stock_movement WHERE stock_date>'2026-12-12' AND location_id=:loc) y GROUP BY 1) x;
\echo '--- S5 whole chain'
SELECT count(*), sum(q) FROM (SELECT location_id, variant_id, sum(q) q FROM (SELECT location_id, variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date='2026-12-12' UNION ALL SELECT location_id, variant_id, qty FROM stock_movement WHERE stock_date>'2026-12-12') y GROUP BY 1,2) x;
SELECT count(*), sum(q) FROM (SELECT location_id, variant_id, sum(q) q FROM (SELECT location_id, variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date='2026-12-12' UNION ALL SELECT location_id, variant_id, qty FROM stock_movement WHERE stock_date>'2026-12-12') y GROUP BY 1,2) x;
SELECT count(*), sum(q) FROM (SELECT location_id, variant_id, sum(q) q FROM (SELECT location_id, variant_id, audit_on_hand_qty q FROM stock_snapshot_daily WHERE snapshot_date='2026-12-12' UNION ALL SELECT location_id, variant_id, qty FROM stock_movement WHERE stock_date>'2026-12-12') y GROUP BY 1,2) x;
