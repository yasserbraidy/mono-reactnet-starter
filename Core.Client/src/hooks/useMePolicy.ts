import { useEffect } from 'react'
import useSWR from 'swr'
import { useSessionUser } from '@/store/authStore'
import { useScopeEpoch } from '@/auth/sessionLifecycle'
import {
    apiGetMyPolicy,
    CAPABILITY_NAMES,
} from '@/infrastructure/api/policyApi'
import type { CapabilityName, MePolicy } from '@/infrastructure/api/policyApi'
import { POLICY_FEATURES } from '@/configs/features.config'
import type { PolicyFeatureKey } from '@/configs/features.config'
import type { FeatureKey } from '@/configs/featureKeys'
import type { MfaChannelValue } from '@/domain/constants/mfaChannel.constant'
import { EMAIL_VERIFICATION_REQUIRED_EVENT } from '@/domain/constants/emailVerification.constant'

export const ME_POLICY_KEY = 'me-policy'

const ALL_OFF = Object.fromEntries(
    CAPABILITY_NAMES.map((name) => [name, false]),
) as Record<CapabilityName, boolean>

export interface MePolicyState {
    capabilities: Record<CapabilityName, boolean>
    mfaChannels: MfaChannelValue[]
    /** The channel being retired by the platform admin, with its deadline (S7 banner). */
    mfaChannelRetiring: MePolicy['mfaChannelRetiring']
    /** S9: the user must verify their email before anything else (route to /verify-email). */
    mustVerifyEmail: boolean
    /** Feature-registry keys usable by the caller in the session organisation. */
    features: string[]
    /** True for a platform admin who must finish the first-run setup wizard (route to /setup). */
    setupRequired: boolean
    /** True when the feature is on at platform, organisation and membership level (fail closed). */
    isFeatureEnabled: (key: FeatureKey) => boolean
    /** Re-reads the policy now (e.g. right after the email was verified). */
    refresh: () => Promise<unknown>
    /** True only once a policy has actually been received for this session + workspace. */
    isReady: boolean
    isLoading: boolean
    isEnabled: (name: CapabilityName) => boolean
    /** The nine formerly static flags, answered from the policy (see `POLICY_FEATURES`). */
    isFeatureAvailable: (key: PolicyFeatureKey) => boolean
}

/**
 * What the signed-in user can use right now. Fetched once per session and workspace (the key carries
 * the user, the session workspace and the session-scope epoch, so a sign-in or workspace switch
 * refetches) and revalidated on window focus. While loading or on error everything policy-gated is
 * reported as NOT available — fail closed, so no option flashes that would 403. Totp and in-app
 * items must not wait for it. It is a hint; the API gate is the truth.
 *
 * Nothing is fetched while a forced credential or password change is pending: the API answers 403,
 * and clearing the flag changes none of the key parts, so that error would stick until a reload.
 */
export function useMePolicy(): MePolicyState {
    const signedIn = useSessionUser((state) => state.session.signedIn)
    const userId = useSessionUser((state) => state.user.userId)
    const workspaceId = useSessionUser((state) => state.user.workspaceId)
    const changePending = useSessionUser(
        (state) =>
            state.user.mustChangeCredentials === true ||
            state.user.mustChangePassword === true,
    )
    const epoch = useScopeEpoch()

    const { data, isLoading, mutate } = useSWR<MePolicy | null>(
        signedIn && userId && !changePending
            ? [ME_POLICY_KEY, userId, workspaceId ?? null, epoch]
            : null,
        () => apiGetMyPolicy(),
        {
            revalidateOnFocus: true,
            revalidateIfStale: false,
            shouldRetryOnError: false,
        },
    )

    // Any call refused by the S9 sign-in gate fires this event: re-read the policy, whose
    // mustVerifyEmail then moves the user to the verification screen.
    useEffect(() => {
        const onRequired = () => void mutate()
        window.addEventListener(EMAIL_VERIFICATION_REQUIRED_EVENT, onRequired)
        return () =>
            window.removeEventListener(
                EMAIL_VERIFICATION_REQUIRED_EVENT,
                onRequired,
            )
    }, [mutate])

    const capabilities = data?.capabilities ?? ALL_OFF
    const mfaChannels = data?.mfaChannels ?? []

    const features = data?.features ?? []

    const isFeatureAvailable = (key: PolicyFeatureKey): boolean => {
        const rule = POLICY_FEATURES[key]
        if ('mfaChannel' in rule) return mfaChannels.includes(rule.mfaChannel)
        return capabilities[rule.capability]
    }

    return {
        capabilities,
        mfaChannels,
        mfaChannelRetiring: data?.mfaChannelRetiring ?? null,
        mustVerifyEmail: data?.mustVerifyEmail === true,
        features,
        setupRequired: data?.setupRequired === true,
        isFeatureEnabled: (key) => features.includes(key),
        refresh: () => mutate(),
        isReady: data != null,
        isLoading,
        isEnabled: (name) => capabilities[name],
        isFeatureAvailable,
    }
}
