import type {
  AzureResourceItem,
  CallerCapabilities,
  CertificateItem,
  CertificatePolicyItem,
  CertificateRenewalItem,
  CertificateSettingsUpdateItem,
  DistributionTargetItem,
  DistributionTargetPolicyItem,
  DistributionTargetUpdateItem,
  DnsZoneGroup,
  EntraAppProxyApplicationItem,
  EntraAppRegistrationItem,
  EntraCredentialRegistrationRequest,
  EntraCredentialTargetItem,
  EntraCredentialUpdateRequest,
  GetSettingsResponse,
  NotificationTestChannel,
  NotificationTestResult,
  UpdateSettingsRequest,
  VersionInfo,
} from './types';

export class ApiError extends Error {
  constructor(
    message: string,
    public readonly status: number,
  ) {
    super(message);
    this.name = 'ApiError';
  }
}

async function readErrorMessage(response: Response): Promise<string> {
  try {
    const body = await response.json();

    // A bare JSON string is what an endpoint that returns BadRequest("reason") sends.
    if (typeof body === 'string' && body.trim()) {
      return body;
    }

    return body?.detail || body?.message || body?.title || `Request failed (HTTP ${response.status}).`;
  } catch {
    return `Request failed (HTTP ${response.status}).`;
  }
}

// Easy Auth's own session cookie authenticates every fetch call here — there is no MSAL/bearer
// token in this app (Phase 40 Part 1; see deploy/bot/modules/easy_auth.bicep's comment). A 401
// means there either is no session yet or it has expired, and the only way to get one is a real
// browser navigation to Easy Auth's login endpoint (a fetch can't complete that redirect chain).
// Guarded to at most once per browser tab session: an unconfigured deployment (no Easy Auth in
// front of it at all, an unsupported posture per SEC-01) 401s on every request regardless, and
// without this guard that would bounce the browser through /.auth/login/aad forever instead of
// showing the existing "request failed" error state.
const AUTH_REDIRECT_ATTEMPTED_KEY = 'acr-auth-redirect-attempted';

function redirectToSignIn(): void {
  try {
    if (sessionStorage.getItem(AUTH_REDIRECT_ATTEMPTED_KEY)) {
      return;
    }
    sessionStorage.setItem(AUTH_REDIRECT_ATTEMPTED_KEY, '1');
  } catch {
    // Storage unavailable (private browsing, etc.) — fall through and redirect anyway; worst
    // case is more than one redirect attempt, not a functional break.
  }

  const returnPath = window.location.pathname + window.location.search;
  window.location.href = `/.auth/login/aad?post_login_redirect_uri=${encodeURIComponent(returnPath)}`;
}

function clearAuthRedirectGuard(): void {
  try {
    sessionStorage.removeItem(AUTH_REDIRECT_ATTEMPTED_KEY);
  } catch {
    // Storage unavailable — nothing to clear.
  }
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(path, {
    ...init,
    headers: {
      Accept: 'application/json',
      ...(init?.body ? { 'Content-Type': 'application/json' } : {}),
      ...init?.headers,
    },
  });

  if (!response.ok) {
    if (response.status === 401) {
      redirectToSignIn();
    }
    throw new ApiError(await readErrorMessage(response), response.status);
  }

  clearAuthRedirectGuard();

  if (response.status === 204) {
    return undefined as T;
  }

  const text = await response.text();
  return (text ? JSON.parse(text) : undefined) as T;
}

/** POST/PUT that returns a 202 with a Location header to poll for completion. */
async function requestAsyncOperation(path: string, init: RequestInit): Promise<string> {
  const response = await fetch(path, {
    ...init,
    headers: {
      Accept: 'application/json',
      ...(init.body ? { 'Content-Type': 'application/json' } : {}),
      ...init.headers,
    },
  });

  if (response.status !== 202) {
    if (response.status === 401) {
      redirectToSignIn();
    }
    throw new ApiError(await readErrorMessage(response), response.status);
  }

  clearAuthRedirectGuard();

  const location = response.headers.get('Location') ?? response.headers.get('location');

  if (!location) {
    throw new ApiError('Server did not return an operation location to track.', response.status);
  }

  return location;
}

