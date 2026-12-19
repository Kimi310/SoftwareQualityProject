using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Database.Migrations
{
    /// <summary>
    /// Turns finding_audit_events into an append-only, hash-chained audit trail and gives the API its own
    /// least-privilege role. Written as SQL because EF has no API for triggers, functions or grants.
    /// The hash format must stay identical to Service.Audit.AuditChain.Hash.
    /// </summary>
    public partial class StructuredAuditTrail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                -- 1. New columns, nullable while existing rows are filled in.
                ALTER TABLE finding_audit_events
                    ADD COLUMN actor_type text,
                    ADD COLUMN actor_name text,
                    ADD COLUMN actor_role text,
                    ADD COLUMN trace_id text,
                    ADD COLUMN chain_seq bigint,
                    ADD COLUMN prev_hash character(64),
                    ADD COLUMN row_hash character(64);

                -- 2. Existing rows: actor snapshot from the users table as it is now (the best that can be known), and a time.
                UPDATE finding_audit_events e
                SET actor_type = CASE WHEN e.actor_user_id IS NULL THEN 'system' ELSE 'user' END,
                    actor_name = (SELECT u.display_name FROM users u WHERE u.id = e.actor_user_id),
                    actor_role = (SELECT u.role FROM users u WHERE u.id = e.actor_user_id),
                    occurred_at = COALESCE(e.occurred_at, CURRENT_TIMESTAMP);

                -- 3. Keep free-form notes as JSON strings. Down also leaves structured JSON in the text column.
                ALTER TABLE finding_audit_events ALTER COLUMN details TYPE jsonb USING
                    CASE WHEN pg_input_is_valid(details, 'jsonb') THEN details::jsonb ELSE to_jsonb(details) END;

                -- Only rewrite the exact legacy envelopes. Other payloads (including explicit nulls) are historical data.
                UPDATE finding_audit_events
                SET details = jsonb_strip_nulls(jsonb_build_object('changes', jsonb_build_array(jsonb_build_object(
                    'field', CASE action WHEN 'assignee_changed' THEN 'assignedToUserId' ELSE 'dueAt' END,
                    'from', details ->> 'oldValue',
                    'to', details ->> 'newValue'))))
                WHERE action IN ('assignee_changed', 'due_date_changed')
                  AND details = jsonb_build_object('oldValue', details -> 'oldValue', 'newValue', details -> 'newValue')
                  AND jsonb_typeof(details -> 'oldValue') IN ('null', 'number', 'string')
                  AND jsonb_typeof(details -> 'newValue') IN ('null', 'number', 'string');

                UPDATE finding_audit_events
                SET details = jsonb_build_object('attachment', jsonb_build_object(
                    'fileName', details #> '{newValue,FileName}',
                    'sizeBytes', details #> '{newValue,SizeBytes}',
                    'sha256', details #> '{newValue,Sha256}'))
                WHERE action = 'attachment_added'
                  AND details = jsonb_build_object('oldValue', NULL, 'newValue', jsonb_build_object(
                      'FileName', details #> '{newValue,FileName}',
                      'SizeBytes', details #> '{newValue,SizeBytes}',
                      'Sha256', details #> '{newValue,Sha256}'))
                  AND jsonb_typeof(details #> '{newValue,FileName}') = 'string'
                  AND jsonb_typeof(details #> '{newValue,SizeBytes}') = 'number'
                  AND jsonb_typeof(details #> '{newValue,Sha256}') = 'string';

                ALTER TABLE finding_audit_events
                    ALTER COLUMN actor_type SET NOT NULL,
                    ALTER COLUMN occurred_at SET NOT NULL,
                    ADD CONSTRAINT finding_audit_events_action_check CHECK (action IN ('finding_created', 'finding_reported',
                        'assignee_changed', 'due_date_changed', 'attachment_added', 'status_changed', 'details_edited')),
                    ADD CONSTRAINT finding_audit_events_actor_type_check CHECK (actor_type IN ('user', 'public_reporter', 'system')),
                    ADD CONSTRAINT finding_audit_events_actor_check CHECK ((actor_type = 'user') = (actor_user_id IS NOT NULL));

                -- 4. The canonical hash. Must match Service.Audit.AuditChain.Hash exactly: every field as
                --    "<UTF-8 byte length>:<value>" (or "-" for null), joined with "|", SHA-256 in lowercase hex.
                CREATE FUNCTION finding_audit_field(value text) RETURNS text
                    LANGUAGE sql IMMUTABLE AS
                $$ SELECT CASE WHEN $1 IS NULL THEN '-' ELSE octet_length(convert_to($1, 'UTF8'))::text || ':' || $1 END $$;

                CREATE FUNCTION finding_audit_row_hash(
                    prev_hash text, chain_seq bigint, finding_id integer, actor_type text, actor_user_id integer,
                    actor_name text, actor_role text, action text, details jsonb, occurred_at timestamptz, trace_id text)
                    RETURNS text LANGUAGE sql STABLE AS
                $$
                SELECT encode(sha256(convert_to(concat_ws('|',
                    finding_audit_field($1),
                    finding_audit_field($2::text),
                    finding_audit_field($3::text),
                    finding_audit_field($4),
                    finding_audit_field($5::text),
                    finding_audit_field($6),
                    finding_audit_field($7),
                    finding_audit_field($8),
                    finding_audit_field($9::text),
                    finding_audit_field(to_char($10 AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.US"Z"')),
                    finding_audit_field($11)), 'UTF8')), 'hex')
                $$;

                -- 5. Every insert joins the chain. The advisory lock queues concurrent inserts until the previous one commits, so
                --    each row sees the real previous row (READ COMMITTED takes a new snapshot after the lock is granted).
                CREATE FUNCTION finding_audit_events_chain() RETURNS trigger
                    LANGUAGE plpgsql AS
                $$
                DECLARE
                    last_seq bigint;
                    last_hash text;
                BEGIN
                    PERFORM pg_advisory_xact_lock(hashtext('finding_audit_events_chain'));
                    SELECT e.chain_seq, e.row_hash INTO last_seq, last_hash
                    FROM finding_audit_events e
                    ORDER BY e.chain_seq DESC
                    LIMIT 1;

                    NEW.chain_seq := COALESCE(last_seq, 0) + 1;
                    NEW.prev_hash := last_hash;
                    NEW.row_hash := finding_audit_row_hash(NEW.prev_hash, NEW.chain_seq, NEW.finding_id, NEW.actor_type,
                        NEW.actor_user_id, NEW.actor_name, NEW.actor_role, NEW.action, NEW.details, NEW.occurred_at, NEW.trace_id);
                    RETURN NEW;
                END
                $$;

                -- 6. Append-only. Only the table owner, in a transaction that sets vms.audit_maintenance = 'on', gets through
                --    (the local demo seed uses that). The application's database account is never the owner.
                CREATE FUNCTION finding_audit_events_protect() RETURNS trigger
                    LANGUAGE plpgsql AS
                $$
                BEGIN
                    IF current_setting('vms.audit_maintenance', true) = 'on'
                       AND session_user = (SELECT pg_get_userbyid(c.relowner) FROM pg_class c
                                           WHERE c.oid = 'finding_audit_events'::regclass) THEN
                        IF TG_LEVEL = 'STATEMENT' THEN
                            RETURN NULL;
                        ELSIF TG_OP = 'DELETE' THEN
                            RETURN OLD;
                        END IF;
                        RETURN NEW;
                    END IF;

                    RAISE EXCEPTION 'finding_audit_events is append-only: % is not allowed', TG_OP
                        USING ERRCODE = 'insufficient_privilege';
                END
                $$;

                -- 7. Owner-only repair: re-chains every row in its current order. Used once below for existing rows, and by the
                --    local demo seed after it removes demo events. EXECUTE is revoked from everyone else.
                CREATE FUNCTION finding_audit_events_rebuild_chain() RETURNS bigint
                    LANGUAGE plpgsql AS
                $$
                DECLARE
                    ids integer[];
                    current_id integer;
                    seq bigint := 0;
                    previous text := NULL;
                BEGIN
                    PERFORM pg_advisory_xact_lock(hashtext('finding_audit_events_chain'));
                    PERFORM set_config('vms.audit_maintenance', 'on', true);

                    ids := ARRAY(SELECT e.id FROM finding_audit_events e ORDER BY e.chain_seq NULLS LAST, e.id);
                    UPDATE finding_audit_events SET chain_seq = -id;

                    FOREACH current_id IN ARRAY ids LOOP
                        seq := seq + 1;
                        UPDATE finding_audit_events e
                        SET chain_seq = seq,
                            prev_hash = previous,
                            row_hash = finding_audit_row_hash(previous, seq, e.finding_id, e.actor_type, e.actor_user_id,
                                e.actor_name, e.actor_role, e.action, e.details, e.occurred_at, e.trace_id)
                        WHERE e.id = current_id
                        RETURNING e.row_hash INTO previous;
                    END LOOP;

                    PERFORM set_config('vms.audit_maintenance', 'off', true);
                    RETURN seq;
                END
                $$;
                REVOKE ALL ON FUNCTION finding_audit_events_rebuild_chain() FROM PUBLIC;

                SELECT finding_audit_events_rebuild_chain();

                ALTER TABLE finding_audit_events
                    ALTER COLUMN chain_seq SET DEFAULT 0,
                    ALTER COLUMN chain_seq SET NOT NULL,
                    ALTER COLUMN row_hash SET DEFAULT '',
                    ALTER COLUMN row_hash SET NOT NULL;

                DROP INDEX IF EXISTS "IX_finding_audit_events_finding_id";
                CREATE INDEX ix_finding_audit_events_finding_occurred ON finding_audit_events (finding_id, occurred_at);
                CREATE INDEX ix_finding_audit_events_occurred ON finding_audit_events (occurred_at);
                CREATE UNIQUE INDEX ux_finding_audit_events_chain_seq ON finding_audit_events (chain_seq);

                CREATE TRIGGER finding_audit_events_chain BEFORE INSERT ON finding_audit_events
                    FOR EACH ROW EXECUTE FUNCTION finding_audit_events_chain();
                CREATE TRIGGER finding_audit_events_no_change BEFORE UPDATE OR DELETE ON finding_audit_events
                    FOR EACH ROW EXECUTE FUNCTION finding_audit_events_protect();
                CREATE TRIGGER finding_audit_events_no_truncate BEFORE TRUNCATE ON finding_audit_events
                    FOR EACH STATEMENT EXECUTE FUNCTION finding_audit_events_protect();

                -- 8. Least privilege. vms_app holds the API's rights; the login role (vms_api) is created outside migrations
                --    with its own password (database/api-role.sql) and made a member of vms_app.
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'vms_app') THEN
                        CREATE ROLE vms_app NOLOGIN;
                    END IF;
                END
                $$;
                GRANT USAGE ON SCHEMA public TO vms_app;
                GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO vms_app;
                GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO vms_app;
                -- The audit trail can be read and appended to, nothing more; the migration history is not the API's business.
                REVOKE UPDATE, DELETE, TRUNCATE ON finding_audit_events FROM vms_app;
                REVOKE ALL ON "__EFMigrationsHistory" FROM vms_app;
                -- Tables and sequences added by later migrations get the same rights.
                ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO vms_app;
                ALTER DEFAULT PRIVILEGES IN SCHEMA public GRANT USAGE, SELECT ON SEQUENCES TO vms_app;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE SELECT, INSERT, UPDATE, DELETE ON TABLES FROM vms_app;
                ALTER DEFAULT PRIVILEGES IN SCHEMA public REVOKE USAGE, SELECT ON SEQUENCES FROM vms_app;
                REVOKE ALL ON ALL TABLES IN SCHEMA public FROM vms_app;
                REVOKE ALL ON ALL SEQUENCES IN SCHEMA public FROM vms_app;
                REVOKE USAGE ON SCHEMA public FROM vms_app;

                DROP TRIGGER finding_audit_events_no_truncate ON finding_audit_events;
                DROP TRIGGER finding_audit_events_no_change ON finding_audit_events;
                DROP TRIGGER finding_audit_events_chain ON finding_audit_events;
                DROP FUNCTION finding_audit_events_rebuild_chain();
                DROP FUNCTION finding_audit_events_protect();
                DROP FUNCTION finding_audit_events_chain();
                DROP FUNCTION finding_audit_row_hash(text, bigint, integer, text, integer, text, text, text, jsonb, timestamptz, text);
                DROP FUNCTION finding_audit_field(text);

                DROP INDEX ux_finding_audit_events_chain_seq;
                DROP INDEX ix_finding_audit_events_occurred;
                DROP INDEX ix_finding_audit_events_finding_occurred;
                CREATE INDEX "IX_finding_audit_events_finding_id" ON finding_audit_events (finding_id);

                ALTER TABLE finding_audit_events
                    DROP CONSTRAINT finding_audit_events_actor_check,
                    DROP CONSTRAINT finding_audit_events_actor_type_check,
                    DROP CONSTRAINT finding_audit_events_action_check,
                    ALTER COLUMN occurred_at DROP NOT NULL,
                    ALTER COLUMN details TYPE text USING
                        CASE WHEN jsonb_typeof(details) = 'string' AND NOT pg_input_is_valid(details #>> '{}', 'jsonb')
                             THEN details #>> '{}' ELSE details::text END,
                    DROP COLUMN row_hash,
                    DROP COLUMN prev_hash,
                    DROP COLUMN chain_seq,
                    DROP COLUMN trace_id,
                    DROP COLUMN actor_role,
                    DROP COLUMN actor_name,
                    DROP COLUMN actor_type;
                """);
        }
    }
}
