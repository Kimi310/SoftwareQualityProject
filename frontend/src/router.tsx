import { createBrowserRouter } from 'react-router-dom'
import { AppLayout } from './layouts/AppLayout'
import { LoginPage } from './pages/LoginPage'
import { DashboardPage } from './pages/DashboardPage'
import { FindingsPage } from './pages/FindingsPage'
import { FindingDetailPage } from './pages/FindingDetailPage'
import { ReportingPage } from './pages/ReportingPage'
import { NotFoundPage } from './pages/NotFoundPage'
import { RequireAuth } from './auth/RequireAuth'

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
        ],
      },
      { path: '/reporting', element: <ReportingPage /> },
    ],
  },
  { path: '*', element: <NotFoundPage /> },
])