/** What the signed-in caller may see and do — call this before deciding which nav sections to
 * show or which view to land on, rather than inferring it from a 403 after the fact. */
export async function getMe(): Promise<CallerCapabilities> {
  return request<CallerCapabilities>('/api/me');
}

export async function getVersion(): Promise<VersionInfo> {
  return request<VersionInfo>('/api/version');
}

export async function getSettings(): Promise<GetSettingsResponse> {
  return request<GetSettingsResponse>('/api/settings');
}

export async function updateSettings(body: UpdateSettingsRequest): Promise<void> {
  await request<void>('/api/settings', { method: 'PUT', body: JSON.stringify(body) });
}

/** Sends one real test message through a saved webhook target, service desk target or e-mail group. */
export async function sendNotificationTest(channel: NotificationTestChannel, id?: string): Promise<NotificationTestResult> {
  return request<NotificationTestResult>('/api/notifications/test', { method: 'POST', body: JSON.stringify({ channel, id }) });
}

export async function getCertificates(): Promise<CertificateItem[]> {
  return request<CertificateItem[]>('/api/certificates');
}

/** Every Key Vault this bot fully manages certificates in — the home vault first, then any additionally configured managed vaults. Most deployments only ever have one. */
export async function getVaults(): Promise<string[]> {
  return request<string[]>('/api/vaults');
}

/** Azure resources of one target type the bot's identity can see — what it is able to distribute to. `platform` only matters for `virtual-machine` (`azure` or `arc`). */
export async function getAzureResources(type: string, platform?: string): Promise<AzureResourceItem[]> {
  const query = new URLSearchParams({ type });
  if (platform) {
    query.set('platform', platform);
  }
  return request<AzureResourceItem[]>(`/api/azure-resources?${query.toString()}`);
}

export async function getDnsZones(): Promise<DnsZoneGroup[]> {
  return request<DnsZoneGroup[]>('/api/dns-zones');
}

export async function getRenewals(): Promise<CertificateRenewalItem[]> {
  return request<CertificateRenewalItem[]>('/api/renewals');
}

export async function addCertificate(policy: CertificatePolicyItem): Promise<string> {
  return requestAsyncOperation('/api/certificates', { method: 'POST', body: JSON.stringify(policy) });
}

export async function renewCertificate(certificateName: string): Promise<string> {
  return requestAsyncOperation(`/api/certificates/${encodeURIComponent(certificateName)}/renew`, { method: 'POST' });
}

/** Re-pushes the certificate's currently issued version to its distribution targets, without
 * requesting a new one from the ACME CA — useful for retrying a distribution/RBAC fix without
 * spending an ACME issuance (and its rate limit). */
export async function redistributeCertificate(certificateName: string): Promise<string> {
  return requestAsyncOperation(`/api/certificates/${encodeURIComponent(certificateName)}/redistribute`, { method: 'POST' });
}

export async function revokeCertificate(certificateName: string): Promise<void> {
  await request<void>(`/api/certificates/${encodeURIComponent(certificateName)}/revoke`, { method: 'POST' });
}

/** Edits DNS provider/lifetime override/automatic-rotation on an already-issued certificate. No
 * re-issuance happens — a synchronous registry write, not a Durable orchestration. */
export async function updateCertificateSettings(certificateName: string, update: CertificateSettingsUpdateItem): Promise<CertificateItem> {
  return request<CertificateItem>(`/api/certificates/${encodeURIComponent(certificateName)}`, { method: 'PUT', body: JSON.stringify(update) });
}

/** Registering/editing/removing a distribution target is a synchronous registry write, not a
 * Durable orchestration — no waitForOperation polling needed here, unlike addCertificate. */
export async function getDistributionTargets(certificateName?: string): Promise<DistributionTargetItem[]> {
  const query = certificateName ? `?certificateName=${encodeURIComponent(certificateName)}` : '';
  return request<DistributionTargetItem[]>(`/api/distribution/targets${query}`);
}

