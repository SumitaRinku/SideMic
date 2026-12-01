import { Headphones, Mic, MicOff, Pause, Play, Radio, Square, VolumeX } from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import type { TransitionMode } from '../types/voxdeck'
import { LiveLevelPanel } from './LiveLevelPanel'
import { NowPlayingWaveform } from './NowPlayingWaveform'
import { formatSec } from './SoundPadCard'

const TRANSITION_MODES: TransitionMode[] = ['None', 'FadeIn', 'FadeOut', 'FadeInOut']
const TRANSITION_DURATIONS = [0.5, 1.0, 1.5, 2.5, 4.0]

function Divider() {
  return <div className="w-px h-5 bg-[var(--border-subtle)] shrink-0" />
}

function ChannelStrip({
  icon,
  label,
  muted,
  onToggleMute,
  muteTitle,
  children,
}: {
  icon: React.ReactNode
  label: string
  muted: boolean
  onToggleMute: () => void
  muteTitle: string
  children: React.ReactNode
}) {
  return (
    <div className="flex items-center gap-2 shrink-0">
      <button type="button" onClick={onToggleMute} title={`${label} · ${muteTitle}`} data-danger={muted} className="icon-btn">
        {icon}
      </button>
      <span
        className={`hidden xl:inline text-[12px] whitespace-nowrap ${muted ? 'text-muted line-through decoration-1' : 'text-secondary'}`}
      >
        {label}
      </span>
      {children}
    </div>
  )
}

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
    <footer className="px-4 pt-3 pb-2.5 border-t border-subtle bg-surface flex flex-col gap-2.5 shrink-0 select-none">
      {/* Now playing + levels */}
      <div className="flex items-stretch gap-4">
        <div className="flex-1 min-w-0 flex flex-col gap-1.5">
          <div className="flex items-center justify-between gap-3 h-6">
            <div className="flex items-center gap-2.5 min-w-0">
              <button
                type="button"
                disabled={!primaryVoice}
                onClick={() => primaryVoice && void api.pauseToggle(primaryVoice.voiceId)}
                className="icon-btn w-6 h-6 disabled:opacity-30 disabled:cursor-default"
                title={primaryVoice?.isPaused ? t.resume : t.pause}
              >
                {primaryVoice?.isPaused ? <Play className="w-3 h-3 fill-current" /> : <Pause className="w-3 h-3 fill-current" />}
              </button>

              {primaryVoice ? (
                <div className="flex items-center gap-2 min-w-0">
                  <span className="text-[12.5px] font-medium text-primary truncate">{primaryVoice.name}</span>
                  {activeVoices.length > 1 && (
                    <span className="text-[10.5px] leading-4 px-1.5 rounded bg-[var(--bg-hover)] text-secondary tnum shrink-0">
                      +{activeVoices.length - 1}
                    </span>
                  )}
                  {primaryVoice.isLocalPreviewOnly && (
                    <span className="text-[10.5px] leading-4 px-1.5 rounded bg-[var(--bg-hover)] text-secondary shrink-0 flex items-center gap-1">
                      <Headphones className="w-2.5 h-2.5" />
                      {t.preview}
                    </span>
                  )}
                </div>
              ) : (
                <span className="text-[12px] text-muted truncate flex items-center gap-2">
                  {t.idle}
                  {settings.stopAllHotkey && (
                    <>
                      <span className="opacity-50">·</span>
                      <span>{t.stopAll}</span>
                      <span className="keycap">{settings.stopAllHotkey}</span>
                    </>
                  )}
                </span>
              )}
            </div>

            <span className="text-[11.5px] tnum text-secondary shrink-0">
              {primaryVoice ? formatSec(primaryVoice.positionSec - primaryVoice.trimStartSec) : '0:00'}
              <span className="text-muted">
                {' / '}
                {primaryVoice ? formatSec(primaryVoice.trimEndSec - primaryVoice.trimStartSec) : '0:00'}
              </span>
            </span>
          </div>

          <NowPlayingWaveform
            peaks={primaryClip?.waveformPeaks}
            durationSec={primaryVoice?.durationSec ?? 0}
            trimStartSec={primaryVoice?.trimStartSec ?? 0}
            trimEndSec={primaryVoice?.trimEndSec ?? 0}
            positionSec={primaryVoice?.positionSec ?? 0}
            accentColor={primaryVoice?.color ?? '#F2702A'}
            isActive={Boolean(primaryVoice)}
            onSeek={(targetSec) => {
              if (primaryVoice) void api.seekVoice(primaryVoice.voiceId, targetSec)
            }}
          />
        </div>

        <LiveLevelPanel />
      </div>

      {/* Controls */}
      <div className="flex flex-wrap items-center justify-between gap-x-3 gap-y-2 pt-2.5 border-t border-subtle">
        <div className="flex items-center gap-3 shrink-0">
          <button
            type="button"
            onClick={() => void stopAll()}
            className={`btn h-7 ${activeVoices.length > 0 ? 'btn-danger' : 'btn-danger-soft'}`}
          >
            <Square className="w-2.5 h-2.5 fill-current" />
            <span>{t.stopAll}</span>
          </button>

          <Divider />

          <span className="hidden xl:inline text-[12px] text-muted whitespace-nowrap">{t.transitionLabel}</span>
          <div className="seg">
            {TRANSITION_MODES.map((mode) => (
              <button
                key={mode}
                type="button"
                data-active={settings.transitionMode === mode}
                onClick={() => void updateSettings({ transitionMode: mode }, true)}
                className="seg-item"
              >
                {t.transitionModes[mode]}
              </button>
            ))}
          </div>

          {settings.transitionMode !== 'None' && (
            <select
              value={settings.transitionDurationSec}
              onChange={(e) => void updateSettings({ transitionDurationSec: Number(e.target.value) }, true)}
              className="field h-7 !px-2 text-[12px] tnum cursor-pointer"
            >
              {!TRANSITION_DURATIONS.includes(settings.transitionDurationSec) && (
                <option value={settings.transitionDurationSec}>{settings.transitionDurationSec.toFixed(1)}s</option>
              )}
              {TRANSITION_DURATIONS.map((sec) => (
                <option key={sec} value={sec}>
                  {sec.toFixed(1)}s
                </option>
              ))}
            </select>
          )}
        </div>

        <div className="flex items-center gap-3 xl:gap-4 shrink-0 ml-auto">
          <ChannelStrip
            icon={settings.soundboardMuted ? <VolumeX className="w-3.5 h-3.5" /> : <Radio className="w-3.5 h-3.5" />}
            label={t.micOutChannel}
            muted={settings.soundboardMuted}
            muteTitle={t.muted}
            onToggleMute={() => void updateSettings({ soundboardMuted: !settings.soundboardMuted }, true)}
          >
            <input
              type="range"
              min={0}
              max={1.5}
              step={0.02}
              value={settings.virtualOutputVolume}
              onChange={(e) => void updateSettings({ virtualOutputVolume: Number(e.target.value) })}
              onDoubleClick={() => void updateSettings({ virtualOutputVolume: 1 }, true)}
              className="w-16 lg:w-24 studio-slider"
            />
            <span className="text-[11px] tnum text-muted w-9 text-right">
              {Math.round(settings.virtualOutputVolume * 100)}%
            </span>
          </ChannelStrip>

          <Divider />

          <ChannelStrip
            icon={settings.monitorEnabled ? <Headphones className="w-3.5 h-3.5" /> : <VolumeX className="w-3.5 h-3.5" />}
            label={t.monitorChannel}
            muted={!settings.monitorEnabled}
            muteTitle={t.monitorChannel}
            onToggleMute={() => void updateSettings({ monitorEnabled: !settings.monitorEnabled }, true)}
          >
            <input
              type="range"
              min={0}
              max={1.5}
              step={0.02}
              value={settings.monitorVolume}
              onChange={(e) => void updateSettings({ monitorVolume: Number(e.target.value) })}
              onDoubleClick={() => void updateSettings({ monitorVolume: 0.85 }, true)}
              className="w-16 lg:w-24 studio-slider"
            />
            <span className="text-[11px] tnum text-muted w-9 text-right">{Math.round(settings.monitorVolume * 100)}%</span>
          </ChannelStrip>

          <Divider />

          <ChannelStrip
            icon={settings.micMuted ? <MicOff className="w-3.5 h-3.5" /> : <Mic className="w-3.5 h-3.5" />}
            label={t.micChannel}
            muted={settings.micMuted || !settings.micPassthroughEnabled}
            muteTitle={t.hkMicMute}
            onToggleMute={() => void updateSettings({ micMuted: !settings.micMuted }, true)}
          >
            <div className="seg">
              <button
                type="button"
                data-active={settings.micPassthroughEnabled}
                onClick={() => void updateSettings({ micPassthroughEnabled: !settings.micPassthroughEnabled }, true)}
                className="seg-item !h-[22px] !px-2 !text-[11px]"
                
              >
                {t.mix}
              </button>
              <button
                type="button"
                data-active={settings.noiseGateEnabled}
                onClick={() => void updateSettings({ noiseGateEnabled: !settings.noiseGateEnabled }, true)}
                className="seg-item !h-[22px] !px-2 !text-[11px]"
              >
                {t.noiseGate}
              </button>
            </div>
            <input
              type="range"
              min={-18}
              max={18}
              step={0.5}
              value={settings.micGainDb}
              onChange={(e) => void updateSettings({ micGainDb: Number(e.target.value) })}
              onDoubleClick={() => void updateSettings({ micGainDb: 0 }, true)}
              className="w-14 lg:w-20 studio-slider"
            />
            <span className="text-[11px] tnum text-muted w-11 text-right">
              {settings.micGainDb > 0 ? '+' : ''}
              {settings.micGainDb.toFixed(1)} dB
            </span>
          </ChannelStrip>
        </div>
      </div>
    </footer>
  )
}
