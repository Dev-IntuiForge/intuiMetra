-- =============================================================================
-- Date ranges by name (M59, design note §5.12), for dashboards and Explore. Included by
-- spike_setup.sql; re-runnable, and can be run by itself on a database that has been set up.
--
--   WHERE business_date BETWEEN report.period_start(@DateRange, @X, @Y, @CustomStartDate, @CustomEndDate)
--                           AND report.period_end  (@DateRange, @X, @Y, @CustomStartDate, @CustomEndDate)
--
-- The names are FlexQuery 360's (any case), plus "To Date" for the current week, month, quarter
-- and year. Full calendar days; both ends are included. "Last Year" day and week ranges go back 364
-- days, so they keep the same weekdays; month, quarter and year ranges go back one calendar year.
-- 'Undefined Date Range' is the only way to ask for everything: an unknown name, X below 1 or a
-- custom range without both dates is an error, never "no filter", which would load or send the
-- whole history. Custom dates are timestamps because that is what DevExpress sends; the time is
-- ignored. One signature only: PostgreSQL has to find it from untyped nulls. p_today is for tests.
-- =============================================================================

CREATE OR REPLACE FUNCTION report.period_bounds(
    p_range        text,
    p_x            int       DEFAULT 1,
    p_y            int       DEFAULT 1,
    p_custom_start timestamp DEFAULT NULL,
    p_custom_end   timestamp DEFAULT NULL,
    p_week_start   text      DEFAULT 'MONDAY',
    p_today        date      DEFAULT NULL,
    OUT start_date date,
    OUT end_date   date)
LANGUAGE plpgsql STABLE PARALLEL SAFE AS $$
DECLARE
    t     date := COALESCE(p_today, current_date);
    x     int  := COALESCE(p_x, 0);
    y     int  := COALESCE(p_y, 0);
    tok   text := upper(btrim(regexp_replace(COALESCE(p_range, ''), '\s+', ' ', 'g')));
    wk    date;
    mo    date := date_trunc('month',   t::timestamp)::date;
    qt    date := date_trunc('quarter', t::timestamp)::date;
    yr    date := date_trunc('year',    t::timestamp)::date;
    ly_t  date := (t  - interval '1 year')::date;
    ly_mo date := (mo - interval '1 year')::date;
    ly_qt date := (qt - interval '1 year')::date;