export async function addDistributionTarget(target: DistributionTargetPolicyItem): Promise<DistributionTargetItem> {
  return request<DistributionTargetItem>('/api/distribution/targets', { method: 'POST', body: JSON.stringify(target) });
}

export async function updateDistributionTarget(
  certificateName: string,
  id: string,
  update: DistributionTargetUpdateItem,
): Promise<DistributionTargetItem> {
  return request<DistributionTargetItem>(
    `/api/distribution/targets/${encodeURIComponent(certificateName)}/${encodeURIComponent(id)}`,
    { method: 'PUT', body: JSON.stringify(update) },
  );
}

export async function deleteDistributionTarget(certificateName: string, id: string): Promise<void> {
  await request<void>(`/api/distribution/targets/${encodeURIComponent(certificateName)}/${encodeURIComponent(id)}`, { method: 'DELETE' });
}

/** Lists every application (App Registration) object in the tenant. */
export async function getAppRegistrations(): Promise<EntraAppRegistrationItem[]> {
  return request<EntraAppRegistrationItem[]>('/api/entra/app-registrations');
}

/** Lists every App Registration and Enterprise Application published via Microsoft Entra application proxy. */
export async function getAppProxyApplications(): Promise<EntraAppProxyApplicationItem[]> {
  return request<EntraAppProxyApplicationItem[]>('/api/entra/app-proxy-applications');
}

export async function getEntraCredentialTargets(objectId?: string): Promise<EntraCredentialTargetItem[]> {
  const query = objectId ? `?objectId=${encodeURIComponent(objectId)}` : '';
  return request<EntraCredentialTargetItem[]>(`/api/entra/credentials${query}`);
}

export async function addEntraCredentialTarget(target: EntraCredentialRegistrationRequest): Promise<EntraCredentialTargetItem> {
  return request<EntraCredentialTargetItem>('/api/entra/credentials', { method: 'POST', body: JSON.stringify(target) });
}

export async function updateEntraCredentialTarget(
  objectId: string,
  id: string,
  update: EntraCredentialUpdateRequest,
): Promise<EntraCredentialTargetItem> {
  return request<EntraCredentialTargetItem>(`/api/entra/credentials/${encodeURIComponent(objectId)}/${encodeURIComponent(id)}`, {
    method: 'PUT',
    body: JSON.stringify(update),
  });
}

export async function deleteEntraCredentialTarget(objectId: string, id: string): Promise<void> {
  await request<void>(`/api/entra/credentials/${encodeURIComponent(objectId)}/${encodeURIComponent(id)}`, { method: 'DELETE' });
}

/** Rotates a single Entra credential target's secret. Returns a Location to poll via waitForOperation. */
export async function rotateEntraCredential(objectId: string, id: string): Promise<string> {
  return requestAsyncOperation(`/api/entra/credentials/${encodeURIComponent(objectId)}/${encodeURIComponent(id)}/rotate`, { method: 'POST' });
}

/**
 * Polls a GET /api/operations/{instanceId} location (returned by addCertificate/renewCertificate)
 * until the Durable Functions orchestration completes. Resolves on success, throws on failure.
 */
export async function waitForOperation(location: string, options?: { intervalMs?: number; timeoutMs?: number }): Promise<void> {
  const intervalMs = options?.intervalMs ?? 2000;
  const timeoutMs = options?.timeoutMs ?? 180_000;
  const deadline = Date.now() + timeoutMs;

  while (true) {
    const response = await fetch(location, { headers: { Accept: 'application/json' } });

    if (response.status === 202) {
      if (Date.now() > deadline) {
        throw new ApiError('Timed out waiting for the operation to complete.', 504);
      }

      await new Promise((resolve) => setTimeout(resolve, intervalMs));
      continue;
    }

    if (!response.ok) {
      throw new ApiError(await readErrorMessage(response), response.status);
    }

    return;
  }
}
