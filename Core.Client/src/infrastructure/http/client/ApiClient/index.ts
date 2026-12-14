import { NetworkError, ParseError, UnauthorizedError } from '@/core/errors'
import ApiResponse from '@/core/interfaces/ApiResponse'
import ApiClient from '@/core/interfaces/ApiClient'
import TokenProvider from '@/core/interfaces/TokenProvider'
import { throwMappedApiError } from '../HandleResponse'
import { applyRefreshedScopeClaims, classifyToken } from '@/auth/sessionScope'
import { getScopeEpoch } from '@/auth/sessionLifecycle'
import { isScopeReloadPending, requestScopeReload } from '@/auth/scopeReload'
import endpointConfig from '@/configs/endpoint.config'

/**
 * Result of a raw/binary GET (CSV export, file download, ...) — deliberately
 * NOT an ApiResponse<T>, since the body is never JSON and there is no
 * `payload`/`message` envelope to unwrap.
 */
export interface BlobResult {
    blob: Blob
    filename: string | null
}

/** Thrown when a GET or blob response issued under a previous session scope
 *  resolves AFTER a refresh transitioned the session (workspace switch /
 *  authority demotion minted into the new token). The payload is old-scope
 *  data — applying it would repopulate caches and page state that the
 *  transition just cleared, so the caller gets an error instead. Feature
 *  catch-blocks surface it like any failed request; a retry re-reads under
 *  the new scope. Only GET/blob requests are fenced: a mutation's success
 *  response is the authoritative echo of a write that already landed —
 *  suppressing it would invite duplicate retries. */
export class StaleScopeError extends Error {
    constructor(message = 'Response arrived after the session scope changed') {
        super(message)
        this.name = 'StaleScopeError'
        Object.setPrototypeOf(this, new.target.prototype)
    }
}

/** Thrown when a NON-GET request got a 401 and the refresh it waited on
 *  transitioned the session (workspace / authority / identity). The
 *  request is NOT replayed: an old-scope write landing in the new scope
 *  is worse than surfacing an error. Deliberately does NOT call
 *  tokenProvider.onUnauthorized() — the new session is alive, only this
 *  request is unsafe. And the message makes no claim about whether the
 *  original attempt saved anything — the caller must check. */
export class ScopeChangedError extends Error {
    constructor(
        message = 'Your session changed before this request could be retried. It was not sent again. Check and try again.',
    ) {
        super(message)
        this.name = 'ScopeChangedError'
        Object.setPrototypeOf(this, new.target.prototype)
    }
}

/**
 * Session-workspace events the HTTP client detects but cannot surface itself
 * (no UI imports allowed in this layer). React code — AuthProvider, the
 * workspace switcher — subscribes via {@link onWorkspaceSessionEvent}.
 */
export type WorkspaceSessionEvent =
    | {
          /** A request 401'd with Auth.WorkspaceAccessRevoked and the
           * automatic refresh landed the session in a different workspace. */
          type: 'workspace-access-revoked'
          previousWorkspaceId: string | null
          newWorkspaceId: string
      }
    | {
          /** The refresh itself failed with Auth.NoUsableWorkspace — the
           * user has no active membership left. */
          type: 'no-usable-workspace'
      }
    | {
          /** A workspace was created/joined/left — anything holding a
           * cached membership list should refetch. */
          type: 'workspace-memberships-changed'
      }

type WorkspaceSessionListener = (event: WorkspaceSessionEvent) => void

const workspaceSessionListeners = new Set<WorkspaceSessionListener>()

export function onWorkspaceSessionEvent(
    listener: WorkspaceSessionListener,
): () => void {
    workspaceSessionListeners.add(listener)
    return () => {
        workspaceSessionListeners.delete(listener)
    }
}

export function emitWorkspaceSessionEvent(event: WorkspaceSessionEvent): void {
    workspaceSessionListeners.forEach((listener) => listener(event))
}

/**
 * Pre-auth endpoints: a 401 from these is the response itself — bad
 * credentials, an invalid/expired MFA challenge — never an expired session.
 * They must NOT trigger refresh-and-retry or the global unauthorized
 * redirect; the error goes straight back to the caller.
 */
