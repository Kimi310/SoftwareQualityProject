-- LOCAL DEMO DATA ONLY. Never run against a shared or production database.
--
-- Fills the local database with demo users and findings covering every case on the findings list and
-- detail page: each severity and status, assigned and unassigned, overdue, due later, no due date,
-- closed findings whose due date has passed (which must NOT show as overdue), and evidence attachments.
--
-- Run it (again) at any time; it first removes the demo rows it created before:
--   Get-Content database/seed-demo.sql | docker compose exec -T database sh -c 'psql -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"'
--
-- Demo users have the issuer 'demo-seed', so nobody can sign in as them. Users who sign in through
-- Keycloak (test-analyst, test-developer, test-pm, test-auditor) are added on their first sign-in.

BEGIN;

-- The audit trail is append-only. Only the table owner, in a transaction that sets this, may remove the old demo
-- events; the chain is rebuilt at the end. The API's own database account can never do this.
SET LOCAL vms.audit_maintenance = 'on';

-- Remove earlier demo data. Demo findings are the ones reported by demo users.
DELETE FROM finding_audit_events WHERE finding_id IN (
    SELECT f.id FROM findings f JOIN users u ON u.id = f.reported_by_user_id WHERE u.oidc_issuer = 'demo-seed');
DELETE FROM finding_links WHERE finding_id IN (
    SELECT f.id FROM findings f JOIN users u ON u.id = f.reported_by_user_id WHERE u.oidc_issuer = 'demo-seed')
    OR related_finding_id IN (
    SELECT f.id FROM findings f JOIN users u ON u.id = f.reported_by_user_id WHERE u.oidc_issuer = 'demo-seed');
DELETE FROM finding_attachments WHERE finding_id IN (
    SELECT f.id FROM findings f JOIN users u ON u.id = f.reported_by_user_id WHERE u.oidc_issuer = 'demo-seed');
DELETE FROM findings WHERE reported_by_user_id IN (SELECT id FROM users WHERE oidc_issuer = 'demo-seed');
-- Real findings may have been assigned to demo users while trying things out.
UPDATE findings SET assigned_to_user_id = NULL
    WHERE assigned_to_user_id IN (SELECT id FROM users WHERE oidc_issuer = 'demo-seed');
-- Demo users can't sign in, so any event they are the actor of is demo data too.
DELETE FROM finding_audit_events
    WHERE actor_user_id IN (SELECT id FROM users WHERE oidc_issuer = 'demo-seed');
DELETE FROM users WHERE oidc_issuer = 'demo-seed';

INSERT INTO users (oidc_issuer, oidc_subject, display_name, role, is_active) VALUES
    ('demo-seed', 'demo-analyst',   'Alex Analyst (demo)',           'analyst',   TRUE),
    ('demo-seed', 'demo-developer', 'Dana Developer (demo)',         'developer', TRUE),
    ('demo-seed', 'demo-pm',        'Priya Manager (demo)',          'pm',        TRUE),
    -- These two must NOT appear in the assignee list.
    ('demo-seed', 'demo-auditor',   'Avery Auditor (demo)',          'auditor',   TRUE),
    ('demo-seed', 'demo-inactive',  'Ian Inactive Developer (demo)', 'developer', FALSE);

CREATE TEMP TABLE demo_findings (
    title TEXT, description TEXT, asset TEXT, severity TEXT, status TEXT, source TEXT,
    discovered_days_ago INT, assignee TEXT, due_in_days INT
) ON COMMIT DROP;

