import { ApiProblem } from '../../core/auth/api-problem';

/** Canonical BR-01 status and priority strings mirrored from the API. */
export const REQUISITION_STATUSES = [
  'Draft',
  'Submitted',
  'Returned',
  'Approved',
  'Rejected',
  'Cancelled',
] as const;

export const REQUISITION_PRIORITIES = ['Low', 'Medium', 'High', 'Urgent'] as const;

export interface MasterOption {
  id: number;
  name: string;
  code: string | null;
  isActive: boolean;
}

export interface MasterPage {
  items: MasterOption[];
  page: number;
  pageSize: number;
  totalRecords: number;
  totalPages: number;
}

export interface RequisitionActions {
  canEdit: boolean;
  canSubmit: boolean;
  canReview: boolean;
  canCancel: boolean;
}

export interface RequisitionSkill {
  skillId: number;
  name: string;
  required: boolean;
}

export interface RequisitionSummary {
  requisitionId: number;
  requestNo: string;
  status: string;
  departmentId: number;
  departmentName: string;
  designationId: number;
  designationName: string;
  employmentTypeId: number;
  employmentTypeName: string;
  requestedByEmployeeId: number;
  requestedByName: string;
  vacancyCount: number;
  priority: string;
  expectedJoiningDate: string;
  approvedAtUtc: string | null;
  createdAtUtc: string;
  updatedAtUtc: string | null;
}

export interface RequisitionPage {
  items: RequisitionSummary[];
  page: number;
  pageSize: number;
  totalRecords: number;
  totalPages: number;
}

export interface RequisitionDetail {
  requisitionId: number;
  requestNo: string;
  status: string;
  departmentId: number;
  departmentName: string;
  designationId: number;
  designationName: string;
  employmentTypeId: number;
  employmentTypeName: string;
  requestedByEmployeeId: number;
  requestedByName: string;
  requestVersion: number;
  vacancyCount: number;
  minExperienceMonths: number;
  maxExperienceMonths: number;
  salaryMin: number;
  salaryMax: number;
  currency: string;
  priority: string;
  reason: string;
  expectedJoiningDate: string;
  approvedAtUtc: string | null;
  submittedAtUtc: string | null;
  createdAtUtc: string;
  updatedAtUtc: string | null;
  skills: RequisitionSkill[];
  actions: RequisitionActions;
}

export interface RequisitionHistoryItem {
  approvalId: number;
  requestVersion: number;
  decision: string;
  reason: string | null;
  actorUserId: string;
  actorName: string | null;
  actedAtUtc: string;
}

export interface RequisitionHistoryResponse {
  items: RequisitionHistoryItem[];
}

export interface RequisitionContentPayload {
  departmentId: number;
  designationId: number;
  employmentTypeId: number;
  vacancyCount: number;
  minExperienceMonths: number;
  maxExperienceMonths: number;
  salaryMin: number;
  salaryMax: number;
  currency: string;
  priority: string;
  reason: string;
  expectedJoiningDate: string;
  skillIds: number[];
}

export interface RequisitionProblem {
  status: number;
  detail: string;
  errors: Readonly<Record<string, readonly string[]>>;
}

/** Normalizes failures from the auth interceptor or raw HttpTestingController errors. */
export function requisitionProblem(error: unknown, fallback: string): RequisitionProblem {
  const problem = ApiProblem.fromHttpError(error);
  const details = Object.values(problem.errors).flat().join(' ').trim();
  return {
    status: problem.status,
    detail: details || problem.detail || fallback,
    errors: problem.errors,
  };
}
