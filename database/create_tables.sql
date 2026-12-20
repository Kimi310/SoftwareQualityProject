-- LEGACY / REFERENCE ONLY.
-- The schema is now managed by EF Core migrations (backend/Database/Migrations).
-- This file is no longer executed by Docker.

CREATE TABLE users (
    id SERIAL PRIMARY KEY,
    oidc_issuer TEXT NOT NULL,
    oidc_subject TEXT NOT NULL,
    display_name TEXT NOT NULL,
    role TEXT NOT NULL,
    is_active BOOLEAN DEFAULT TRUE,
    UNIQUE (oidc_issuer, oidc_subject)
);

CREATE TABLE assets (
    id SERIAL PRIMARY KEY,
    name TEXT NOT NULL,
    component TEXT,
    description TEXT
);

CREATE TABLE findings (
    id SERIAL PRIMARY KEY,
    title TEXT NOT NULL,
    description TEXT NOT NULL,
    asset_id INTEGER NOT NULL REFERENCES assets (id),
    severity TEXT NOT NULL,
    discovery_date DATE NOT NULL,
    status TEXT NOT NULL DEFAULT 'new',
    source TEXT NOT NULL,
    reported_by_user_id INTEGER REFERENCES users (id),
    reporter_email TEXT,
    assigned_to_user_id INTEGER REFERENCES users (id),
    due_at TIMESTAMPTZ,
    created_at TIMESTAMPTZ DEFAULT CURRENT_TIMESTAMP,
    updated_at TIMESTAMPTZ DEFAULT CURRENT_TIMESTAMP
);

CREATE TABLE finding_attachments (
    id SERIAL PRIMARY KEY,
    finding_id INTEGER NOT NULL REFERENCES findings (id),
    file_name TEXT NOT NULL,
    content_type TEXT NOT NULL,
    content BYTEA NOT NULL,
    size_bytes BIGINT NOT NULL CONSTRAINT finding_attachments_size_check CHECK (size_bytes = octet_length(content)),
    sha256 CHAR(64) NOT NULL CONSTRAINT finding_attachments_sha256_check CHECK (sha256 ~ '^[0-9a-f]{64}$'),
    uploaded_by_user_id INTEGER REFERENCES users (id),
    created_at TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP
);

CREATE INDEX ix_finding_attachments_finding_created ON finding_attachments (finding_id, created_at);

CREATE TABLE finding_links (
    id SERIAL PRIMARY KEY,
    finding_id INTEGER NOT NULL REFERENCES findings (id),
    related_finding_id INTEGER NOT NULL REFERENCES findings (id),
    relationship TEXT NOT NULL,
    created_by_user_id INTEGER REFERENCES users (id),
    created_at TIMESTAMPTZ DEFAULT CURRENT_TIMESTAMP
);

-- Append-only and hash-chained: the triggers, functions and the vms_app role are created by the EF migrations
-- StructuredAuditTrail and FindingChangeSafetyNet (backend/Database/Migrations), which are the source of truth.
CREATE TABLE finding_audit_events (
    id SERIAL PRIMARY KEY,
    finding_id INTEGER NOT NULL REFERENCES findings (id),
    actor_type TEXT NOT NULL CONSTRAINT finding_audit_events_actor_type_check
        CHECK (actor_type IN ('user', 'public_reporter', 'system')),
    actor_user_id INTEGER REFERENCES users (id),
    actor_name TEXT,
    actor_role TEXT,
    action TEXT NOT NULL CONSTRAINT finding_audit_events_action_check CHECK (action IN ('finding_created',
        'finding_reported', 'assignee_changed', 'due_date_changed', 'attachment_added', 'status_changed',
        'details_edited', 'changed_outside_app')),
    details JSONB,
    occurred_at TIMESTAMPTZ NOT NULL DEFAULT CURRENT_TIMESTAMP,
    trace_id TEXT,
    chain_seq BIGINT NOT NULL DEFAULT 0,
    prev_hash CHAR(64),
    row_hash CHAR(64) NOT NULL DEFAULT '',
    CONSTRAINT finding_audit_events_actor_check CHECK ((actor_type = 'user') = (actor_user_id IS NOT NULL))
);

CREATE INDEX ix_finding_audit_events_finding_occurred ON finding_audit_events (finding_id, occurred_at);
CREATE INDEX ix_finding_audit_events_occurred ON finding_audit_events (occurred_at);
CREATE UNIQUE INDEX ux_finding_audit_events_chain_seq ON finding_audit_events (chain_seq);
