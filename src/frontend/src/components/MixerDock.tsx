import { memo, useCallback } from 'react'
import { Globe, Headphones, Mic, MicOff, Pause, Play, Radio, SlidersHorizontal, Square, VolumeX } from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { callSafe } from '../lib/bridgeCall'
import { formatSec } from '../lib/format'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import type { TransitionMode } from '../types/voxdeck'
import { LiveLevelPanel } from './LiveLevelPanel'
import { NowPlayingWaveform } from './NowPlayingWaveform'
import { PrecisionSlider } from './PrecisionSlider'
import { Select } from './Select'

const TRANSITION_MODES: TransitionMode[] = ['None', 'FadeIn', 'FadeOut', 'FadeInOut']
const TRANSITION_DURATIONS = [0.5, 1.0, 1.5, 2.5, 4.0]

const formatPercent = (v: number) => `${Math.round(v * 100)}%`
const formatPercentEdit = (v: number) => String(Math.round(v * 100))
const parsePercent = (raw: string) => {
  const n = Number.parseFloat(raw.replace('%', '').trim())
  return Number.isFinite(n) ? n / 100 : null
}

const formatGain = (v: number) => `${v > 0 ? '+' : ''}${v.toFixed(1)} dB`
const formatGainEdit = (v: number) => v.toFixed(1)
const parseGain = (raw: string) => {
  const n = Number.parseFloat(raw.replace(/db/i, '').trim())
  return Number.isFinite(n) ? n : null
}

function Divider() {
  return <div className="w-px h-5 bg-[var(--border-subtle)] shrink-0" />
}

const ChannelStrip = memo(function ChannelStrip({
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
    <div className="flex items-center gap-2 min-w-0">
      <button type="button" onClick={onToggleMute} title={`${label} · ${muteTitle}`} data-danger={muted} className="icon-btn shrink-0">
        {icon}
      </button>
      <span
        className={`text-[12px] whitespace-nowrap shrink-0 ${muted ? 'text-muted line-through decoration-1' : 'text-secondary'}`}
      >
        {label}
      </span>
      {children}
    </div>
  )
})

/**
 * Split out of MixerDock so the ~16×/s playback ticks only re-render the transport row: this
 * block subscribes to settings fields and browser state, never to activeVoices.
 */
