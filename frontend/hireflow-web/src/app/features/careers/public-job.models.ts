import { ApiProblem } from '../../core/auth/api-problem';

export interface PublicJobSkill {
  skillId: number;
  name: string;
  required: boolean;
}

export interface PublicJobSummary {
  jobId: number;
  status: string;
  slug: string;
  title: string;
  locationId: number;
  locationName: string;
  workModeId: number;
  workModeName: string;
  allocatedVacancies: number;
  deadlineUtc: string;
  publishedAtUtc: string | null;
  minExperienceMonths: number;
  maxExperienceMonths: number;
  skills: PublicJobSkill[];
}

export interface PublicJobDetail {
  jobId: number;
  status: string;
  slug: string;
  title: string;
  description: string;
  locationId: number;
  locationName: string;
  workModeId: number;
  workModeName: string;
  allocatedVacancies: number;
  deadlineUtc: string;
  publishedAtUtc: string | null;
  minExperienceMonths: number;
  maxExperienceMonths: number;
  designationName: string;
  employmentTypeName: string;
  skills: PublicJobSkill[];
}

export interface PublicJobPage {
  items: PublicJobSummary[];
  page: number;
  pageSize: number;
  totalRecords: number;
  totalPages: number;
}

export interface PublicFilterOption {
  id: number;
  name: string;
}

export interface PublicJobFilters {
  locations: PublicFilterOption[];
  workModes: PublicFilterOption[];
  skills: PublicFilterOption[];
}

export interface PublicJobProblem {
  status: number;
  detail: string;
}

/** Public career portal error normalizer with a friendly fallback. */
export function publicJobProblem(error: unknown, fallback: string): PublicJobProblem {
  const problem = ApiProblem.fromHttpError(error);
  return {
    status: problem.status,
    detail: problem.detail || fallback,
  };
}
