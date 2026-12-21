import { createBrowserRouter } from 'react-router-dom'
import { AuditTrailRoute } from './audit/AuditTrailRoute'
import { canReadAuditTrail } from './audit/permissions'
import { AppLayout } from './layouts/AppLayout'
import { LoginPage } from './pages/LoginPage'
import { DashboardPage } from './pages/DashboardPage'
import { FindingsPage } from './pages/FindingsPage'
import { FindingDetailPage } from './pages/FindingDetailPage'
import { ReportingPage } from './pages/ReportingPage'
import { NotFoundPage } from './pages/NotFoundPage'
import { SessionRoute } from './auth/SessionRoute'
import { RequireRole } from './auth/RequireRole'
import { canViewFindings } from './findings/findings'

export const router = createBrowserRouter([
  { path: '/login', element: <LoginPage /> },
  {
    element: <AppLayout />,
    children: [
      {
        element: <SessionRoute access="authenticated" />,
        children: [
          { path: '/', element: <DashboardPage /> },
          {
            element: <RequireRole allowed={canViewFindings} />,
            children: [
              { path: '/findings', element: <FindingsPage /> },
              { path: '/findings/:id', element: <FindingDetailPage /> },
            ],
          },
          // PMs and auditors only. Anyone else gets "Page not found" and never loads the page (AuditTrailRoute).
          {
            element: <RequireRole allowed={canReadAuditTrail} />,
            children: [{ path: '/audit', element: <AuditTrailRoute /> }],
          },
        ],
      },
      {
        element: <SessionRoute access="anonymous" />,
        children: [{ path: '/reporting', element: <ReportingPage /> }],
      },
    ],
  },
  { path: '*', element: <NotFoundPage /> },
])
