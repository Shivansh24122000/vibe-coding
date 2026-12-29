export interface AuthUser {
  userId: string;
  displayName: string;
  roles: readonly string[];
}

export interface LoginResponse {
  accessToken: string;
  expiresIn: number;
  user: AuthUser;
}

export interface RefreshResponse {
  accessToken: string;
  expiresIn: number;
}

export interface AuthMe {
  userId: string;
  displayName: string;
  roles: readonly string[];
  permissions: readonly string[];
  scope: {
    candidateOnly: boolean;
    departmentId?: number | null;
  };
}

export interface ProblemDetailsPayload {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  code?: string;
  traceId?: string;
  errors?: Record<string, string[]>;
}