const PUBLIC_AUTH_ENDPOINTS = new Set<string>([
    endpointConfig.signIn,
    endpointConfig.signUp,
    endpointConfig.forgotPassword,
    endpointConfig.resetPassword,
    endpointConfig.mfaSendCode,
    endpointConfig.mfaVerify,
])

/** Pulls the filename out of a `Content-Disposition: attachment;
 * filename="foo.csv"` header (also handles the filename*= RFC 5987 form).
 * Returns null when the header is absent or unparseable. */
function extractFilename(contentDisposition: string | null): string | null {
    if (!contentDisposition) return null
    const utf8Match = /filename\*=(?:UTF-8''|utf-8''|)([^;]+)/i.exec(
        contentDisposition,
    )
    if (utf8Match?.[1]) {
        try {
            return decodeURIComponent(utf8Match[1].trim().replace(/^"|"$/g, ''))
        } catch {
            // fall through to the plain filename= match below
        }
    }
    const plainMatch = /filename="?([^";]+)"?/i.exec(contentDisposition)
    return plainMatch?.[1]?.trim() ?? null
}

/**
 * The ONE class that talks to the backend.
 * Every service in the application must use this — never raw fetch().
 */
export class Api implements ApiClient {
    private readonly baseUrl: string
    private readonly language: 'ar' | 'en'
    private readonly tokenProvider: TokenProvider
    private readonly refreshEndpoint: string

    /**
     * Concurrent 401s must share one refresh attempt — the backend's refresh
     * tokens are single-use and treats a second use of an already-consumed
     * token as a stolen-token signal, revoking every session for that user.
     * This field is the dedupe: every caller awaits the same in-flight
     * promise instead of firing its own /auth/refresh.
     */
    private refreshPromise: Promise<string | null> | null = null

    constructor(
        baseUrl: string,
        tokenProvider: TokenProvider,
        language: 'ar' | 'en' = 'en',
        refreshEndpoint = '/auth/refresh',
    ) {
        this.baseUrl = baseUrl.replace(/\/$/, '')
        this.tokenProvider = tokenProvider
        this.language = language
        this.refreshEndpoint = refreshEndpoint
    }

    private buildHeaders(
        extra?: Record<string, string>,
    ): Record<string, string> {
        const token = this.tokenProvider.getToken()
        const defaults: Record<string, string> = {
            Accept: 'application/json',
            'Content-Type': 'application/json',
            'Accept-Language': this.language,
        }
        if (token) defaults['Authorization'] = `Bearer ${token}`
        return { ...defaults, ...extra }
    }

    private async parseResponse<T>(
        response: Response,
    ): Promise<ApiResponse<T>> {
        if (response.status === 204) {
            return { status: response.status, payload: null }
        }

        let body: unknown
        try {
            body = await response.json()
        } catch {
            // The rate limiter rejects with an empty 429 body; keep the
            // status so handleResponse maps it to TooManyRequestsError
            // instead of collapsing it into a parse failure.
            if (response.status === 429) {
                return { status: response.status, payload: null }
            }
            throw new ParseError(
                `Server returned non-JSON response (${response.status})`,
            )
        }

        return {
            status: response.status,
            payload: this.extractData<T>(body),
            message: this.extractMessage(body),
            ...(this.extractErrors(body) && {
                errors: this.extractErrors(body),
            }),
            ...(this.extractCode(body) !== undefined && {
                code: this.extractCode(body),
            }),
        }
    }

    private extractData<T>(body: unknown): T | null {
        if (body === null || body === undefined) return null
        if (typeof body === 'object' && body !== null) {
            if ('payload' in body)
                return (body as Record<string, unknown>)['payload'] as T
            if ('data' in body)
                return (body as Record<string, unknown>)['data'] as T
            if ('result' in body)
                return (body as Record<string, unknown>)['result'] as T
        }
        return body as T
    }

    private extractMessage(body: unknown): string | undefined {
        if (typeof body === 'object' && body !== null) {
            const b = body as Record<string, unknown>
            return (b['message'] ?? b['title'] ?? b['error']) as
                string | undefined
        }
        return undefined
    }

    private extractErrors(body: unknown): Record<string, string[]> | undefined {
        if (typeof body === 'object' && body !== null) {
            const b = body as Record<string, unknown>
            if ('errors' in b && typeof b['errors'] === 'object') {
                return b['errors'] as Record<string, string[]>
            }
        }
        return undefined
    }

