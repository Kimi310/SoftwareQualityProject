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

CREATE TABLE finding_audit_events (
    id SERIAL PRIMARY KEY,
    finding_id INTEGER NOT NULL REFERENCES findings (id),
    actor_user_id INTEGER REFERENCES users (id),
    action TEXT NOT NULL,
    details TEXT,
    occurred_at TIMESTAMPTZ DEFAULT CURRENT_TIMESTAMP
);
