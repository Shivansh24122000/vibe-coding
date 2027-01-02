import { ApiProblem } from '../../core/auth/api-problem';

/** Canonical internal BR-03 application statuses mirrored from the API. */
export const APPLICATION_STATUSES = [
  'Applied',
  'Screening',
  'Shortlisted',
  'Interviewing',
  'Selected',
  'Offered',
  'OfferAccepted',
  'Joined',
  'NotJoined',
  'Rejected',
  'Withdrawn',
] as const;

export interface ApplicationResume {
  documentId: number;
  versionNo: number;
  originalName: string;
  byteSize: number;
  scanStatus: string;
  uploadedAtUtc: string;
}

export interface CandidateDocument extends ApplicationResume {
  contentType: string;
  sha256: string;
}

export interface CandidateApplicationActions {
  canWithdraw: boolean;
}

export interface CandidateApplicationSummary {
  applicationId: number;
  applicationNo: string;
  jobId: number;
  jobTitle: string;
  jobSlug: string;
  status: string;
  appliedAtUtc: string;
  canWithdraw: boolean;
}

export interface CandidateApplicationPage {
  items: CandidateApplicationSummary[];
  page: number;
  pageSize: number;
  totalRecords: number;
  totalPages: number;
}

export interface CandidateApplicationDetail {
  applicationId: number;
  applicationNo: string;
  jobId: number;
  jobTitle: string;
  jobSlug: string;
  status: string;
  appliedAtUtc: string;
  updatedAtUtc: string | null;
  resume: ApplicationResume;
  actions: CandidateApplicationActions;
}

export interface CandidateApplicationHistoryEntry {
  fromStatus: string | null;
  toStatus: string;
  occurredAtUtc: string;
}

export interface ApplicationHistoryEntryInternal {
  historyId: number;
  fromStatus: string | null;
  toStatus: string;
  actorUserId: string | null;
  reason: string | null;
  occurredAtUtc: string;
}

export interface ApplicationHistoryResult {
  candidateSafe: boolean;
  internal: ApplicationHistoryEntryInternal[];
  candidate: CandidateApplicationHistoryEntry[];
}

export interface ApplicationCreated {
  applicationId: number;
  applicationNo: string;
  jobId: number;
  status: string;
  appliedAtUtc: string;
}

export interface ApplicationEducationSnapshot {
  degree: string;
  institution: string;
  passingYear: number;
}

export interface ApplicationExperienceSnapshot {
  company: string;
  designation: string;
  startDate: string;
  endDate: string | null;
}

export interface ApplicationSkillSnapshot {
  skillId: number;
  name: string;
}

export interface ApplicationProfileSnapshot {
  version: number;
  fullName: string;
  phone: string | null;
  location: string | null;
  currentDesignation: string | null;
  experienceMonths: number;
  noticeDays: number | null;
  portfolioUrl: string | null;
  linkedInUrl: string | null;
  education: ApplicationEducationSnapshot[];
  experience: ApplicationExperienceSnapshot[];
  skills: ApplicationSkillSnapshot[];
}

export interface JobRequirementsSkill {
  skillId: number;
  name: string;
  required: boolean;
}

export interface JobRequirementsSnapshot {
  version: number;
  title: string;
  description: string;
  locationId: number;
  locationName: string;
  workModeId: number;
  workModeName: string;
  minExperienceMonths: number;
  maxExperienceMonths: number;
  skills: JobRequirementsSkill[];
}

export interface StaffApplicationActions {
  canScreen: boolean;
  canShortlist: boolean;
  canReject: boolean;
  canSelect: boolean;
  canAddNote: boolean;
}

export interface StaffApplicationSummary {
  applicationId: number;
  applicationNo: string;
  jobId: number;
  jobNo: string;
  jobTitle: string;
  candidateId: number;
  candidateName: string;
  status: string;
  appliedAtUtc: string;
  updatedAtUtc: string | null;
}

export interface StaffApplicationPage {
  items: StaffApplicationSummary[];
  page: number;
  pageSize: number;
  totalRecords: number;
  totalPages: number;
}

export interface StaffApplicationDetail {
  applicationId: number;
  applicationNo: string;
  jobId: number;
  jobNo: string;
  jobTitle: string;
  jobSlug: string;
  jobStatus: string;
  deadlineUtc: string;
  candidateId: number;
  candidateName: string;
  status: string;
  source: string;
  appliedAtUtc: string;
  selectedAtUtc: string | null;
  updatedAtUtc: string | null;
  resume: ApplicationResume;
  profileSnapshot: ApplicationProfileSnapshot;
  jobRequirements: JobRequirementsSnapshot;
  actions: StaffApplicationActions;
}

export interface ApplicationNote {
  noteId: number;
  applicationId: number;
  authorUserId: string;
  authorName: string;
  body: string;
  createdAtUtc: string;
}

export interface ApplicationProblem {
  status: number;
  code: string;
  detail: string;
  errors: Readonly<Record<string, readonly string[]>>;
}

/** Normalizes failures from the auth interceptor or raw HttpTestingController errors. */
export function applicationProblem(error: unknown, fallback: string): ApplicationProblem {
  const problem = ApiProblem.fromHttpError(error);
  const details = Object.values(problem.errors).flat().join(' ').trim();
  return {
    status: problem.status,
    code: problem.code,
    detail: details || problem.detail || fallback,
    errors: problem.errors,
  };
}

export function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`;
}