-- due_in_days: negative = in the past, NULL = no due date. assignee: a demo oidc_subject or NULL.
INSERT INTO demo_findings VALUES
    ('SQL injection in login form',
     E'The username field is concatenated into a SQL query.\n\nSteps to reproduce:\n1. Open /login\n2. Enter '' OR 1=1 -- as the username',
     'Customer portal', 'critical', 'in progress', 'internal', 20, 'demo-developer', -5),
    ('Stored XSS in comment preview',
     'Comment previews render unescaped HTML, so a script tag runs for every reader.',
     'Community forum', 'high', 'triaged', 'external', 12, 'demo-analyst', -1),
    ('Outdated TLS configuration',
     'The load balancer still accepts TLS 1.0 and 1.1.',
     'Public load balancer', 'medium', 'new', 'internal', 3, 'demo-pm', 1),
    ('Verbose error pages leak stack traces',
     'Unhandled exceptions return the full stack trace and framework version.',
     'Internal API', 'low', 'new', 'internal', 2, 'demo-developer', 30),
    ('Missing rate limit on password reset',
     'The reset endpoint can be called without limit, allowing email flooding.',
     'Identity service', 'high', 'new', 'external', 1, NULL, NULL),
    ('Default admin credentials on staging Grafana',
     'Grafana on staging still uses the default admin password.',
     'Staging monitoring', 'critical', 'triaged', 'internal', 4, NULL, 7),
    ('Directory listing enabled on static bucket',
     'The static assets bucket lists all objects, including old build artifacts.',
     'CDN bucket', 'medium', 'remediated', 'internal', 40, 'demo-developer', -10),
    ('Old jQuery with known CVEs on marketing site',
     'Accepted for now: the marketing site is being replaced next quarter.',
     'Marketing site', 'low', 'accepted risk', 'internal', 60, 'demo-pm', -20),
    ('Session cookie missing Secure flag',
     'The legacy session cookie is sent over plain HTTP on the old subdomain.',
     'Legacy subdomain', 'medium', 'in progress', 'external', 9, 'demo-analyst', 14),
    ('Assigned to a user who was later deactivated',
     'Shows how the detail page handles an owner who can no longer be assigned.',
     'Billing service', 'high', 'triaged', 'internal', 8, 'demo-inactive', 5);

INSERT INTO assets (name)
SELECT DISTINCT asset FROM demo_findings
WHERE NOT EXISTS (SELECT 1 FROM assets a WHERE a.name = demo_findings.asset);

INSERT INTO findings (title, description, asset_id, severity, discovery_date, status, source,
                      reported_by_user_id, assigned_to_user_id, due_at, created_at, updated_at)
SELECT d.title, d.description,
       (SELECT min(a.id) FROM assets a WHERE a.name = d.asset),
       d.severity,
       (now() AT TIME ZONE 'UTC')::date - d.discovered_days_ago,
       d.status, d.source,
       (SELECT id FROM users WHERE oidc_issuer = 'demo-seed' AND oidc_subject = 'demo-analyst'),
       (SELECT id FROM users WHERE oidc_issuer = 'demo-seed' AND oidc_subject = d.assignee),
       CASE WHEN d.due_in_days IS NULL THEN NULL ELSE now() + make_interval(days => d.due_in_days) END,
       now() - make_interval(days => d.discovered_days_ago),
       now()
FROM demo_findings d
ORDER BY d.discovered_days_ago DESC;

-- Two pieces of evidence on the SQL injection finding: a scan excerpt and a 1x1 PNG "screenshot".
-- Size and SHA-256 are computed from the bytes, the same way the API stores them.
INSERT INTO finding_attachments (finding_id, file_name, content_type, content, size_bytes, sha256,
                                 uploaded_by_user_id, created_at)
SELECT f.id, e.file_name, e.content_type, e.content, octet_length(e.content), encode(sha256(e.content), 'hex'),
       (SELECT id FROM users WHERE oidc_issuer = 'demo-seed' AND oidc_subject = 'demo-analyst'),
       now() - make_interval(days => e.days_ago)
FROM findings f
JOIN users r ON r.id = f.reported_by_user_id AND r.oidc_issuer = 'demo-seed'
CROSS JOIN (VALUES
    ('sqlmap-login.txt', 'text/plain; charset=utf-8',
     convert_to('sqlmap identified the following injection point(s):' || chr(10)
                || 'Parameter: username (POST)' || chr(10)
                || '    Type: boolean-based blind' || chr(10)
                || '    Payload: username=admin'' AND 1=1-- -&password=x' || chr(10), 'UTF8'), 2),
    ('login-error.png', 'image/png',
     decode('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=', 'base64'), 1)
) AS e(file_name, content_type, content, days_ago)
WHERE f.title = 'SQL injection in login form';