BEGIN
    wk := CASE WHEN upper(COALESCE(p_week_start, 'MONDAY')) IN ('SUNDAY','SUN')
               THEN t - extract(dow FROM t)::int
               ELSE date_trunc('week', t::timestamp)::date END;
    IF tok LIKE 'X %' AND (p_x IS NULL OR p_y IS NULL OR x < 1 OR y < 0) THEN
        RAISE EXCEPTION 'X must be 1 or more, and Y 0 or more, for "%"', p_range USING ERRCODE = '22023';
    END IF;
    IF tok = 'CUSTOM DATE RANGE' AND (p_custom_start IS NULL OR p_custom_end IS NULL) THEN
        RAISE EXCEPTION 'A custom date range needs a start and an end date' USING ERRCODE = '22023';
    END IF;
    IF tok = 'CUSTOM DATE RANGE' AND p_custom_end::date < p_custom_start::date THEN
        RAISE EXCEPTION 'The custom date range ends before it starts' USING ERRCODE = '22023';
    END IF;
    CASE tok
        WHEN 'TODAY'                              THEN start_date := t;          end_date := t;
        WHEN 'YESTERDAY'                          THEN start_date := t - 1;      end_date := t - 1;
        WHEN 'X DAYS STARTING Y DAYS AGO'         THEN start_date := t - y;      end_date := t - y + x - 1;
        WHEN 'THIS WEEK'                          THEN start_date := wk;         end_date := wk + 6;
        WHEN 'THIS WEEK TO DATE'                  THEN start_date := wk;         end_date := t;
        WHEN 'LAST WEEK'                          THEN start_date := wk - 7;     end_date := wk - 1;
        WHEN 'X WEEKS STARTING Y WEEKS AGO'       THEN start_date := wk - 7 * y; end_date := wk - 7 * y + 7 * x - 1;
        WHEN 'THIS MONTH'                         THEN start_date := mo;         end_date := (mo + interval '1 month')::date - 1;
        WHEN 'THIS MONTH TO DATE'                 THEN start_date := mo;         end_date := t;
        WHEN 'LAST MONTH'                         THEN start_date := (mo - interval '1 month')::date; end_date := mo - 1;
        WHEN 'X MONTHS STARTING Y MONTHS AGO'     THEN start_date := (mo - make_interval(months => y))::date;
                                                       end_date   := (mo + make_interval(months => x - y))::date - 1;
        WHEN 'THIS QUARTER'                       THEN start_date := qt;         end_date := (qt + interval '3 months')::date - 1;
        WHEN 'THIS QUARTER TO DATE'               THEN start_date := qt;         end_date := t;
        WHEN 'LAST QUARTER'                       THEN start_date := (qt - interval '3 months')::date; end_date := qt - 1;
        WHEN 'X QUARTERS STARTING Y QUARTERS AGO' THEN start_date := (qt - make_interval(months => 3 * y))::date;
                                                       end_date   := (qt + make_interval(months => 3 * (x - y)))::date - 1;
        WHEN 'THIS YEAR'                          THEN start_date := yr;         end_date := (yr + interval '1 year')::date - 1;
        WHEN 'THIS YEAR TO DATE'                  THEN start_date := yr;         end_date := t;
        WHEN 'LAST YEAR'                          THEN start_date := (yr - interval '1 year')::date; end_date := yr - 1;
        WHEN 'X YEARS STARTING Y YEARS AGO'       THEN start_date := (yr - make_interval(years => y))::date;
                                                       end_date   := (yr + make_interval(years => x - y))::date - 1;
        -- Same period last year
        WHEN 'TODAY LAST YEAR'                    THEN start_date := t - 364;    end_date := t - 364;
        WHEN 'YESTERDAY LAST YEAR'                THEN start_date := t - 365;    end_date := t - 365;
        WHEN 'THIS WEEK LAST YEAR'                THEN start_date := wk - 364;   end_date := wk - 358;
        WHEN 'THIS WEEK TO DATE LAST YEAR'        THEN start_date := wk - 364;   end_date := t - 364;
        WHEN 'LAST WEEK LAST YEAR'                THEN start_date := wk - 371;   end_date := wk - 365;
        WHEN 'THIS MONTH LAST YEAR'               THEN start_date := ly_mo;      end_date := (ly_mo + interval '1 month')::date - 1;
        WHEN 'THIS MONTH TO DATE LAST YEAR'       THEN start_date := ly_mo;      end_date := ly_t;
        WHEN 'LAST MONTH LAST YEAR'               THEN start_date := (ly_mo - interval '1 month')::date; end_date := ly_mo - 1;
        WHEN 'THIS QUARTER LAST YEAR'             THEN start_date := ly_qt;      end_date := (ly_qt + interval '3 months')::date - 1;
        WHEN 'THIS QUARTER TO DATE LAST YEAR'     THEN start_date := ly_qt;      end_date := ly_t;
        WHEN 'LAST QUARTER LAST YEAR'             THEN start_date := (ly_qt - interval '3 months')::date; end_date := ly_qt - 1;
        WHEN 'LAST YEAR TO DATE'                  THEN start_date := (yr - interval '1 year')::date; end_date := ly_t;
        WHEN 'CUSTOM DATE RANGE'                  THEN start_date := p_custom_start::date; end_date := p_custom_end::date;
        WHEN 'UNDEFINED DATE RANGE'               THEN start_date := DATE '1000-01-01'; end_date := DATE '9999-12-31';
        ELSE RAISE EXCEPTION 'Unknown date range "%"', p_range USING ERRCODE = '22023';
    END CASE;
END $$;

CREATE OR REPLACE FUNCTION report.period_start(p_range text, p_x int DEFAULT 1, p_y int DEFAULT 1,
    p_custom_start timestamp DEFAULT NULL, p_custom_end timestamp DEFAULT NULL,
    p_week_start text DEFAULT 'MONDAY', p_today date DEFAULT NULL)
RETURNS date LANGUAGE sql STABLE PARALLEL SAFE AS $$
    SELECT (report.period_bounds(p_range, p_x, p_y, p_custom_start, p_custom_end, p_week_start, p_today)).start_date
$$;
COMMENT ON FUNCTION report.period_start(text, int, int, timestamp, timestamp, text, date) IS 'First day of a named date range, such as This Week To Date.';

CREATE OR REPLACE FUNCTION report.period_end(p_range text, p_x int DEFAULT 1, p_y int DEFAULT 1,
    p_custom_start timestamp DEFAULT NULL, p_custom_end timestamp DEFAULT NULL,
    p_week_start text DEFAULT 'MONDAY', p_today date DEFAULT NULL)
RETURNS date LANGUAGE sql STABLE PARALLEL SAFE AS $$
    SELECT (report.period_bounds(p_range, p_x, p_y, p_custom_start, p_custom_end, p_week_start, p_today)).end_date
$$;
COMMENT ON FUNCTION report.period_end(text, int, int, timestamp, timestamp, text, date) IS 'Last day of a named date range, such as This Week To Date.';

-- The reporting logins run these. (The first version was in metra, which they can't reach.)
GRANT EXECUTE ON FUNCTION report.period_bounds(text, int, int, timestamp, timestamp, text, date),
                          report.period_start(text, int, int, timestamp, timestamp, text, date),
                          report.period_end(text, int, int, timestamp, timestamp, text, date)
    TO intuimetra_reader, intuimetra_author;
DROP FUNCTION IF EXISTS metra.period_start(text, int, int, text, date, date, date);
DROP FUNCTION IF EXISTS metra.period_end(text, int, int, text, date, date, date);
DROP FUNCTION IF EXISTS metra.period_bounds(text, int, int, text, date, date, date);
