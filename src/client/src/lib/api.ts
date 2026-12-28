// Tiny fetch wrapper for the REST API. Errors surface the server's { error } message.

export class ApiError extends Error {
  status: number
  constructor(status: number, message: string) {
    super(message)
    this.status = status
  }
}

/** Sent on window when the server no longer accepts this browser's admin sign-in. */
export const ADMIN_SIGNED_OUT = 'admin-signed-out'

export async function api<T>(path: string, init?: RequestInit & { json?: unknown }): Promise<T> {
  const { json, ...rest } = init ?? {}
  const res = await fetch(path, {
    credentials: 'same-origin',
    ...rest,
    headers: { ...(json !== undefined ? { 'content-type': 'application/json' } : {}), ...rest.headers },
    body: json !== undefined ? JSON.stringify(json) : rest.body,
  })
  if (res.status === 204) return undefined as T
  const text = await res.text()
  const data = text ? JSON.parse(text) : undefined
  if (!res.ok) {
    if (res.status === 401 && path.startsWith('/api/admin/')) window.dispatchEvent(new Event(ADMIN_SIGNED_OUT))
    const message =
      (data && typeof data === 'object' && 'error' in data && String(data.error)) ||
      (res.status === 429 ? 'Too many tries — wait a minute and try again.' : `Something went wrong (${res.status}).`)
    throw new ApiError(res.status, message)
  }
  return data as T
}