    private extractCode(body: unknown): string | null | undefined {
        if (typeof body === 'object' && body !== null) {
            const b = body as Record<string, unknown>
            if ('code' in b) return b['code'] as string | null
        }
        return undefined
    }

    private async execute<T>(
        method: string,
        endPoint: string,
        headers: Record<string, string>,
        body?: BodyInit,
        isRetry = false,
    ): Promise<ApiResponse<T>> {
        // A scope/identity reload is already ordered — the session context
        // this request was built in is dead and the page is about to
        // unload. A NEW write fired now would land in the new session as an
        // old-scope mutation. GETs may proceed: read-only, and the reload
        // flushes anyway. Auth paths are exempt so refresh/sign-in/sign-out/
        // MFA can still recover the session if navigation is interrupted.
        const isAuthPath =
            endPoint === this.refreshEndpoint ||
            endPoint === endpointConfig.signIn ||
            endPoint === endpointConfig.signOut ||
            endPoint === endpointConfig.mfaSendCode ||
            endPoint === endpointConfig.mfaVerify
        if (method !== 'GET' && !isAuthPath && isScopeReloadPending()) {
            throw new ScopeChangedError()
        }
        const scopeEpoch = getScopeEpoch()
        const url = `${this.baseUrl}${endPoint}`
        let response: Response
        try {
            // credentials: 'include' is required on every request — it's what
            // lets the browser send/receive the HttpOnly refresh-token cookie.
            response = await fetch(url, {
                method,
                headers,
                body,
                credentials: 'include',
            })
        } catch (err) {
            throw new NetworkError(
                err instanceof Error ? err.message : 'Network request failed',
            )
        }

        // A rejected login is the response itself, not an expired session:
        // refreshing here would invoke the global unauthorized redirect and
        // remount the form before its failure message can render.
        const shouldAttemptRefresh =
            response.status === 401 &&
            !isRetry &&
            endPoint !== this.refreshEndpoint &&
            !PUBLIC_AUTH_ENDPOINTS.has(endPoint)

        if (shouldAttemptRefresh) {
            // If the token we SENT is stale relative to the provider, a
            // refresh already rotated it. Classify the live token BEFORE
            // reusing it — replaying an old-scope request under a rotated
            // scope must never happen.
            const liveToken = this.tokenProvider.getToken()
            if (
                liveToken &&
                headers['Authorization'] !== `Bearer ${liveToken}`
            ) {
                const reuseKind = classifyToken(liveToken)
                if (reuseKind === 'scope' || reuseKind === 'identity') {
                    applyRefreshedScopeClaims(liveToken)
                    requestScopeReload({
                        onUnauthorized: () =>
                            this.tokenProvider.onUnauthorized(),
                    })
                    throw method === 'GET'
                        ? new StaleScopeError()
                        : new ScopeChangedError()
                }
                // 'none'/'drift' — same session scope. A boundary that
                // already passed still fences the replay.
                if (getScopeEpoch() !== scopeEpoch) {
                    throw method === 'GET'
                        ? new StaleScopeError()
                        : new ScopeChangedError()
                }
                return this.execute<T>(
                    method,
                    endPoint,
                    { ...headers, Authorization: `Bearer ${liveToken}` },
                    body,
                    true,
                )
            }
            const newToken = await this.refreshAccessToken()
            if (newToken) {
                if (getScopeEpoch() !== scopeEpoch) {
                    // A sign-in/out or a refresh-minted scope/authority/
                    // identity change crossed while we waited — never
                    // auto-replay across the boundary. Reads get the scoped
                    // stale-response error; everything else gets an error
                    // that does NOT claim the write didn't land.
                    throw method === 'GET'
                        ? new StaleScopeError()
                        : new ScopeChangedError()
                }
                // Same scope: replay once exactly as before — same body and
                // ALL original headers (Idempotency-Key included), only the
                // token swapped.
                const retryHeaders = {
                    ...headers,
                    Authorization: `Bearer ${newToken}`,
                }
                return this.execute<T>(
                    method,
                    endPoint,
                    retryHeaders,
                    body,
                    true,
                )
            }
            // Refresh failed — the session is dead. Fall through and let the
            // original 401 flow through parseResponse as usual.
        }

        const parsed = await this.parseResponse<T>(response)
        // A retry only ever happens while the epoch is unchanged — the
        // branch above throws otherwise — so a retry's own response can't
        // be stale here. Only a NON-retried response can arrive late.
        if (
            method === 'GET' &&
            endPoint !== this.refreshEndpoint &&
            getScopeEpoch() !== scopeEpoch
        ) {
            throw new StaleScopeError()
        }
        return parsed
    }

