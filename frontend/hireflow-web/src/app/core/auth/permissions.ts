/**
 * Client-side mirrors of the server permission and role catalog. The API remains the access
 * control boundary; these constants only drive menu visibility and route guards.
 */
export const AppRoles = {
  Admin: 'Admin',
  HrHead: 'HR Head',
  Recruiter: 'Recruiter',
  Manager: 'Manager',
  Interviewer: 'Interviewer',
  Candidate: 'Candidate',
} as const;

export const PermissionCodes = {
  UsersRead: 'Users.Read',
  UsersManage: 'Users.Manage',
  RolesManage: 'Roles.Manage',
  MastersRead: 'Masters.Read',
  MastersManage: 'Masters.Manage',
  RequisitionRead: 'Requisition.Read',
  RequisitionCreate: 'Requisition.Create',
  RequisitionApprove: 'Requisition.Approve',
  JobRead: 'Job.Read',
  JobManage: 'Job.Manage',
  ApplicationApply: 'Application.Apply',
  ApplicationRead: 'Application.Read',
  ApplicationScreen: 'Application.Screen',
  ApplicationSelect: 'Application.Select',
  InterviewSchedule: 'Interview.Schedule',
  InterviewConfirm: 'Interview.Confirm',
  InterviewEvaluate: 'Interview.Evaluate',
  OfferPrepare: 'Offer.Prepare',
  OfferCompensationRead: 'Offer.CompensationRead',
  OfferApprove: 'Offer.Approve',
  OfferAccept: 'Offer.Accept',
  CandidateDocumentRead: 'CandidateDocument.Read',
  ReportRead: 'Report.Read',
  AuditRead: 'Audit.Read',
} as const;
