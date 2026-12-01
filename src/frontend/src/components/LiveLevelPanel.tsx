import { useT } from '../i18n/translations'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import { VuMeterCanvas } from './VuMeterCanvas'

function toDbfsString(peak: number): string {
  if (peak <= 1e-4) return '-∞ dB'
  const db = 20 * Math.log10(peak)
  if (db <= -60) return '-∞ dB'
  return `${db >= 0 ? '+' : ''}${db.toFixed(1)} dB`
}

export function LiveLevelPanel() {
  const meters = useVoxDeckStore((s) => s.meters)
  const language = useVoxDeckStore((s) => s.settings.language)
  const micPassthroughEnabled = useVoxDeckStore((s) => s.settings.micPassthroughEnabled)
  const micMuted = useVoxDeckStore((s) => s.settings.micMuted)
  const soundboardMuted = useVoxDeckStore((s) => s.settings.soundboardMuted)
  const t = useT(language)

  const micStatusLabel = !micPassthroughEnabled
    ? language === 'en-US' ? 'Bypass' : '未混音'
    : micMuted
      ? language === 'en-US' ? 'Muted' : '静音'
      : meters.micPeak > 0.015
        ? language === 'en-US' ? 'Active' : '拾音中'
        : language === 'en-US' ? 'Idle' : '静默'

  return (
    <div className="w-[330px] xl:w-[385px] shrink-0 px-3 py-2 rounded-xl bg-elevated border border-subtle flex flex-col justify-center gap-1.5">
      {/* Row A: Playing Audio Level */}
      <div className="flex items-center gap-2.5">
        <div className="w-[74px] shrink-0 flex items-center justify-between text-[11px] font-semibold text-primary">
          <span className="truncate">{t.levelMusicLabel}</span>
          {soundboardMuted && <span className="text-[9px] text-rose-400">静</span>}
        </div>
        <div className="flex-1 flex items-center">
          <VuMeterCanvas
            peak={meters.soundboardPeak}
            rms={meters.soundboardRms}
            width={184}
            height={10}
          />
        </div>
        <span
          className={`w-[54px] shrink-0 text-right text-[10px] font-mono ${
            meters.soundboardPeak > 0.88
              ? 'text-rose-400 font-semibold'
              : meters.soundboardPeak > 0.02
                ? 'text-sky-400'
                : 'text-muted'
          }`}
        >
          {toDbfsString(meters.soundboardPeak)}
        </span>
      </div>

      {/* Row B: Real Mic Level */}
      <div className="flex items-center gap-2.5">
        <div className="w-[74px] shrink-0 flex items-center justify-between gap-1 text-[11px] font-semibold text-primary">
          <span className="truncate">{t.levelMicLabel}</span>
          <span
            className={`text-[9px] px-1 rounded ${
              !micPassthroughEnabled || micMuted
                ? 'bg-rose-500/15 text-rose-400'
                : meters.micPeak > 0.015
                  ? 'bg-sky-500/15 text-sky-400'
                  : 'text-muted'
            }`}
          >
            {micStatusLabel}
          </span>
        </div>
        <div className="flex-1 flex items-center">
          <VuMeterCanvas
            peak={meters.micPeak}
            rms={meters.micRms}
            width={184}
            height={10}
          />
        </div>
        <span
          className={`w-[54px] shrink-0 text-right text-[10px] font-mono ${
            meters.micPeak > 0.88
              ? 'text-rose-400 font-semibold'
              : meters.micPeak > 0.02
                ? 'text-orange-400'
                : 'text-muted'
          }`}
        >
          {toDbfsString(meters.micPeak)}
        </span>
      </div>

      {/* Shared dB Scale Markings */}
      <div className="flex items-center gap-2.5">
        <div className="w-[74px] shrink-0" />
        <div className="w-[184px] flex justify-between text-[9px] font-mono text-muted opacity-75 leading-none">
          <span>-48</span>
          <span>-36</span>
          <span>-24</span>
          <span>-12</span>
          <span>-6</span>
          <span>0dB</span>
        </div>
        <div className="w-[54px] shrink-0" />
      </div>
    </div>
  )
}