    /**
     * One shared in-flight refresh promise — see refreshPromise's doc comment.
     * Public so every caller (the 401-retry path below, and AuthProvider's
     * boot-time silent refresh) shares this exact dedupe. Never call the raw
     * refresh endpoint independently — that's how two concurrent refreshes
     * happen and the backend revokes the whole session.
     */
    refreshAccessToken(): Promise<string | null> {
        if (!this.refreshPromise) {
            this.refreshPromise = this.doRefresh().finally(() => {
                this.refreshPromise = null
            })
        }
        return this.refreshPromise
    }

    private async doRefresh(): Promise<string | null> {
        try {
            // The backend's command binding rejects a truly empty body — send
            // `{}` even though refresh has nothing else to say (the cookie
            // does the real work).
            const response = await this.post<{ accessToken: string }>(
                this.refreshEndpoint,
                {},
            )
            const accessToken = response.payload?.accessToken
            if (
                accessToken &&
                response.status >= 200 &&
                response.status < 300
            ) {
                // Classify the new token's claims against the live session.
                // On 'scope'/'identity' the transition happens INSIDE this
                // call — emit 'workspace-changed' (epoch bump + synchronous
                // cache drops) then setUser — before storing the token, so
                // no waiter can retry under the old scope.
                const scopeKind = applyRefreshedScopeClaims(accessToken)
                this.tokenProvider.setToken(accessToken)
                // A silently-changed scope can't leave mounted page state
                // alive — order exactly one reload AFTER the transition is
                // stored.
                if (scopeKind === 'scope' || scopeKind === 'identity') {
                    requestScopeReload({
                        onUnauthorized: () =>
                            this.tokenProvider.onUnauthorized(),
                    })
                }
                return accessToken
            }
            if (
                response.status === 401 &&
                response.code === 'Auth.NoUsableWorkspace'
            ) {
                // Distinct from a plain dead session: React code explains the
                // forced sign-out ("no longer a member of any workspace").
                emitWorkspaceSessionEvent({ type: 'no-usable-workspace' })
            }
        } catch {
            // network/parse failure during refresh — treated as a failed refresh below
        }
        this.tokenProvider.onUnauthorized()
        return null
    }

    async get<T = unknown>(
        endPoint: string,
        headers?: Record<string, string>,
    ): Promise<ApiResponse<T>> {
        return this.execute<T>('GET', endPoint, this.buildHeaders(headers))
    }

    async getBlob(
        endPoint: string,
        headers?: Record<string, string>,
    ): Promise<BlobResult> {
        return this.executeBlob(endPoint, this.buildHeaders(headers))
    }

