import { useRef } from 'react'
import { useT } from '../i18n/translations'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import { MeterScale, VuMeterCanvas, type MeterChannel } from './VuMeterCanvas'

const METER_W = 176

function MeterRow({
  label,
  badge,
  badgeTone,
  channel,
}: {
  label: string
  badge?: string
  badgeTone?: 'muted' | 'danger'
  channel: MeterChannel
}) {
  const readoutRef = useRef<HTMLSpanElement | null>(null)
  return (
    <div className="flex items-center gap-3">
      <div className="w-[78px] shrink-0 flex items-center gap-1.5 min-w-0">
        <span className="text-[11.5px] text-secondary truncate">{label}</span>
        {badge && (
          <span
            className={`text-[10px] leading-4 px-1 rounded shrink-0 ${
              badgeTone === 'danger' ? 'bg-danger-soft text-danger' : 'bg-[var(--bg-hover)] text-muted'
            }`}
          >
            {badge}
          </span>
        )}
      </div>
      <VuMeterCanvas channel={channel} width={METER_W} height={6} readoutRef={readoutRef} />
      <span
        ref={readoutRef}
        className="w-[38px] shrink-0 text-right text-[11px] tnum text-muted data-[level=live]:text-secondary data-[level=hot]:text-danger"
      >
        -∞
      </span>
    </div>
  )
}

/** Renders only when settings/labels change; the meters animate themselves. */
export function LiveLevelPanel() {
  const language = useVoxDeckStore((s) => s.settings.language)
  const micPassthroughEnabled = useVoxDeckStore((s) => s.settings.micPassthroughEnabled)
  const micMuted = useVoxDeckStore((s) => s.settings.micMuted)
  const soundboardMuted = useVoxDeckStore((s) => s.settings.soundboardMuted)
  const browserMixEnabled = useVoxDeckStore((s) => s.settings.browserMixEnabled)
  const browserIsOpen = useVoxDeckStore((s) => s.browserState.isOpen)
  const t = useT(language)

  const micBadge = !micPassthroughEnabled ? t.bypass : micMuted ? t.muted : undefined

  return (
    <div className="shrink-0 pl-4 flex flex-col justify-center gap-2 border-l border-subtle">
      <MeterRow
        label={t.levelSoundboard}
        channel="soundboard"
        badge={soundboardMuted ? t.muted : undefined}
        badgeTone="danger"
      />
      <MeterRow
        label={t.levelMic}
        channel="mic"
        badge={micBadge}
        badgeTone={micMuted ? 'danger' : 'muted'}
      />
      {browserIsOpen && (
        <MeterRow
          label={t.levelBrowser}
          channel="browser"
          badge={!browserMixEnabled ? t.localOnly : undefined}
          badgeTone="muted"
        />
      )}
      <div className="flex items-center gap-3">
        <div className="w-[78px] shrink-0" />
        <MeterScale width={METER_W} />
        <div className="w-[38px] shrink-0 text-right text-[10.5px] text-muted">dBFS</div>
      </div>
    </div>
  )
}
