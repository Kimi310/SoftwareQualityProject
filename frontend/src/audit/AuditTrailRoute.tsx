import { lazy, Suspense } from 'react'

// The page is imported dynamically, so it and its /audit-events calls are a separate chunk, downloaded only when this
// component renders. The router renders it only after RequireRole has let a PM or auditor through. (React Router's
// route.lazy is not used: it would fetch the code before the guard runs.)
const AuditTrailPage = lazy(() => import('../pages/AuditTrailPage'))

export function AuditTrailRoute() {
  return <Suspense fallback={<p className="empty-state" role="status">Loading audit trail...</p>}>
    <AuditTrailPage />
  </Suspense>
}
