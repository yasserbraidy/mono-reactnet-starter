import type { ReactNode } from 'react'

export type LedgerStatTone =
    'blue' | 'emerald' | 'rose' | 'amber' | 'violet' | 'cyan' | 'slate'

export type LedgerStatFormat = 'currency' | 'count' | 'percent'

export interface LedgerStatDelta {
    /** Percent change; sign decides the arrow. */
    value: number
    /** Which direction is "good" — drives green vs rose. */
    goodWhen: 'up' | 'down'
}

export interface LedgerStatCardProps {
    label: string
    /** Phone-only shorter label for the stacked layout (§2.2b) — used instead
     *  of `label` on <md when the full one is too long. */
    shortLabel?: string
    /** null = unknown / couldn't be converted → rendered as "—", never 0. */
    value: number | null
    currencyCode?: string
    format?: LedgerStatFormat
    tone: LedgerStatTone
    icon: ReactNode
    /** Pre-formatted text shown instead of a number (e.g. a date). */
    valueText?: string
    caption?: ReactNode
    delta?: LedgerStatDelta
    loading?: boolean
    /** (i) content — rich nodes allowed. */
    tooltip?: ReactNode
    /** Hide the card on phones when the stat is unavailable (decision G).
     *  Defaults to `value === null` once not loading. */
    isEmpty?: boolean
    /** Makes the whole card tappable (§2.2b) — pressed state + keyboard
     *  activation; the (i) never triggers it. */
    onPress?: () => void
}
