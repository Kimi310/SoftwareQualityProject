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
import { RequireAuth } from './auth/RequireAuth'
import { RequireRole } from './auth/RequireRole'

export const router = createBrowserRouter([
  { path: '/login', element: <LoginPage /> },
  {
    element: <AppLayout />,
    children: [
      {
        element: <RequireAuth />,
        children: [
          { path: '/', element: <DashboardPage /> },
          { path: '/findings', element: <FindingsPage /> },
          { path: '/findings/:id', element: <FindingDetailPage /> },
          // PMs and auditors only. Anyone else gets "Page not found" and never loads the page (AuditTrailRoute).
          {
            element: <RequireRole allowed={canReadAuditTrail} />,
            children: [{ path: '/audit', element: <AuditTrailRoute /> }],
          },
        ],
      },
      { path: '/reporting', element: <ReportingPage /> },
    ],
  },
  { path: '*', element: <NotFoundPage /> },
])
