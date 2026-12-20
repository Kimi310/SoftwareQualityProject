using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Database.Migrations
{
    /// <summary>
    /// FIND-06 safety net: a finding created or changed outside the API gets a changed_outside_app audit event from
    /// the database itself. Written as SQL because EF has no API for triggers.
    /// </summary>
    public partial class FindingChangeSafetyNet : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                -- 1. The database may now write one more action: changed_outside_app.
                ALTER TABLE finding_audit_events DROP CONSTRAINT finding_audit_events_action_check;
                ALTER TABLE finding_audit_events ADD CONSTRAINT finding_audit_events_action_check
                    CHECK (action IN ('finding_created', 'finding_reported', 'assignee_changed', 'due_date_changed', 'attachment_added', 'status_changed', 'details_edited', 'changed_outside_app'));

                -- 2. Safety net: a finding created or changed outside the API (psql, a script, a job that forgot to audit) still
                --    leaves a trace. The API marks its own transactions with vms.app_audited = 'on' (AuditTrail.
                --    BeginAuditedTransactionAsync) because it writes its own, richer events; the demo seed uses the maintenance
                --    setting. Only field names are recorded, never values, so no description text ends up in the trail.
                --    The insert goes through the hash-chain trigger like every other event.
                CREATE FUNCTION findings_audit_direct_change() RETURNS trigger
                    LANGUAGE plpgsql AS
                $$
                DECLARE
                    changed text[] := ARRAY[]::text[];
                BEGIN
                    IF current_setting('vms.app_audited', true) = 'on'
                       OR current_setting('vms.audit_maintenance', true) = 'on' THEN
                        RETURN NULL;
                    END IF;

                    IF TG_OP = 'INSERT' OR NEW.status IS DISTINCT FROM OLD.status THEN changed := changed || 'status'::text; END IF;
                    IF TG_OP = 'INSERT' OR NEW.title IS DISTINCT FROM OLD.title THEN changed := changed || 'title'::text; END IF;
                    IF TG_OP = 'INSERT' OR NEW.description IS DISTINCT FROM OLD.description THEN
                        changed := changed || 'description'::text;
                    END IF;
                    IF TG_OP = 'INSERT' OR NEW.severity IS DISTINCT FROM OLD.severity THEN changed := changed || 'severity'::text; END IF;
                    IF TG_OP = 'INSERT' OR NEW.asset_id IS DISTINCT FROM OLD.asset_id THEN changed := changed || 'asset'::text; END IF;
                    IF (TG_OP = 'INSERT' AND NEW.assigned_to_user_id IS NOT NULL)
                       OR (TG_OP = 'UPDATE' AND NEW.assigned_to_user_id IS DISTINCT FROM OLD.assigned_to_user_id) THEN
                        changed := changed || 'assignedToUserId'::text;
                    END IF;
                    IF (TG_OP = 'INSERT' AND NEW.due_at IS NOT NULL)
                       OR (TG_OP = 'UPDATE' AND NEW.due_at IS DISTINCT FROM OLD.due_at) THEN
                        changed := changed || 'dueAt'::text;
                    END IF;

                    IF cardinality(changed) = 0 THEN
                        RETURN NULL;
                    END IF;

                    INSERT INTO finding_audit_events (finding_id, actor_type, actor_name, action, details, occurred_at)
                    VALUES (NEW.id, 'system', session_user::text, 'changed_outside_app',
                            jsonb_build_object('changes', (SELECT jsonb_agg(jsonb_build_object('field', f)) FROM unnest(changed) AS f)),
                            CURRENT_TIMESTAMP);
                    RETURN NULL;
                END
                $$;

                CREATE TRIGGER findings_audit_direct_change AFTER INSERT OR UPDATE ON findings
                    FOR EACH ROW EXECUTE FUNCTION findings_audit_direct_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER findings_audit_direct_change ON findings;
                DROP FUNCTION findings_audit_direct_change();

                -- Audit events are evidence and are never deleted to make a downgrade fit: if the database has written any
                -- changed_outside_app events, the wider list of actions stays.
                DO $$
                BEGIN
                    IF NOT EXISTS (SELECT FROM finding_audit_events WHERE action = 'changed_outside_app') THEN
                        ALTER TABLE finding_audit_events DROP CONSTRAINT finding_audit_events_action_check;
                        ALTER TABLE finding_audit_events ADD CONSTRAINT finding_audit_events_action_check
                            CHECK (action IN ('finding_created', 'finding_reported', 'assignee_changed', 'due_date_changed', 'attachment_added', 'status_changed', 'details_edited'));
                    ELSE
                        RAISE NOTICE 'Keeping changed_outside_app in finding_audit_events_action_check: such events exist.';
                    END IF;
                END
                $$;
                """);
        }
    }
}
