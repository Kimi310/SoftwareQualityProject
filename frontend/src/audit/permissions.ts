/**
 * AUDIT-02: who may read the audit trail (the API's ReadAuditTrail policy: PMs and auditors).
 *
 * This module deliberately imports nothing else: the navbar, the route guard and the finding page use it, and they
 * must not pull in the audit page's code. That code (and its /audit-events URLs) is loaded only after the route guard
 * has let a PM or auditor through. The API checks the role again; this only decides what the app shows and asks for.
 */
export function canReadAuditTrail(role?: string | null) {
  return role === 'pm' || role === 'auditor'
}
