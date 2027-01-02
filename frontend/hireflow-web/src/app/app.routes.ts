import { Routes } from '@angular/router';
import {
  authGuard,
  candidateGuard,
  guestGuard,
  permissionGuard,
  staffGuard,
} from './core/auth/auth.guards';
import { PermissionCodes } from './core/auth/permissions';

const placeholders = () => import('./features/shared/coming-soon').then((m) => m.ComingSoon);

/**
 * Top-level feature shells are lazy-loaded under /careers, /auth, /candidate and /staff.
 * Guards are a usability boundary only; the API enforces authentication, permission and
 * resource scope on every request.
 */
export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'careers' },
  {
    path: 'careers',
    loadComponent: () => import('./layouts/public-layout').then((m) => m.PublicLayout),
    children: [
      {
        path: '',
        title: 'Careers — HireFlow',
        loadComponent: () =>
          import('./features/careers/careers-home').then((m) => m.CareersHome),
      },
      {
        path: 'jobs',
        title: 'Open jobs — HireFlow',
        loadComponent: () =>
          import('./features/careers/job-search').then((m) => m.JobSearch),
      },
      {
        path: 'jobs/:slug',
        title: 'Job details — HireFlow',
        loadComponent: () =>
          import('./features/careers/job-detail').then((m) => m.JobDetail),
      },
    ],
  },
  {
    path: 'auth',
    loadComponent: () => import('./layouts/public-layout').then((m) => m.PublicLayout),
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'login' },
      {
        path: 'login',
        title: 'Sign in — HireFlow',
        canActivate: [guestGuard],
        loadComponent: () => import('./features/auth/login').then((m) => m.Login),
      },
      {
        path: 'accept-invitation',
        title: 'Set up staff account — HireFlow',
        loadComponent: () =>
          import('./features/auth/accept-staff-invitation').then((m) => m.AcceptStaffInvitation),
      },
      {
        path: 'register',
        title: 'Create account — HireFlow',
        canActivate: [guestGuard],
        loadComponent: () => import('./features/auth/register').then((m) => m.Register),
      },
    ],
  },
  {
    path: 'candidate',
    canActivate: [candidateGuard],
    loadComponent: () => import('./layouts/candidate-layout').then((m) => m.CandidateLayout),
    children: [
      {
        path: '',
        title: 'Candidate portal — HireFlow',
        loadComponent: () =>
          import('./features/candidate/candidate-portal').then((m) => m.CandidatePortal),
      },
      {
        path: 'applications',
        title: 'My applications — HireFlow',
        canActivate: [permissionGuard(PermissionCodes.ApplicationApply)],
        loadComponent: () =>
          import('./features/candidate/candidate-application-list').then(
            (m) => m.CandidateApplicationsPage,
          ),
      },
      {
        path: 'applications/:id',
        title: 'Application — HireFlow',
        canActivate: [permissionGuard(PermissionCodes.ApplicationApply)],
        loadComponent: () =>
          import('./features/candidate/candidate-application-detail').then(
            (m) => m.CandidateApplicationDetailPage,
          ),
      },
      {
        path: 'interviews',
        title: 'My interviews — HireFlow',
        canActivate: [permissionGuard(PermissionCodes.InterviewConfirm)],
        loadComponent: placeholders,
        data: {
          title: 'My interviews',
          description: 'Scheduled interviews and confirmation actions will appear here.',
        },
      },
      {
        path: 'offers',
        title: 'My offers — HireFlow',
        canActivate: [permissionGuard(PermissionCodes.OfferAccept)],
        loadComponent: placeholders,
        data: {
          title: 'My offers',
          description: 'Released offers you can review, accept or decline will appear here.',
        },
      },
      {
        path: 'profile',
        title: 'My profile — HireFlow',
        loadComponent: () => import('./features/candidate/candidate-profile').then((m) => m.CandidateProfilePage),
      },
    ],
  },
  {
    path: 'staff',
    canActivate: [staffGuard],
    loadComponent: () => import('./layouts/staff-layout').then((m) => m.StaffLayout),
    children: [
      {
        path: '',
        title: 'Staff dashboard — HireFlow',
        loadComponent: () =>
          import('./features/staff/staff-dashboard').then((m) => m.StaffDashboard),
      },
      {
        path: 'requisitions',
        title: 'Requisitions — HireFlow',
        canActivate: [
          permissionGuard([
            PermissionCodes.RequisitionRead,
            PermissionCodes.RequisitionCreate,
            PermissionCodes.RequisitionApprove,
          ]),
        ],
        loadComponent: () =>
          import('./features/staff/requisition-list').then((m) => m.RequisitionListPage),
      },
      {
        path: 'requisitions/new',
        title: 'New requisition — HireFlow',
        canActivate: [permissionGuard(PermissionCodes.RequisitionCreate)],
        loadComponent: () =>
          import('./features/staff/requisition-form').then((m) => m.RequisitionFormPage),
      },
      {
        path: 'requisitions/:id/edit',
        title: 'Edit requisition — HireFlow',
        canActivate: [permissionGuard(PermissionCodes.RequisitionCreate)],
        loadComponent: () =>
          import('./features/staff/requisition-form').then((m) => m.RequisitionFormPage),
      },
      {
        path: 'requisitions/:id',
        title: 'Requisition — HireFlow',
        canActivate: [
          permissionGuard([
            PermissionCodes.RequisitionRead,
            PermissionCodes.RequisitionCreate,
            PermissionCodes.RequisitionApprove,
          ]),
        ],
        loadComponent: () =>
          import('./features/staff/requisition-detail').then((m) => m.RequisitionDetailPage),
      },
      {
        path: 'jobs',
        title: 'Jobs — HireFlow',
        canActivate: [permissionGuard([PermissionCodes.JobRead, PermissionCodes.JobManage])],
        loadComponent: () => import('./features/staff/job-list').then((m) => m.JobListPage),
      },
      {
        path: 'jobs/new',
        title: 'New job — HireFlow',
        canActivate: [permissionGuard(PermissionCodes.JobManage)],
        loadComponent: () => import('./features/staff/job-form').then((m) => m.JobFormPage),
      },
      {
        path: 'jobs/:id/edit',
        title: 'Edit job — HireFlow',
        canActivate: [permissionGuard(PermissionCodes.JobManage)],
        loadComponent: () => import('./features/staff/job-form').then((m) => m.JobFormPage),
      },
      {
        path: 'jobs/:id',
        title: 'Job — HireFlow',
        canActivate: [permissionGuard([PermissionCodes.JobRead, PermissionCodes.JobManage])],
        loadComponent: () => import('./features/staff/job-detail').then((m) => m.JobDetailPage),
      },
      {
        path: 'applications',
        title: 'Applications — HireFlow',
        canActivate: [
          permissionGuard([
            PermissionCodes.ApplicationRead,
            PermissionCodes.ApplicationScreen,
            PermissionCodes.ApplicationSelect,
          ]),
        ],
        loadComponent: () =>
          import('./features/staff/application-list').then((m) => m.ApplicationListPage),
      },
      {
        path: 'applications/:id',
        title: 'Application — HireFlow',
        canActivate: [
          permissionGuard([
            PermissionCodes.ApplicationRead,
            PermissionCodes.ApplicationScreen,
            PermissionCodes.ApplicationSelect,
          ]),
        ],
        loadComponent: () =>
          import('./features/staff/application-detail').then((m) => m.ApplicationDetailPage),
      },
      {
        path: 'interviews',
        title: 'Interviews — HireFlow',
        canActivate: [
          permissionGuard([
            PermissionCodes.InterviewSchedule,
            PermissionCodes.InterviewEvaluate,
            PermissionCodes.ApplicationRead,
          ]),
        ],
        loadComponent: placeholders,
        data: {
          title: 'Interviews',
          description: 'Interview scheduling, panels and evaluations will appear here.',
        },
      },
      {
        path: 'offers',
        title: 'Offers — HireFlow',
        canActivate: [
          permissionGuard([
            PermissionCodes.OfferPrepare,
            PermissionCodes.OfferCompensationRead,
            PermissionCodes.OfferApprove,
          ]),
        ],
        loadComponent: placeholders,
        data: {
          title: 'Offers',
          description: 'Offer preparation, approval and release will appear here.',
        },
      },
      {
        path: 'reports',
        title: 'Reports — HireFlow',
        canActivate: [permissionGuard(PermissionCodes.ReportRead)],
        loadComponent: placeholders,
        data: {
          title: 'Reports',
          description: 'Recruitment funnel, time-to-hire and export reports will appear here.',
        },
      },
      {
        path: 'users',
        title: 'Users — HireFlow',
        canActivate: [permissionGuard(PermissionCodes.UsersRead)],
        loadComponent: () => import('./features/staff/user-directory').then((m) => m.UserDirectory),
      },
      {
        path: 'roles',
        title: 'Roles — HireFlow',
        canActivate: [permissionGuard(PermissionCodes.RolesManage)],
        loadComponent: () => import('./features/staff/roles-page').then((m) => m.RolesPage),
      },
      {
        path: 'masters',
        title: 'Masters — HireFlow',
        canActivate: [permissionGuard(PermissionCodes.MastersRead)],
        loadComponent: () => import('./features/staff/masters-page').then((m) => m.MastersPage),
      },
      {
        path: 'audit',
        title: 'Audit — HireFlow',
        canActivate: [permissionGuard(PermissionCodes.AuditRead)],
        loadComponent: placeholders,
        data: {
          title: 'Audit log',
          description: 'Append-only security and workflow audit events will appear here.',
        },
      },
    ],
  },
  {
    path: 'forbidden',
    title: 'Access denied — HireFlow',
    canActivate: [authGuard],
    loadComponent: () => import('./features/forbidden').then((m) => m.Forbidden),
  },
  {
    path: '**',
    title: 'Page not found — HireFlow',
    loadComponent: () => import('./features/not-found').then((m) => m.NotFound),
  },
];