    /** Blob counterpart of `execute` — same auth/credentials/401-refresh-
     *  retry handling, but the response body is never JSON so it can't reuse
     *  `parseResponse`. */
    private async executeBlob(
        endPoint: string,
        headers: Record<string, string>,
        isRetry = false,
    ): Promise<BlobResult> {
        const scopeEpoch = getScopeEpoch()
        const url = `${this.baseUrl}${endPoint}`
        let response: Response
        try {
            response = await fetch(url, {
                method: 'GET',
                headers,
                credentials: 'include',
            })
        } catch (err) {
            throw new NetworkError(
                err instanceof Error ? err.message : 'Network request failed',
            )
        }

        const shouldAttemptRefresh = response.status === 401 && !isRetry
        if (shouldAttemptRefresh) {
            // Same rule as execute(): an already-rotated provider token is
            // classified BEFORE reuse — blob requests are GETs, so a crossed
            // boundary is a StaleScopeError, never a replay.
            const liveToken = this.tokenProvider.getToken()
            if (
                liveToken &&
                headers['Authorization'] !== `Bearer ${liveToken}`
            ) {
                const reuseKind = classifyToken(liveToken)
                if (reuseKind === 'scope' || reuseKind === 'identity') {
                    applyRefreshedScopeClaims(liveToken)
                    requestScopeReload({
                        onUnauthorized: () =>
                            this.tokenProvider.onUnauthorized(),
                    })
                    throw new StaleScopeError()
                }
                if (getScopeEpoch() !== scopeEpoch) {
                    throw new StaleScopeError()
                }
                return this.executeBlob(
                    endPoint,
                    { ...headers, Authorization: `Bearer ${liveToken}` },
                    true,
                )
            }
            const newToken = await this.refreshAccessToken()
            if (newToken) {
                if (getScopeEpoch() !== scopeEpoch) {
                    throw new StaleScopeError()
                }
                const retryHeaders = {
                    ...headers,
                    Authorization: `Bearer ${newToken}`,
                }
                return this.executeBlob(endPoint, retryHeaders, true)
            }
        }

        if (response.status === 401) {
            this.tokenProvider.onUnauthorized()
            throw new UnauthorizedError()
        }

        if (!response.ok) {
            // Error responses are still JSON-enveloped even though a success
            // response here is raw binary — parse a real message/code when
            // available, else fall back to the status mapping.
            let message: string | undefined
            let errors: Record<string, string[]> | undefined
            let code: string | null | undefined
            try {
                const body: unknown = await response.json()
                message = this.extractMessage(body)
                errors = this.extractErrors(body)
                code = this.extractCode(body)
            } catch {
                // response wasn't JSON — no message to extract
            }
            throwMappedApiError(response.status, message, errors, code)
        }

        if (getScopeEpoch() !== scopeEpoch) throw new StaleScopeError()

        // The blob body can take real time to stream — a boundary may land
        // mid-download, so the epoch is checked AGAIN after the read.
        const blob = await response.blob()
        if (getScopeEpoch() !== scopeEpoch) throw new StaleScopeError()

        return {
            blob,
            filename: extractFilename(
                response.headers.get('Content-Disposition'),
            ),
        }
    }

    async post<T = unknown>(
        endPoint: string,
        body?: unknown,
        headers?: Record<string, string>,
    ): Promise<ApiResponse<T>> {
        return this.execute<T>(
            'POST',
            endPoint,
            this.buildHeaders(headers),
            JSON.stringify(body),
        )
    }

    async put<T = unknown>(
        endPoint: string,
        body?: unknown,
        headers?: Record<string, string>,
    ): Promise<ApiResponse<T>> {
        return this.execute<T>(
            'PUT',
            endPoint,
            this.buildHeaders(headers),
            JSON.stringify(body),
        )
    }

    async patch<T = unknown>(
        endPoint: string,
        body?: unknown,
        headers?: Record<string, string>,
    ): Promise<ApiResponse<T>> {
        return this.execute<T>(
            'PATCH',
            endPoint,
            this.buildHeaders(headers),
            JSON.stringify(body),
        )
    }

    async del<T = unknown>(
        endPoint: string,
        headers?: Record<string, string>,
    ): Promise<ApiResponse<T>> {
        return this.execute<T>('DELETE', endPoint, this.buildHeaders(headers))
    }

    async sendFormData<T = unknown>(
        method: 'POST' | 'PUT' | 'PATCH',
        endPoint: string,
        formData: FormData,
        headers?: Record<string, string>,
    ): Promise<ApiResponse<T>> {
        const h = this.buildHeaders(headers)
        delete h['Content-Type']
        return this.execute<T>(method, endPoint, h, formData)
    }

    async sendUrlEncoded<T = unknown>(
        method: 'POST' | 'PUT' | 'PATCH',
        endPoint: string,
        data: Record<string, string | number | boolean>,
        headers?: Record<string, string>,
    ): Promise<ApiResponse<T>> {
        const encoded = new URLSearchParams(
            Object.entries(data).map(([k, v]) => [k, String(v)]),
        ).toString()
        return this.execute<T>(
            method,
            endPoint,
            this.buildHeaders({
                ...headers,
                'Content-Type': 'application/x-www-form-urlencoded',
            }),
            encoded,
        )
    }

    async all<T = unknown>(
        requests: Promise<ApiResponse<T>>[],
    ): Promise<ApiResponse<T>[]> {
        return Promise.all(requests)
    }
}