const MixerControls = memo(function MixerControls() {
  const language = useVoxDeckStore((s) => s.settings.language)
  const transitionMode = useVoxDeckStore((s) => s.settings.transitionMode)
  const transitionDurationSec = useVoxDeckStore((s) => s.settings.transitionDurationSec)
  const musicPreset = useVoxDeckStore((s) => s.settings.musicPreset)
  const browserMixEnabled = useVoxDeckStore((s) => s.settings.browserMixEnabled)
  const browserVolume = useVoxDeckStore((s) => s.settings.browserVolume)
  const soundboardMuted = useVoxDeckStore((s) => s.settings.soundboardMuted)
  const virtualOutputVolume = useVoxDeckStore((s) => s.settings.virtualOutputVolume)
  const monitorEnabled = useVoxDeckStore((s) => s.settings.monitorEnabled)
  const monitorVolume = useVoxDeckStore((s) => s.settings.monitorVolume)
  const micMuted = useVoxDeckStore((s) => s.settings.micMuted)
  const micPassthroughEnabled = useVoxDeckStore((s) => s.settings.micPassthroughEnabled)
  const noiseGateEnabled = useVoxDeckStore((s) => s.settings.noiseGateEnabled)
  const micGainDb = useVoxDeckStore((s) => s.settings.micGainDb)
  const stopAllHotkey = useVoxDeckStore((s) => s.settings.stopAllHotkey)
  const browserIsOpen = useVoxDeckStore((s) => s.browserState.isOpen)
  const activeVoiceCount = useVoxDeckStore((s) => s.activeVoices.length)
  const updateSettings = useVoxDeckStore((s) => s.updateSettings)
  const setShowMusicModal = useVoxDeckStore((s) => s.setShowMusicModal)
  const openBrowser = useVoxDeckStore((s) => s.openBrowser)
  const stopAll = useVoxDeckStore((s) => s.stopAll)
  const t = useT(language)

  const setBrowserVolume = useCallback(
    (browserVolume: number) => void updateSettings({ browserVolume }),
    [updateSettings]
  )
  const commitBrowserVolume = useCallback(
    (browserVolume: number) => void updateSettings({ browserVolume }, true),
    [updateSettings]
  )
  const setVirtualOutputVolume = useCallback(
    (virtualOutputVolume: number) => void updateSettings({ virtualOutputVolume }),
    [updateSettings]
  )
  const commitVirtualOutputVolume = useCallback(
    (virtualOutputVolume: number) => void updateSettings({ virtualOutputVolume }, true),
    [updateSettings]
  )
  const setMonitorVolume = useCallback(
    (monitorVolume: number) => void updateSettings({ monitorVolume }),
    [updateSettings]
  )
  const commitMonitorVolume = useCallback(
    (monitorVolume: number) => void updateSettings({ monitorVolume }, true),
    [updateSettings]
  )
  const setMicGainDb = useCallback((micGainDb: number) => void updateSettings({ micGainDb }), [updateSettings])
  const commitMicGainDb = useCallback(
    (micGainDb: number) => void updateSettings({ micGainDb }, true),
    [updateSettings]
  )

  return (
    <div className="flex flex-col gap-2 pt-2.5 border-t border-subtle">
      {/* Row 1: transport & transition on the left, sources & DSP on the right */}
      <div className="flex flex-wrap items-center justify-between gap-x-3 gap-y-2">
        <div className="flex items-center gap-3 flex-wrap">
          <button
            type="button"
            onClick={() => void stopAll()}
            title={stopAllHotkey ? `${t.stopAll} · ${stopAllHotkey}` : t.stopAll}
            className={`btn h-7 ${activeVoiceCount > 0 ? 'btn-danger' : 'btn-danger-soft'}`}
          >
            <Square className="w-2.5 h-2.5 fill-current" />
            <span>{t.stopAll}</span>
            {stopAllHotkey && <span className="keycap">{stopAllHotkey}</span>}
          </button>

          <Divider />

          <span className="hidden sm:inline text-[12px] text-muted whitespace-nowrap">{t.transitionLabel}</span>
          <div className="seg">
            {TRANSITION_MODES.map((mode) => (
              <button
                key={mode}
                type="button"
                data-active={transitionMode === mode}
                onClick={() => void updateSettings({ transitionMode: mode }, true)}
                className="seg-item"
              >
                {t.transitionModes[mode]}
              </button>
            ))}
          </div>

          {transitionMode !== 'None' && (
            <Select
              size="sm"
              value={String(transitionDurationSec)}
              onChange={(v) => void updateSettings({ transitionDurationSec: Number(v) }, true)}
              className="w-[72px] tnum"
            >
              {!TRANSITION_DURATIONS.includes(transitionDurationSec) && (
                <option value={transitionDurationSec}>{transitionDurationSec.toFixed(1)}s</option>
              )}
              {TRANSITION_DURATIONS.map((sec) => (
                <option key={sec} value={sec}>
                  {sec.toFixed(1)}s
                </option>
              ))}
            </Select>
          )}
        </div>

        <div className="flex items-center gap-3 flex-wrap">
          <button
            type="button"
            onClick={() => setShowMusicModal(true)}
            title={t.musicProcessing}
            className={`btn h-7 !px-2.5 text-[12px] ${
              musicPreset !== 'Off'
                ? 'bg-[var(--accent-soft)] border border-[var(--accent)]/40 text-accent hover:bg-[var(--accent-soft)]'
                : 'btn-outline'
            }`}
          >
            <SlidersHorizontal className="w-3.5 h-3.5" />
            <span>{musicPreset !== 'Off' ? t.musicPresets[musicPreset] : t.musicProcessing}</span>
          </button>

          <Divider />

          <button
            type="button"
            onClick={() => void openBrowser()}
            title={t.browserOpenHint}
            className={`btn h-7 !px-2.5 text-[12px] ${
              browserIsOpen && browserMixEnabled
                ? 'bg-success-soft border border-success/40 text-success hover:bg-success-soft'
                : browserIsOpen
                  ? 'bg-[var(--bg-hover)] border border-[var(--border-strong)] text-primary'
                  : 'btn-outline'
            }`}
          >
            <Globe className="w-3.5 h-3.5" />
            <span>{t.webBrowser}</span>
          </button>

          {browserIsOpen && (
            <div className="flex items-center gap-2">
              <button
                type="button"
                onClick={() => void updateSettings({ browserMixEnabled: !browserMixEnabled }, true)}
                className={`h-7 px-2 rounded-md text-[11.5px] font-medium border transition-colors cursor-pointer whitespace-nowrap ${
                  browserMixEnabled ? 'bg-success-soft border-success/30 text-success' : 'bg-[var(--bg-hover)] border-subtle text-muted'
                }`}
              >
                {browserMixEnabled ? t.browserMixOn : t.browserMixOff}
              </button>
              <div className="w-[196px]">
                <PrecisionSlider
                  value={browserVolume}
                  min={0}
                  max={1.5}
                  step={0.01}
                  fineStep={0.01}
                  coarseStep={0.05}
                  defaultValue={0.85}
                  format={formatPercent}
                  formatEdit={formatPercentEdit}
                  parseEdit={parsePercent}
                  readoutWidthClass="w-10"
                  decreaseTitle={t.decrease}
                  increaseTitle={t.increase}
                  readoutTitle={t.clickToEditValue}
                  onChange={setBrowserVolume}
                  onCommit={commitBrowserVolume}
                />
              </div>
            </div>
          )}
        </div>
      </div>

      {/* Row 2: 3-Channel Precision Mixer */}
      <div className="grid grid-cols-1 lg:grid-cols-3 gap-x-5 gap-y-2 pt-2 border-t border-subtle">
        <ChannelStrip
          icon={soundboardMuted ? <VolumeX className="w-3.5 h-3.5" /> : <Radio className="w-3.5 h-3.5" />}
          label={t.micOutChannel}
          muted={soundboardMuted}
          muteTitle={t.muted}
          onToggleMute={() => void updateSettings({ soundboardMuted: !soundboardMuted }, true)}
        >
          <PrecisionSlider
            value={virtualOutputVolume}
            min={0}
            max={1.5}
            step={0.01}
            fineStep={0.01}
            coarseStep={0.05}
            defaultValue={1}
            format={formatPercent}
            formatEdit={formatPercentEdit}
            parseEdit={parsePercent}
            readoutWidthClass="w-11"
            decreaseTitle={t.decrease}
            increaseTitle={t.increase}
            readoutTitle={t.clickToEditValue}
            onChange={setVirtualOutputVolume}
            onCommit={commitVirtualOutputVolume}
          />
        </ChannelStrip>

        <ChannelStrip
          icon={monitorEnabled ? <Headphones className="w-3.5 h-3.5" /> : <VolumeX className="w-3.5 h-3.5" />}
          label={t.monitorChannel}
          muted={!monitorEnabled}
          muteTitle={t.monitorChannel}
          onToggleMute={() => void updateSettings({ monitorEnabled: !monitorEnabled }, true)}
        >
          <PrecisionSlider
            value={monitorVolume}
            min={0}
            max={1.5}
            step={0.01}
            fineStep={0.01}
            coarseStep={0.05}
            defaultValue={0.85}
            format={formatPercent}
            formatEdit={formatPercentEdit}
            parseEdit={parsePercent}
            readoutWidthClass="w-11"
            decreaseTitle={t.decrease}
            increaseTitle={t.increase}
            readoutTitle={t.clickToEditValue}
            onChange={setMonitorVolume}
            onCommit={commitMonitorVolume}
          />
        </ChannelStrip>

        <ChannelStrip
          icon={micMuted ? <MicOff className="w-3.5 h-3.5" /> : <Mic className="w-3.5 h-3.5" />}
          label={t.micChannel}
          muted={micMuted || !micPassthroughEnabled}
          muteTitle={t.hkMicMute}
          onToggleMute={() => void updateSettings({ micMuted: !micMuted }, true)}
        >
          <div className="seg shrink-0">
            <button
              type="button"
              data-active={micPassthroughEnabled}
              onClick={() => void updateSettings({ micPassthroughEnabled: !micPassthroughEnabled }, true)}
              className="seg-item !h-[22px] !px-2 !text-[11px]"
            >
              {t.mix}
            </button>
            <button
              type="button"
              data-active={noiseGateEnabled}
              onClick={() => void updateSettings({ noiseGateEnabled: !noiseGateEnabled }, true)}
              className="seg-item !h-[22px] !px-2 !text-[11px]"
            >
              {t.noiseGate}
            </button>
          </div>
          <PrecisionSlider
            value={micGainDb}
            min={-18}
            max={18}
            step={0.5}
            fineStep={0.5}
            coarseStep={2}
            defaultValue={0}
            format={formatGain}
            formatEdit={formatGainEdit}
            parseEdit={parseGain}
            readoutWidthClass="w-[54px]"
            decreaseTitle={t.decrease}
            increaseTitle={t.increase}
            readoutTitle={t.clickToEditValue}
            onChange={setMicGainDb}
            onCommit={commitMicGainDb}
          />
        </ChannelStrip>
      </div>
    </div>
  )
})

export function MixerDock() {
  const language = useVoxDeckStore((s) => s.settings.language)
  const clips = useVoxDeckStore((s) => s.clips)
  const activeVoices = useVoxDeckStore((s) => s.activeVoices)
  const t = useT(language)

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
                onClick={() => primaryVoice && void callSafe(api.pauseToggle(primaryVoice.voiceId))}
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
                <span className="text-[12px] text-muted truncate">{t.idle}</span>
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
              if (primaryVoice) void callSafe(api.seekVoice(primaryVoice.voiceId, targetSec))
            }}
          />
        </div>

        <LiveLevelPanel />
      </div>

      <MixerControls />
    </footer>
  )
}
