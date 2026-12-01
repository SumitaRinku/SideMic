import { Headphones, Mic, MicOff, Pause, Play, Radio, Square, Volume2, VolumeX } from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import type { TransitionMode } from '../types/voxdeck'
import { LiveLevelPanel } from './LiveLevelPanel'
import { NowPlayingWaveform } from './NowPlayingWaveform'
import { formatSec } from './SoundPadCard'

const TRANSITION_MODES: TransitionMode[] = ['None', 'FadeIn', 'FadeOut', 'FadeInOut']
const TRANSITION_DURATIONS = [0.5, 1.0, 1.5, 2.5, 4.0]

export function MixerDock() {
  const settings = useVoxDeckStore((s) => s.settings)
  const clips = useVoxDeckStore((s) => s.clips)
  const activeVoices = useVoxDeckStore((s) => s.activeVoices)
  const updateSettings = useVoxDeckStore((s) => s.updateSettings)
  const stopAll = useVoxDeckStore((s) => s.stopAll)
  const t = useT(settings.language)

  // Prefer the newest incoming / non-fading-out voice over an outgoing fading-out voice
  const nonFadingVoices = activeVoices.filter((v) => !v.isFadingOut)
  const primaryVoice =
    (nonFadingVoices.length > 0 ? nonFadingVoices[nonFadingVoices.length - 1] : activeVoices[activeVoices.length - 1]) ??
    null
  const primaryClip = primaryVoice ? clips.find((c) => c.id === primaryVoice.clipId) : undefined

  return (
    <footer className="px-4 py-2.5 border-t border-subtle bg-surface flex flex-col gap-2 shrink-0 select-none">
      {/* Tier 1: Long Interactive Waveform Scrubber + Prominent Dual Level Monitor */}
      <div className="flex items-stretch gap-3">
        <div className="flex-1 min-w-0 px-3 py-1.5 rounded-xl bg-elevated border border-subtle flex flex-col justify-between gap-1.5">
          <div className="flex items-center justify-between gap-2">
            <div className="flex items-center gap-2 min-w-0">
              <button
                type="button"
                disabled={!primaryVoice}
                onClick={() => primaryVoice && void api.pauseToggle(primaryVoice.voiceId)}
                className="w-6 h-6 rounded-lg bg-app border border-subtle hover-surface disabled:opacity-35 text-primary flex items-center justify-center shrink-0 cursor-pointer"
              >
                {primaryVoice?.isPaused ? (
                  <Play className="w-3 h-3 fill-current" />
                ) : (
                  <Pause className="w-3 h-3 fill-current" />
                )}
              </button>

              {primaryVoice ? (
                <div className="flex items-center gap-2 min-w-0">
                  <span
                    className="w-2 h-2 rounded-full shrink-0"
                    style={{ backgroundColor: primaryVoice.color }}
                  />
                  <span className="text-xs font-semibold text-primary truncate">
                    {primaryVoice.name}
                  </span>
                  {activeVoices.length > 1 && (
                    <span className="text-[10px] px-1.5 py-0.2 rounded bg-orange-500/15 text-orange-400 font-mono shrink-0">
                      +{activeVoices.length - 1}
                    </span>
                  )}
                  {primaryVoice.isLocalPreviewOnly && (
                    <span className="text-[10px] px-1.5 py-0.2 rounded bg-sky-500/15 text-sky-400 shrink-0">
                      本地试听
                    </span>
                  )}
                </div>
              ) : (
                <span className="text-xs text-muted truncate">
                  待命 · 停止热键 <span className="font-mono text-secondary">{settings.stopAllHotkey || '未设置'}</span>
                </span>
              )}
            </div>

            <span className="text-[11px] font-mono text-secondary shrink-0">
              {primaryVoice
                ? `${formatSec(primaryVoice.positionSec)} / ${formatSec(primaryVoice.trimEndSec)}`
                : '0:00 / 0:00'}
            </span>
          </div>

          <NowPlayingWaveform
            peaks={primaryClip?.waveformPeaks}
            durationSec={primaryVoice?.durationSec ?? 0}
            trimStartSec={primaryVoice?.trimStartSec ?? 0}
            trimEndSec={primaryVoice?.trimEndSec ?? 0}
            positionSec={primaryVoice?.positionSec ?? 0}
            accentColor={primaryVoice?.color ?? '#F97316'}
            isActive={Boolean(primaryVoice)}
            onSeek={(targetSec) => {
              if (primaryVoice) void api.seekVoice(primaryVoice.voiceId, targetSec)
            }}
          />
        </div>

        <LiveLevelPanel />
      </div>

      {/* Tier 2: Panic STOP ALL + Crossfade Transition Selector + 3 Channel Faders */}
      <div className="flex flex-wrap items-center justify-between gap-2.5">
        <div className="flex items-center gap-2.5">
          <button
            type="button"
            onClick={() => void stopAll()}
            className={`px-3.5 py-1.5 rounded-xl text-xs font-bold flex items-center gap-1.5 shrink-0 transition-all cursor-pointer ${
              activeVoices.length > 0
                ? 'bg-rose-600 hover:bg-rose-500 text-white shadow-sm shadow-rose-600/25'
                : 'bg-rose-500/12 border border-rose-500/30 text-rose-400 hover:bg-rose-500/20'
            }`}
          >
            <Square className="w-3 h-3 fill-current" />
            <span>{t.stopAll}</span>
          </button>

          {/* Transition Mode Segmented Control */}
          <div className="flex items-center gap-1.5 px-2 py-1 rounded-xl bg-elevated border border-subtle">
            <span className="text-[10px] font-medium text-muted px-1 shrink-0">{t.transitionLabel}</span>
            <div className="flex items-center gap-0.5">
              {TRANSITION_MODES.map((mode) => (
                <button
                  key={mode}
                  type="button"
                  onClick={() => void updateSettings({ transitionMode: mode }, true)}
                  className={`px-2 py-0.5 rounded-md text-[11px] font-medium transition-colors cursor-pointer ${
                    settings.transitionMode === mode
                      ? 'bg-orange-500 text-white'
                      : 'text-secondary hover:text-primary hover-surface'
                  }`}
                >
                  {t.transitionModes[mode]}
                </button>
              ))}
            </div>

            {settings.transitionMode !== 'None' && (
              <select
                value={settings.transitionDurationSec}
                onChange={(e) => void updateSettings({ transitionDurationSec: Number(e.target.value) }, true)}
                className="ml-1 px-1.5 py-0.5 rounded-md bg-app border border-subtle text-[11px] font-mono text-orange-400 outline-none cursor-pointer"
              >
                {!TRANSITION_DURATIONS.includes(settings.transitionDurationSec) && (
                  <option value={settings.transitionDurationSec} className="bg-slate-900">
                    {settings.transitionDurationSec.toFixed(1)}s
                  </option>
                )}
                {TRANSITION_DURATIONS.map((sec) => (
                  <option key={sec} value={sec} className="bg-slate-900">
                    {sec.toFixed(1)}s
                  </option>
                ))}
              </select>
            )}
          </div>
        </div>

        {/* 3 Channel Strips */}
        <div className="flex items-center gap-2 overflow-x-auto">
          {/* Strip 1: Virtual Mic Output */}
          <div className="px-2.5 py-1.5 rounded-xl bg-elevated border border-subtle flex items-center gap-2 min-w-[185px]">
            <Radio className="w-3.5 h-3.5 text-orange-400 shrink-0" />
            <span className="text-[11px] font-medium text-secondary shrink-0">{t.micOutChannel}</span>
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
              className="w-20 studio-slider"
            />
            <span className="text-[10px] font-mono text-muted w-8 text-right">
              {Math.round(settings.virtualOutputVolume * 100)}%
            </span>
          </div>

          {/* Strip 2: Local Monitor (No Mic Echo) */}
          <div className="px-2.5 py-1.5 rounded-xl bg-elevated border border-subtle flex items-center gap-2 min-w-[185px]">
            <Headphones className="w-3.5 h-3.5 text-sky-400 shrink-0" />
            <span className="text-[11px] font-medium text-secondary shrink-0">{t.monitorChannel}</span>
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
              className="w-20 studio-slider"
            />
            <span className="text-[10px] font-mono text-muted w-8 text-right">
              {Math.round(settings.monitorVolume * 100)}%
            </span>
          </div>

          {/* Strip 3: Real Mic Mix */}
          <div className="px-2.5 py-1.5 rounded-xl bg-elevated border border-subtle flex items-center gap-1.5 min-w-[238px]">
            <button
              type="button"
              onClick={() => void updateSettings({ micPassthroughEnabled: !settings.micPassthroughEnabled }, true)}
              className={`px-1.5 py-0.5 rounded text-[10px] font-semibold cursor-pointer shrink-0 ${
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
              className={`px-1.5 py-0.5 rounded text-[10px] font-medium cursor-pointer shrink-0 ${
                settings.noiseGateEnabled
                  ? 'bg-orange-500/15 text-orange-300'
                  : 'bg-white/5 text-muted'
              }`}
            >
              {t.noiseGate}
            </button>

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
              className="w-16 studio-slider"
            />
            <span className="text-[10px] font-mono text-muted w-9 text-right shrink-0">
              {settings.micGainDb >= 0 ? `+${settings.micGainDb.toFixed(0)}` : settings.micGainDb.toFixed(0)}dB
            </span>
          </div>
        </div>
      </div>
    </footer>
  )
}
