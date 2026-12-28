import { PermissionCodes } from './permissions';

export interface MenuItem {
  readonly label: string;
  readonly route: string;
  /** Empty list means visible to every authenticated user in that shell. */
  readonly permissions: readonly string[];
}

/**
 * Internal staff menu. Visibility is computed from `/auth/me` permissions; route guards
 * enforce the same permissions client-side while the API remains the security boundary.
 */
export const STAFF_MENU: readonly MenuItem[] = [
  { label: 'Dashboard', route: '/staff', permissions: [] },
  {
    label: 'Requisitions',
    route: '/staff/requisitions',
    permissions: [
      PermissionCodes.RequisitionRead,
      PermissionCodes.RequisitionCreate,
      PermissionCodes.RequisitionApprove,
    ],
  },
  {
    label: 'Jobs',
    route: '/staff/jobs',
    permissions: [PermissionCodes.JobRead, PermissionCodes.JobManage],
  },
  {
    label: 'Applications',
    route: '/staff/applications',
    permissions: [
      PermissionCodes.ApplicationRead,
      PermissionCodes.ApplicationScreen,
      PermissionCodes.ApplicationSelect,
    ],
  },
  {
    label: 'Interviews',
    route: '/staff/interviews',
    permissions: [
      PermissionCodes.InterviewSchedule,
      PermissionCodes.InterviewEvaluate,
      PermissionCodes.ApplicationRead,
    ],
  },
  {
    label: 'Offers',
    route: '/staff/offers',
    permissions: [
      PermissionCodes.OfferPrepare,
      PermissionCodes.OfferCompensationRead,
      PermissionCodes.OfferApprove,
    ],
  },
  { label: 'Reports', route: '/staff/reports', permissions: [PermissionCodes.ReportRead] },
  { label: 'Users', route: '/staff/users', permissions: [PermissionCodes.UsersRead] },
  { label: 'Roles', route: '/staff/roles', permissions: [PermissionCodes.RolesManage] },
  { label: 'Masters', route: '/staff/masters', permissions: [PermissionCodes.MastersRead] },
  { label: 'Audit', route: '/staff/audit', permissions: [PermissionCodes.AuditRead] },
];

export const CANDIDATE_MENU: readonly MenuItem[] = [
  { label: 'Portal', route: '/candidate', permissions: [] },
  {
    label: 'My applications',
    route: '/candidate/applications',
    permissions: [PermissionCodes.ApplicationApply],
  },
  {
    label: 'My offers',
    route: '/candidate/offers',
    permissions: [PermissionCodes.OfferAccept],
  },
  {
    label: 'Profile & documents',
    route: '/candidate/profile',
    permissions: [PermissionCodes.CandidateDocumentRead],
  },
];

export function filterMenuItems(
  items: readonly MenuItem[],
  hasPermission: (permission: string) => boolean,
): readonly MenuItem[] {
  return items.filter(
    (item) =>
      item.permissions.length === 0 ||
      item.permissions.some((permission) => hasPermission(permission)),
  );
}
