import { ApiProblem } from '../../core/auth/api-problem';

/** Canonical BR-02 job statuses mirrored from the API. */
export const JOB_STATUSES = ['Draft', 'Published', 'OnHold', 'Closed', 'Cancelled'] as const;

export interface JobActions {
  canEdit: boolean;
  canPublish: boolean;
  canHold: boolean;
  canResume: boolean;
  canClose: boolean;
  canCancel: boolean;
}

export interface JobSkill {
  skillId: number;
  name: string;
  required: boolean;
}

export interface JobRecruiter {
  employeeId: number;
  fullName: string;
}

export interface JobSummary {
  jobId: number;
  jobNo: string;
  requisitionId: number;
  requestNo: string;
  title: string;
  slug: string;
  status: string;
  locationId: number;
  locationName: string;
  workModeId: number;
  workModeName: string;
  allocatedVacancies: number;
  deadlineUtc: string;
  publishedAtUtc: string | null;
  createdAtUtc: string;
  updatedAtUtc: string | null;
}

export interface JobPage {
  items: JobSummary[];
  page: number;
  pageSize: number;
  totalRecords: number;
  totalPages: number;
}

export interface JobDetail {
  jobId: number;
  jobNo: string;
  requisitionId: number;
  requestNo: string;
  requisitionStatus: string;
  departmentName: string;
  designationName: string;
  employmentTypeName: string;
  minExperienceMonths: number;
  maxExperienceMonths: number;
  title: string;
  slug: string;
  description: string;
  status: string;
  locationId: number;
  locationName: string;
  workModeId: number;
  workModeName: string;
  allocatedVacancies: number;
  deadlineUtc: string;
  publishedAtUtc: string | null;
  createdAtUtc: string;
  updatedAtUtc: string | null;
  skills: JobSkill[];
  recruiters: JobRecruiter[];
  actions: JobActions;
}

export interface JobContentPayload {
  requisitionId: number;
  title: string;
  slug: string;
  description: string;
  locationId: number;
  workModeId: number;
  allocatedVacancies: number;
  deadlineUtc: string;
  skillIds: number[];
  recruiterIds: number[];
}

export interface JobRecruiterOption {
  employeeId: number;
  fullName: string;
}

export interface JobProblem {
  status: number;
  detail: string;
  errors: Readonly<Record<string, readonly string[]>>;
}

/** Normalizes failures from the auth interceptor or raw HttpTestingController errors. */
export function jobProblem(error: unknown, fallback: string): JobProblem {
  const problem = ApiProblem.fromHttpError(error);
  const details = Object.values(problem.errors).flat().join(' ').trim();
  return {
    status: problem.status,
    detail: details || problem.detail || fallback,
    errors: problem.errors,
  };
}

/** Builds a lowercase URL-safe slug from a job title. */
export function slugifyTitle(title: string): string {
  return title
    .toLowerCase()
    .normalize('NFKD')
    .replace(/[\u0300-\u036f]/g, '')
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '')
    .replace(/-{2,}/g, '-')
    .slice(0, 160)
    .replace(/-+$/g, '');
}
