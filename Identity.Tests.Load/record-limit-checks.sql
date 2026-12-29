INSERT INTO limit_checks (
    app, run_id, run_attempt, run_url,
    limit_name, requests_per_minute, sent, answered, refused, passed, started_at, finished_at)
SELECT
    :'app', :'run_id'::bigint, :'run_attempt'::integer, :'run_url',
    limit_name, requests_per_minute, sent, answered, refused, passed, started_at, finished_at
FROM jsonb_to_recordset(:'rows'::jsonb) AS checked (
    limit_name text, requests_per_minute integer, sent integer, answered integer, refused integer,
    passed boolean, started_at timestamptz, finished_at timestamptz);
