import { Headphones, Mic, MicOff, Pause, Play, Radio, Square, Volume2, VolumeX } from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import { formatSec } from './SoundPadCard'
import { VuMeterCanvas } from './VuMeterCanvas'

function VirtualOutMeter() {
  const peak = useVoxDeckStore((s) => s.meters.virtualOutPeak)
  const rms = useVoxDeckStore((s) => s.meters.virtualOutRms)
  return <VuMeterCanvas peak={peak} rms={rms} width={88} height={8} />
}

function MonitorMeter() {
  const peak = useVoxDeckStore((s) => s.meters.monitorPeak)
  const rms = useVoxDeckStore((s) => s.meters.monitorRms)
  return <VuMeterCanvas peak={peak} rms={rms} width={66} height={8} />
}

function RealMicMeter() {
  const peak = useVoxDeckStore((s) => s.meters.micPeak)
  const rms = useVoxDeckStore((s) => s.meters.micRms)
  return <VuMeterCanvas peak={peak} rms={rms} width={76} height={8} />
}

export function MixerDock() {
  const settings = useVoxDeckStore((s) => s.settings)
  const activeVoices = useVoxDeckStore((s) => s.activeVoices)
  const updateSettings = useVoxDeckStore((s) => s.updateSettings)
  const stopAll = useVoxDeckStore((s) => s.stopAll)
  const t = useT(settings.language)

  const primaryVoice = activeVoices[activeVoices.length - 1]
  const voiceSpan = primaryVoice
    ? Math.max(0.05, primaryVoice.trimEndSec - primaryVoice.trimStartSec)
    : 1
  const voiceProgress = primaryVoice
    ? Math.max(0, Math.min(100, ((primaryVoice.positionSec - primaryVoice.trimStartSec) / voiceSpan) * 100))
    : 0

  return (
    <footer className="h-[78px] px-4 border-t border-subtle bg-surface flex items-center justify-between gap-4 shrink-0 select-none">
      {/* Left: Transport + Panic STOP ALL */}
      <div className="flex items-center gap-3 min-w-[240px] max-w-[320px] flex-1">
        <button
          type="button"
          onClick={() => void stopAll()}
          className={`px-3.5 py-2 rounded-xl text-xs font-bold flex items-center gap-2 shrink-0 transition-all cursor-pointer ${
            activeVoices.length > 0
              ? 'bg-rose-600 hover:bg-rose-500 text-white shadow-md shadow-rose-600/25'
              : 'bg-rose-500/12 border border-rose-500/30 text-rose-400 hover:bg-rose-500/20'
          }`}
        >
          <Square className="w-3.5 h-3.5 fill-current" />
          <span>{t.stopAll}</span>
        </button>

        {primaryVoice ? (
          <div className="flex-1 min-w-0 space-y-1">
            <div className="flex items-center justify-between gap-2">
              <div className="flex items-center gap-1.5 min-w-0">
                <button
                  type="button"
                  onClick={() => void api.pauseToggle(primaryVoice.voiceId)}
                  className="p-1 rounded-md bg-elevated hover-surface text-primary cursor-pointer"
                >
                  {primaryVoice.isPaused ? (
                    <Play className="w-3 h-3 fill-current" />
                  ) : (
                    <Pause className="w-3 h-3 fill-current" />
                  )}
                </button>
                <span className="text-xs font-medium text-primary truncate">
                  {primaryVoice.name}
                  {activeVoices.length > 1 ? ` (+${activeVoices.length - 1})` : ''}
                </span>
              </div>
              <span className="text-[11px] font-mono text-muted shrink-0">
                {formatSec(primaryVoice.positionSec)} / {formatSec(primaryVoice.trimEndSec)}
              </span>
            </div>

            <div
              onClick={(e) => {
                const rect = e.currentTarget.getBoundingClientRect()
                const ratio = Math.max(0, Math.min(1, (e.clientX - rect.left) / rect.width))
                const targetSec = primaryVoice.trimStartSec + ratio * voiceSpan
                void api.seekVoice(primaryVoice.voiceId, targetSec)
              }}
              className="h-1.5 rounded-full bg-elevated overflow-hidden cursor-pointer"
            >
              <div
                className="h-full rounded-full transition-all duration-75"
                style={{ width: `${voiceProgress}%`, backgroundColor: primaryVoice.color }}
              />
            </div>
          </div>
        ) : (
          <div className="text-xs text-muted truncate">
            空闲 · 热键 <span className="font-mono text-secondary">{settings.stopAllHotkey || '未设置'}</span>
          </div>
        )}
      </div>

      {/* Right: 3 Clean Channel Strips */}
      <div className="flex items-center gap-2.5 overflow-x-auto">
        {/* Strip 1: Virtual Mic Output */}
        <div className="px-3 py-1.5 rounded-xl bg-elevated border border-subtle flex flex-col gap-1 min-w-[198px]">
          <div className="flex items-center justify-between gap-2">
            <span className="text-[11px] font-semibold text-primary flex items-center gap-1.5">
              <Radio className="w-3.5 h-3.5 text-orange-400" />
              <span>{t.micOutChannel}</span>
            </span>
            <VirtualOutMeter />
          </div>

          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={() => void updateSettings({ soundboardMuted: !settings.soundboardMuted }, true)}
              className={`p-1 rounded-md cursor-pointer ${
                settings.soundboardMuted
                  ? 'bg-rose-500/20 text-rose-400'
                  : 'text-secondary hover:text-primary'
              }`}
            >
              {settings.soundboardMuted ? <VolumeX className="w-3.5 h-3.5" /> : <Volume2 className="w-3.5 h-3.5" />}
            </button>
            <input
              type="range"
              min={0}
              max={1.5}
              step={0.02}
              value={settings.virtualOutputVolume}
              onChange={(e) => void updateSettings({ virtualOutputVolume: Number(e.target.value) })}
              className="flex-1 studio-slider"
            />
            <span className="text-[10px] font-mono text-muted w-8 text-right">
              {Math.round(settings.virtualOutputVolume * 100)}%
            </span>
          </div>
        </div>

        {/* Strip 2: Local Monitor (No Mic Echo) */}
        <div className="px-3 py-1.5 rounded-xl bg-elevated border border-subtle flex flex-col gap-1 min-w-[202px]">
          <div className="flex items-center justify-between gap-2">
            <span className="text-[11px] font-semibold text-primary flex items-center gap-1.5">
              <Headphones className="w-3.5 h-3.5 text-sky-400" />
              <span>{t.monitorChannel}</span>
              <span className="text-[9px] px-1 py-0.2 rounded bg-sky-500/12 text-sky-400">
                {t.noSelfEcho}
              </span>
            </span>
            <MonitorMeter />
          </div>

          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={() => void updateSettings({ monitorEnabled: !settings.monitorEnabled }, true)}
              className={`p-1 rounded-md cursor-pointer ${
                !settings.monitorEnabled
                  ? 'bg-rose-500/20 text-rose-400'
                  : 'text-secondary hover:text-primary'
              }`}
            >
              {settings.monitorEnabled ? <Volume2 className="w-3.5 h-3.5" /> : <VolumeX className="w-3.5 h-3.5" />}
            </button>
            <input
              type="range"
              min={0}
              max={1.5}
              step={0.02}
              value={settings.monitorVolume}
              onChange={(e) => void updateSettings({ monitorVolume: Number(e.target.value) })}
              className="flex-1 studio-slider"
            />
            <span className="text-[10px] font-mono text-muted w-8 text-right">
              {Math.round(settings.monitorVolume * 100)}%
            </span>
          </div>
        </div>

        {/* Strip 3: Real Mic Passthrough Mix */}
        <div className="px-3 py-1.5 rounded-xl bg-elevated border border-subtle flex flex-col gap-1 min-w-[224px]">
          <div className="flex items-center justify-between gap-2">
            <div className="flex items-center gap-1.5">
              <button
                type="button"
                onClick={() => void updateSettings({ micPassthroughEnabled: !settings.micPassthroughEnabled }, true)}
                className={`px-1.5 py-0.5 rounded text-[10px] font-semibold cursor-pointer ${
                  settings.micPassthroughEnabled
                    ? 'bg-sky-500/15 text-sky-400 border border-sky-500/30'
                    : 'bg-white/5 text-muted border border-subtle'
                }`}
              >
                {settings.micPassthroughEnabled ? t.passthroughOn : t.passthroughOff}
              </button>

              <button
                type="button"
                onClick={() => void updateSettings({ noiseGateEnabled: !settings.noiseGateEnabled }, true)}
                className={`px-1.5 py-0.5 rounded text-[10px] font-medium cursor-pointer ${
                  settings.noiseGateEnabled
                    ? 'bg-orange-500/15 text-orange-300'
                    : 'bg-white/5 text-muted'
                }`}
              >
                {t.noiseGate}
              </button>
            </div>
            <RealMicMeter />
          </div>

          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={() => void updateSettings({ micMuted: !settings.micMuted }, true)}
              className={`p-1 rounded-md cursor-pointer ${
                settings.micMuted ? 'bg-rose-500/20 text-rose-400' : 'text-secondary hover:text-primary'
              }`}
            >
              {settings.micMuted ? <MicOff className="w-3.5 h-3.5" /> : <Mic className="w-3.5 h-3.5" />}
            </button>
            <input
              type="range"
              min={-18}
              max={18}
              step={0.5}
              value={settings.micGainDb}
              onChange={(e) => void updateSettings({ micGainDb: Number(e.target.value) })}
              className="flex-1 studio-slider"
            />
            <span className="text-[10px] font-mono text-muted w-11 text-right">
              {settings.micGainDb >= 0 ? `+${settings.micGainDb.toFixed(0)}` : settings.micGainDb.toFixed(0)} dB
            </span>
          </div>
        </div>
      </div>
    </footer>
  )
}
