import { HttpStatusCodeError } from '../core/src/http-status-code-error';

export interface OfflineAccessApplication {
  clientId: string;
  clientName: string;
}

export async function listOfflineAccessAsync(): Promise<OfflineAccessApplication[]> {
  const response = await fetch('/api/v1/offline-access', { credentials: 'include' });
  if (!response.ok) {
    throw new HttpStatusCodeError(response.status, response.statusText);
  }
  return await response.json() as OfflineAccessApplication[];
}

export async function revokeOfflineAccessAsync(clientId: string): Promise<void> {
  const query = new URLSearchParams({ clientId });
  const response = await fetch(`/api/v1/offline-access?${query}`, {
    method: 'DELETE',
    credentials: 'include',
    headers: { 'X-OAuth2-Action': '1' },
  });
  if (!response.ok) {
    throw new HttpStatusCodeError(response.status, response.statusText);
  }
}