-- Audit events for the demo data: who created each finding, and who assigned the assigned ones.
INSERT INTO finding_audit_events (finding_id, actor_type, actor_user_id, actor_name, actor_role, action, details,
                                  occurred_at)
SELECT f.id, 'user', r.id, r.display_name, r.role, 'finding_created',
       jsonb_build_object('finding', jsonb_build_object('title', f.title, 'severity', f.severity, 'asset', a.name)),
       f.created_at
FROM findings f
JOIN users r ON r.id = f.reported_by_user_id AND r.oidc_issuer = 'demo-seed'
JOIN assets a ON a.id = f.asset_id
ORDER BY f.created_at;

INSERT INTO finding_audit_events (finding_id, actor_type, actor_user_id, actor_name, actor_role, action, details,
                                  occurred_at)
SELECT f.id, 'user', pm.id, pm.display_name, pm.role, 'assignee_changed',
       jsonb_build_object('changes', jsonb_build_array(jsonb_build_object(
           'field', 'assignedToUserId', 'to', f.assigned_to_user_id::text))),
       f.created_at + interval '2 hours'
FROM findings f
JOIN users r ON r.id = f.reported_by_user_id AND r.oidc_issuer = 'demo-seed'
JOIN users pm ON pm.oidc_issuer = 'demo-seed' AND pm.oidc_subject = 'demo-pm'
WHERE f.assigned_to_user_id IS NOT NULL
ORDER BY f.created_at;

-- Demo findings past 'new' got there through a status change: by their assignee if they own it, otherwise by the
-- demo PM (the only role that may accept a risk). Closing needs a reason (StatusChangeRules).
INSERT INTO finding_audit_events (finding_id, actor_type, actor_user_id, actor_name, actor_role, action, details,
                                  occurred_at)
SELECT f.id, 'user',
       CASE WHEN pm_acts THEN pm.id ELSE owner.id END,
       CASE WHEN pm_acts THEN pm.display_name ELSE owner.display_name END,
       CASE WHEN pm_acts THEN pm.role ELSE owner.role END,
       'status_changed',
       jsonb_build_object('changes', jsonb_build_array(jsonb_build_object(
           'field', 'status', 'from', 'new', 'to', f.status)))
       || CASE WHEN f.status IN ('remediated', 'accepted risk')
               THEN jsonb_build_object('reason', 'Demo: ' || CASE f.status
                   WHEN 'remediated' THEN 'fix deployed and verified.'
                   ELSE 'compensating control in place until the system is retired.' END)
               ELSE '{}'::jsonb END,
       f.created_at + interval '1 day'
FROM findings f
JOIN users r ON r.id = f.reported_by_user_id AND r.oidc_issuer = 'demo-seed'
JOIN users pm ON pm.oidc_issuer = 'demo-seed' AND pm.oidc_subject = 'demo-pm'
LEFT JOIN users owner ON owner.id = f.assigned_to_user_id
CROSS JOIN LATERAL (SELECT f.status = 'accepted risk' OR owner.id IS NULL AS pm_acts) who
WHERE f.status <> 'new'
ORDER BY f.created_at;

-- Removing the old demo events above left gaps in the hash chain; re-chain everything (owner-only function).
SELECT finding_audit_events_rebuild_chain() AS audit_events_chained;

COMMIT;

SELECT f.id, f.title, f.severity, f.status, u.display_name AS assignee, f.due_at::date AS due
FROM findings f
JOIN users r ON r.id = f.reported_by_user_id AND r.oidc_issuer = 'demo-seed'
LEFT JOIN users u ON u.id = f.assigned_to_user_id
ORDER BY f.id;
