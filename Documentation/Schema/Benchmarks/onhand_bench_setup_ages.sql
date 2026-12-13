-- On-hand benchmark: synthetic stock audit (R8.1 item 6). Scratch DB onhand_bench.
\timing on
SET client_min_messages = warning;

CREATE TABLE stock_movement (
    id            bigserial,
    stock_date    date          NOT NULL,
    location_id   varchar(26)   COLLATE "C" NOT NULL,
    variant_id    varchar(26)   COLLATE "C" NOT NULL,
    movement_type smallint      NOT NULL,
    qty           numeric(18,4) NOT NULL,
    filler        char(400)     -- stands in for the wide audit row (~100 columns)
) PARTITION BY RANGE (stock_date);

DO $$
DECLARE d date := date '2023-12-01';
BEGIN
  WHILE d < date '2027-01-01' LOOP
    EXECUTE format('CREATE TABLE stock_movement_%s PARTITION OF stock_movement FOR VALUES FROM (%L) TO (%L)',
                   to_char(d,'YYYYMM'), d, (d + interval '1 month')::date);
    d := (d + interval '1 month')::date;
  END LOOP;
END $$;

-- 36 months 2023-12-14 .. 2026-12-13, ~18k movements/day, 30 stores x 30k variants, skewed to popular items.
INSERT INTO stock_movement (stock_date, location_id, variant_id, movement_type, qty, filler)
SELECT day,
       'L' || lpad((1 + floor(random()*30))::int::text, 25, '0'),
       'V' || lpad((1 + floor(30000 * power(random(), 2)))::int::text, 25, '0'),
       mt,
       CASE mt WHEN 1 THEN -1 WHEN 2 THEN 12 ELSE (floor(random()*5) - 2) END,
       'x'
FROM generate_series(date '2023-12-14', date '2026-12-13', interval '1 day') AS g(day),
     LATERAL (SELECT CASE WHEN r < 0.90 THEN 1 WHEN r < 0.98 THEN 2 ELSE 3 END AS mt
              FROM (SELECT random() AS r, n FROM generate_series(1, 18000) n) s) m;

CREATE INDEX ix_sm_variant_loc_date ON stock_movement (variant_id, location_id, stock_date) INCLUDE (qty);
CREATE INDEX ix_sm_loc_date         ON stock_movement (location_id, stock_date) INCLUDE (variant_id, qty);
ANALYZE stock_movement;

-- Daily snapshot: audit on hand per day x location x variant (rows where on hand <> 0 or activity).
CREATE TABLE stock_snapshot_daily (
    snapshot_date     date          NOT NULL,
    location_id       varchar(26)   COLLATE "C" NOT NULL,
    variant_id        varchar(26)   COLLATE "C" NOT NULL,
    audit_on_hand_qty numeric(18,4) NOT NULL,
    PRIMARY KEY (snapshot_date, location_id, variant_id)
) PARTITION BY RANGE (snapshot_date);
CREATE TABLE stock_snapshot_daily_2026q PARTITION OF stock_snapshot_daily FOR VALUES FROM ('2026-09-01') TO ('2027-01-01');

-- Snapshots of different ages relative to "now" = 2026-12-13 (each seeded from the full audit).
INSERT INTO stock_snapshot_daily SELECT d, location_id, variant_id, sum(qty)
FROM (VALUES (date '2026-12-12'), (date '2026-12-06'), (date '2026-11-13'), (date '2026-09-14')) v(d)
JOIN stock_movement m ON m.stock_date <= v.d
GROUP BY d, location_id, variant_id;
ANALYZE stock_snapshot_daily;
