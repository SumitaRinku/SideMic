import { memo, useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react'
import {
  AppWindow,
  Check,
  Globe,
  Headphones,
  HeadphoneOff,
  Link2,
  Mic,
  MicOff,
  MonitorSpeaker,
  TriangleAlert,
  ListMusic,
  Pause,
  Play,
  Repeat,
  Shuffle,
  SkipBack,
  SkipForward,
  X,
  Settings2,
  Square,
  Unlink2,
  Volume2,
  VolumeX,
} from 'lucide-react'
import { api, bridge } from '../api/bridge'
import { useT } from '../i18n/translations'
import { callSafe } from '../lib/bridgeCall'
import { formatClock, formatSec } from '../lib/format'
import { findGlobalHotkeyConflict } from '../lib/hotkeyConflicts'
import { useSideMicStore } from '../store/useSideMicStore'
import type { AppAudioProgram, TransitionMode } from '../types/sidemic'
import { NowPlayingWaveform } from './NowPlayingWaveform'
import { HelpTip } from './HelpTip'
import { HotkeyInput } from './HotkeyInput'
import { Popover } from './Popover'
import { PrecisionSlider } from './PrecisionSlider'
import { NEUTRAL_COLOR } from '../lib/colors'
import { StudioSlider } from './StudioSlider'
import { StatusNote, Toggle } from './ui'
import { VuMeterCanvas, type MeterChannel } from './VuMeterCanvas'

const TRANSITION_MODES: TransitionMode[] = ['None', 'FadeIn', 'FadeOut', 'FadeInOut']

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

/** Level meter that fills its container's width. */
function FluidMeter({ channel, height = 5 }: { channel: MeterChannel; height?: number }) {
  const ref = useRef<HTMLDivElement | null>(null)
  const [width, setWidth] = useState(0)
  useLayoutEffect(() => {
    const el = ref.current
    if (!el) return
    const ro = new ResizeObserver(([entry]) => setWidth(Math.max(0, Math.floor(entry.contentRect.width))))
    ro.observe(el)
    return () => ro.disconnect()
  }, [])
  return (
    <div ref={ref} className="w-full" style={{ height }}>
      {width > 0 && <VuMeterCanvas channel={channel} width={width} height={height} />}
    </div>
  )
}

/** Label and a control on one line, for the option popovers. */
function OptionRow({ label, children }: { label: React.ReactNode; children: React.ReactNode }) {
  return (
    <div className="min-h-8 flex items-center justify-between gap-3">
      <span className="text-(length:--fs-13) text-primary">{label}</span>
      <div className="flex items-center gap-2 shrink-0">{children}</div>
    </div>
  )
}

function OptionSlider({
  value,
  min,
  max,
  step,
  format,
  onChange,
  onDoubleClick,
}: {
  value: number
  min: number
  max: number
  step: number
  format: (v: number) => string
  onChange: (v: number) => void
  onDoubleClick?: () => void
}) {
  return (
    <div className="flex items-center gap-2">
      <StudioSlider value={value} min={min} max={max} step={step} onChange={onChange} onDoubleClick={onDoubleClick} className="flex-1" />
      <span className="w-14 text-right text-(length:--fs-12) tnum text-secondary">{format(value)}</span>
    </div>
  )
}

function OptionsButton({ title, active }: { title: string; active: boolean }) {
  return function Trigger({ open, toggle, ref }: { open: boolean; toggle: () => void; ref: React.Ref<HTMLButtonElement> }) {
    return (
      <button
        ref={ref}
        type="button"
        title={title}
        aria-expanded={open}
        onClick={toggle}
        className={`icon-btn relative w-6 h-6 shrink-0 ${open ? '!bg-[var(--bg-hover)] !text-primary' : ''}`}
      >
        <Settings2 className={`w-3.5 h-3.5 ${active ? 'text-accent' : ''}`} />
      </button>
    )
  }
}

/**
 * One source or destination: click the name to switch it on/off, drag the fader, read the meter.
 * Rarely changed options live behind the gear instead of sitting in the dock.
 */
function Channel({
  icon,
  label,
  on,
  toggleTitle,
  onToggle,
  meter,
  help,
  options,
  children,
}: {
  icon: React.ReactNode
  label: string
  on: boolean
  /** Omit when the channel has nothing to switch yet; the name then is just a label. */
  toggleTitle?: string
  onToggle?: () => void
  meter: MeterChannel
  help?: string
  options?: React.ReactNode
  children: React.ReactNode
}) {
  return (
    <div
      data-on={on}
      className="min-w-0 rounded-lg bg-[var(--bg-inset)] border border-subtle [box-shadow:var(--shadow-inset)] px-2 pt-1 pb-2 flex flex-col gap-1"
    >
      <div className="@container flex items-center gap-1 min-w-0">
        {/* The channel name is its on/off switch; the lamp shows whether it is passing signal. */}
        <button
          type="button"
          onClick={onToggle}
          disabled={!onToggle}
          title={toggleTitle}
          aria-pressed={onToggle ? on : undefined}
          className={`h-6 px-2 -ml-1 rounded-md flex items-center gap-2 text-(length:--fs-12) font-medium min-w-0 transition-colors ${onToggle ? 'cursor-pointer hover-surface' : ''} ${
            on ? 'text-primary' : 'text-muted'
          }`}
        >
          <span className={`shrink-0 ${on ? 'text-secondary' : 'text-danger'}`}>{icon}</span>
          <span className="truncate">{label}</span>
        </button>
        {help && <span className="-ml-3 shrink-0"><HelpTip>{help}</HelpTip></span>}
        <div className="flex-1" />
        {options}
      </div>
      <div className={`min-w-0 h-6 flex items-center transition-opacity ${on ? '' : 'opacity-40'}`}>{children}</div>
      <div className="px-1">
        <FluidMeter channel={meter} />
      </div>
    </div>
  )
}

/** Source switch and program list; refreshes while open so programs that just started show up. */
function AppAudioPanel() {
  const s = useSideMicStore((st) => st.settings)
  const error = useSideMicStore((st) => st.audioStatus.appAudioError)
  const updateSettings = useSideMicStore((st) => st.updateSettings)
  const t = useT(s.language)
  const [programs, setPrograms] = useState<AppAudioProgram[] | null>(null)
  const byApps = s.appAudioMode === 'Apps'

  useEffect(() => {
    if (!byApps) return
    let alive = true
    const load = async () => {
      if (!bridge.isNativeHost) {
        if (import.meta.env.MODE !== 'production') setPrograms((await import('../dev/mockState')).mockPrograms)
        return
      }
      try {
        const list = await api.listAppAudio()
        if (alive) setPrograms(list)
      } catch {
        if (alive) setPrograms((prev) => prev ?? [])
      }
    }
    void load()
    const timer = window.setInterval(() => void load(), 2000)
    return () => {
      alive = false
      window.clearInterval(timer)
    }
  }, [byApps])

  const isChosen = (exe: string) => s.appAudioApps.some((a) => a.toLowerCase() === exe.toLowerCase())
  const toggleApp = (exe: string) => {
    const appAudioApps = isChosen(exe)
      ? s.appAudioApps.filter((a) => a.toLowerCase() !== exe.toLowerCase())
      : [...s.appAudioApps, exe]
    // Choosing the first program is what sets this channel up, so it starts sending right away.
    const first = s.appAudioApps.length === 0
    void updateSettings(first ? { appAudioApps, appAudioEnabled: true } : { appAudioApps }, true)
  }

  return (
    <>
      <div className="section-label mb-2">{t.appAudioOptions}</div>
      <OptionRow label={t.appAudioSend}>
        <Toggle checked={s.appAudioEnabled} onChange={(appAudioEnabled) => void updateSettings({ appAudioEnabled }, true)} />
      </OptionRow>
      <OptionRow label={<>{t.appAudioSource}<HelpTip>{t.appAudioHelp}</HelpTip></>}>
        <div className="seg">
          {(['Apps', 'System'] as const).map((mode) => (
            <button
              key={mode}
              type="button"
              data-active={s.appAudioMode === mode}
              onClick={() => void updateSettings({ appAudioMode: mode }, true)}
              className="seg-item whitespace-nowrap"
            >
              {mode === 'Apps' ? t.appAudioModeApps : t.appAudioModeSystem}
            </button>
          ))}
        </div>
      </OptionRow>
      {error && (
        <div className="py-1">
          <StatusNote tone="error">{error}</StatusNote>
        </div>
      )}
      {byApps && (
        <div className="mt-1 -mx-1 max-h-[264px] overflow-y-auto" role="group" aria-label={t.appAudioPick}>
          {programs === null || programs.length === 0 ? (
            <div className="px-2 py-3 text-(length:--fs-12) text-muted">{programs ? t.appAudioNone : t.appAudioLoading}</div>
          ) : (
            programs.map((p) => {
              const chosen = isChosen(p.exe)
              return (
                <button
                  key={p.exe}
                  type="button"
                  role="checkbox"
                  aria-checked={chosen}
                  title={p.exe}
                  onClick={() => toggleApp(p.exe)}
                  className="w-full h-9 px-2 rounded-md flex items-center gap-2 text-left cursor-pointer hover-surface"
                >
                  <span
                    className={`w-4 h-4 shrink-0 rounded border flex items-center justify-center ${
                      chosen ? 'bg-[var(--accent)] border-[var(--accent)] text-white' : 'border-strong'
                    }`}
                  >
                    {chosen && <Check className="w-3 h-3" strokeWidth={3} />}
                  </span>
                  {p.icon ? (
                    <img src={p.icon} alt="" className={`w-5 h-5 shrink-0 ${p.running ? '' : 'opacity-50 grayscale'}`} />
                  ) : (
                    <AppWindow className="w-5 h-5 shrink-0 text-muted" />
                  )}
                  <span className={`flex-1 min-w-0 truncate text-(length:--fs-13) ${p.running ? 'text-primary' : 'text-muted'}`}>{p.name}</span>
                  {p.playing ? (
                    <Volume2 className="w-3.5 h-3.5 shrink-0 text-accent" aria-label={t.appAudioPlaying} />
                  ) : (
                    !p.running && <span className="shrink-0 text-(length:--fs-11) text-muted">{t.appAudioNotRunning}</span>
                  )}
                </button>
              )
            })
          )}
        </div>
      )}
    </>
  )
}

const percentSlider = {
  min: 0,
  max: 1.5,
  step: 0.01,
  fineStep: 0.01,
  coarseStep: 0.05,
  format: formatPercent,
  formatEdit: formatPercentEdit,
  parseEdit: parsePercent,
  readoutWidthClass: 'w-[3.2em]',
}

/**
 * The mixer, laid out the way the signal flows: three sources make up what the virtual mic sends,
 * and the headphone monitor is what only you hear. Subscribes to settings, never to playback ticks.
 */
const MixerChannels = memo(function MixerChannels() {
  const s = useSideMicStore((st) => st.settings)
  const clips = useSideMicStore((st) => st.clips)
  const categories = useSideMicStore((st) => st.categories)
  const pttActive = useSideMicStore((st) => st.pttActive)
  const browserState = useSideMicStore((st) => st.browserState)
  const browserIsOpen = browserState.isOpen
  const browserMuted = Boolean(browserState.isMuted)
  const updateSettings = useSideMicStore((st) => st.updateSettings)
  const setShowMusicModal = useSideMicStore((st) => st.setShowMusicModal)
  const openBrowser = useSideMicStore((st) => st.openBrowser)
  const appAudioError = useSideMicStore((st) => st.audioStatus.appAudioError)
  const t = useT(s.language)

  const live = useCallback(
    <K extends keyof typeof s>(key: K) =>
      (v: (typeof s)[K]) =>
        void updateSettings({ [key]: v } as Partial<typeof s>),
    [updateSettings]
  )
  const commit = useCallback(
    <K extends keyof typeof s>(key: K) =>
      (v: (typeof s)[K]) =>
        void updateSettings({ [key]: v } as Partial<typeof s>, true),
    [updateSettings]
  )

  const sliderTitles = { decreaseTitle: t.decrease, increaseTitle: t.increase, readoutTitle: t.clickToEditValue }
  const isPtt = s.micInputMode === 'PushToTalk'
  const micOn = !s.micMuted && s.micPassthroughEnabled
  const soundOptionsActive = s.transitionMode !== 'None' || s.musicPreset !== 'Off' || s.duckingEnabled
  const micOptionsActive = !s.micPassthroughEnabled || isPtt || s.micMonitorEnabled

  const MicTrigger = OptionsButton({ title: t.micOptions, active: micOptionsActive })
  // Without a chosen program there is nothing to switch on yet, like the web channel before the browser opens.
  const appAudioReady = s.appAudioMode === 'System' || s.appAudioApps.length > 0
  const toggleAppAudioPanel = useRef(() => {})
  const appAudioOn = s.appAudioEnabled && appAudioReady
  const AppAudioTrigger = OptionsButton({ title: t.appAudioOptions, active: appAudioOn })
  const SoundTrigger = OptionsButton({ title: t.soundOptions, active: soundOptionsActive })

  return (
    <div className="grid grid-cols-[4fr_1fr] gap-x-3">
      <section className="min-w-0">
        <div className="grid grid-cols-4 gap-2">
          <Channel
            icon={
              !micOn ? (
                <MicOff className="w-3.5 h-3.5" />
              ) : isPtt ? (
                <Mic className={`w-3.5 h-3.5 ${pttActive ? 'text-accent' : 'text-muted'}`} />
              ) : (
                <Mic className="w-3.5 h-3.5" />
              )
            }
            label={t.micChannel}
            on={micOn}
            toggleTitle={!s.micPassthroughEnabled ? t.micMixEnableHint : micOn ? t.clickToMute : t.clickToUnmute}
            onToggle={() =>
              void updateSettings(
                s.micPassthroughEnabled ? { micMuted: !s.micMuted } : { micPassthroughEnabled: true, micMuted: false },
                true
              )
            }
            meter="mic"
            options={
              <div className="flex items-center gap-1 shrink-0">
                {!s.micPassthroughEnabled && (
                  <span
                    title={t.micMixLabel}
                    className="h-5 px-2 rounded text-(length:--fs-11) font-medium inline-flex items-center border border-subtle text-muted"
                  >
                    {t.bypass}
                  </span>
                )}
                {isPtt && micOn && (
                  <span
                    title={t.micPttLiveTitle(s.micPushToTalkHotkey)}
                    className={`h-5 px-2 rounded text-(length:--fs-11) font-medium inline-flex items-center gap-1 border ${
                      pttActive
                        ? 'bg-[var(--accent-soft)] border-[var(--accent)] text-accent'
                        : 'border-subtle text-muted'
                    }`}
                  >
                    {t.micPttBadge}
                  </span>
                )}
                <Popover width={328} trigger={MicTrigger}>
                  <div className="section-label mb-2">{t.micOptions}</div>
                  <OptionRow label={t.micMixLabel}>
                    <Toggle
                      checked={s.micPassthroughEnabled}
                      onChange={(micPassthroughEnabled) => void updateSettings({ micPassthroughEnabled }, true)}
                    />
                  </OptionRow>
                  <OptionRow label={<>{t.micMonitor}<HelpTip>{t.micMonitorHelp}</HelpTip></>}>
                    <Toggle
                      checked={s.micMonitorEnabled}
                      onChange={(micMonitorEnabled) => void updateSettings({ micMonitorEnabled }, true)}
                    />
                  </OptionRow>
                  <OptionRow label={t.micMode}>
                    <div className="seg">
                      <button
                        type="button"
                        data-active={!isPtt}
                        onClick={() => void updateSettings({ micInputMode: 'Open' }, true)}
                        className="seg-item whitespace-nowrap"
                      >
                        {t.micModeOpen}
                      </button>
                      <button
                        type="button"
                        data-active={isPtt}
                        onClick={() => void updateSettings({ micInputMode: 'PushToTalk' }, true)}
                        className="seg-item whitespace-nowrap"
                      >
                        {t.micModePtt}
                      </button>
                    </div>
                  </OptionRow>
                  {isPtt && (
                    <>
                      <OptionRow label={t.hkMicPtt}>
                        <HotkeyInput
                          width={128}
                          value={s.micPushToTalkHotkey}
                          conflictLabel={findGlobalHotkeyConflict('micPushToTalkHotkey', s, clips, categories, t)}
                          onChange={(micPushToTalkHotkey) => void updateSettings({ micPushToTalkHotkey }, true)}
                        />
                      </OptionRow>
                      <div className="text-(length:--fs-12) text-muted mt-1">{t.micPttRelease}</div>
                      <OptionSlider
                        value={s.micPushToTalkReleaseMs}
                        min={0}
                        max={500}
                        step={25}
                        format={(v) => `${v} ms`}
                        onChange={(micPushToTalkReleaseMs) => void updateSettings({ micPushToTalkReleaseMs }, true)}
                        onDoubleClick={() => void updateSettings({ micPushToTalkReleaseMs: 200 }, true)}
                      />
                      <OptionRow label={t.micPttCue}>
                        <Toggle
                          checked={s.micPushToTalkCueEnabled}
                          onChange={(micPushToTalkCueEnabled) => void updateSettings({ micPushToTalkCueEnabled }, true)}
                        />
                      </OptionRow>
                    </>
                  )}
                  <OptionRow label={t.noiseGate}>
                    <Toggle
                      checked={s.noiseGateEnabled}
                      onChange={(noiseGateEnabled) => void updateSettings({ noiseGateEnabled }, true)}
                    />
                  </OptionRow>
                  {s.noiseGateEnabled && (
                    <>
                      <div className="text-(length:--fs-12) text-muted mt-1">{t.gateThreshold}</div>
                      <OptionSlider
                        value={s.noiseGateThresholdDb}
                        min={-70}
                        max={-20}
                        step={1}
                        format={(v) => `${v} dB`}
                        onChange={live('noiseGateThresholdDb')}
                        onDoubleClick={() => void updateSettings({ noiseGateThresholdDb: -45 }, true)}
                      />
                    </>
                  )}
                </Popover>
              </div>
            }
          >
            <PrecisionSlider
              value={s.micGainDb}
              min={-18}
              max={18}
              step={0.5}
              fineStep={0.5}
              coarseStep={2}
              defaultValue={0}
              format={formatGain}
              formatEdit={formatGainEdit}
              parseEdit={parseGain}
              readoutWidthClass="w-[4.4em]"
              ariaLabel={t.micChannel}
              {...sliderTitles}
              onChange={live('micGainDb')}
              onCommit={commit('micGainDb')}
            />
          </Channel>

          <Channel
            icon={s.soundboardMuted ? <VolumeX className="w-3.5 h-3.5" /> : <Volume2 className="w-3.5 h-3.5" />}
            label={t.soundsChannel}
            on={!s.soundboardMuted}
            toggleTitle={s.soundboardMuted ? t.clickToUnmute : t.clickToMute}
            onToggle={() => void updateSettings({ soundboardMuted: !s.soundboardMuted }, true)}
            meter="soundboard"
            options={
              <Popover width={356} trigger={SoundTrigger}>
                {(close) => (
                  <>
                    <div className="section-label mb-2">{t.soundOptions}</div>
                    <div className="text-(length:--fs-12) text-muted mt-1 mb-2">{t.transitionLabel}</div>
                    <div className="seg w-full">
                      {TRANSITION_MODES.map((mode) => (
                        <button
                          key={mode}
                          type="button"
                          data-active={s.transitionMode === mode}
                          onClick={() => void updateSettings({ transitionMode: mode }, true)}
                          className="seg-item flex-1 whitespace-nowrap"
                        >
                          {t.transitionModes[mode]}
                        </button>
                      ))}
                    </div>
                    {s.transitionMode !== 'None' && (
                      <>
                        <div className="text-(length:--fs-12) text-muted mt-2">{t.transitionDurationLabel}</div>
                        <OptionSlider
                          value={s.transitionDurationSec}
                          min={0.2}
                          max={5.0}
                          step={0.1}
                          format={(v) => `${v.toFixed(1)} s`}
                          onChange={live('transitionDurationSec')}
                          onDoubleClick={() => void updateSettings({ transitionDurationSec: 1.2 }, true)}
                        />
                      </>
                    )}

                    <div className="h-px bg-[var(--border-subtle)] my-3" />

                    <OptionRow label={t.musicProcessing}>
                      <span className={`text-(length:--fs-12) ${s.musicPreset !== 'Off' ? 'text-accent' : 'text-muted'}`}>
                        {t.musicPresets[s.musicPreset]}
                      </span>
                      <button
                        type="button"
                        onClick={() => {
                          close()
                          setShowMusicModal(true)
                        }}
                        className="btn btn-outline"
                      >
                        {t.configure}
                      </button>
                    </OptionRow>
                    <OptionRow label={t.ducking}>
                      <Toggle checked={s.duckingEnabled} onChange={(duckingEnabled) => void updateSettings({ duckingEnabled }, true)} />
                    </OptionRow>
                    {s.duckingEnabled && (
                      <>
                        <div className="text-(length:--fs-12) text-muted mt-1">{t.duckingAmount}</div>
                        <OptionSlider
                          value={s.duckingAmountDb}
                          min={-24}
                          max={-3}
                          step={1}
                          format={(v) => `${v} dB`}
                          onChange={live('duckingAmountDb')}
                          onDoubleClick={() => void updateSettings({ duckingAmountDb: -12 }, true)}
                        />
                        <div className="text-(length:--fs-12) text-muted mt-1">{t.duckingThreshold}</div>
                        <OptionSlider
                          value={s.duckingThresholdDb}
                          min={-55}
                          max={-20}
                          step={1}
                          format={(v) => `${v} dB`}
                          onChange={live('duckingThresholdDb')}
                          onDoubleClick={() => void updateSettings({ duckingThresholdDb: -38 }, true)}
                        />
                      </>
                    )}
                  </>
                )}
              </Popover>
            }
          >
            <PrecisionSlider
              value={s.virtualOutputVolume}
              defaultValue={1}
              ariaLabel={t.soundsChannel}
              {...percentSlider}
              {...sliderTitles}
              onChange={live('virtualOutputVolume')}
              onCommit={commit('virtualOutputVolume')}
            />
          </Channel>

          <Channel
            icon={browserIsOpen && browserMuted ? <VolumeX className="w-3.5 h-3.5" /> : <Globe className="w-3.5 h-3.5" />}
            label={t.webChannel}
            on={!browserIsOpen || !browserMuted}
            toggleTitle={browserIsOpen ? (browserMuted ? t.browserUnmutePage : t.browserMutePage) : undefined}
            onToggle={browserIsOpen ? () => void callSafe(api.browserCommand('mute', !browserMuted)) : undefined}
            meter="browser"
            help={t.sendOnlyHelp}
            options={
              <button
                type="button"
                onClick={() => void updateSettings({ browserMixEnabled: !s.browserMixEnabled }, true)}
                title={s.browserMixEnabled ? t.browserMixOn : t.browserMixOff}
                aria-pressed={s.browserMixEnabled}
                className={`h-5 px-2 rounded text-(length:--fs-11) font-medium inline-flex items-center gap-1 border cursor-pointer transition-colors active:scale-95 ${
                  s.browserMixEnabled
                    ? 'bg-[var(--accent-soft)] border-[var(--accent)]/40 text-accent'
                    : 'border-subtle text-muted hover:text-primary hover-surface'
                }`}
              >
                {s.browserMixEnabled ? t.browserSend : t.localOnly}
              </button>
            }
          >
            {browserIsOpen ? (
              <div
                className={`flex-1 min-w-0 flex items-center transition-opacity ${s.browserMixEnabled ? '' : 'opacity-50'}`}
                title={!s.browserMixEnabled ? t.browserMixOff : undefined}
              >
                <PrecisionSlider
                  value={s.browserVolume}
                  defaultValue={0.85}
                  ariaLabel={t.webChannel}
                  {...percentSlider}
                  {...sliderTitles}
                  onChange={live('browserVolume')}
                  onCommit={commit('browserVolume')}
                />
              </div>
            ) : (
              <button
                type="button"
                onClick={() => void openBrowser()}
                title={t.browserOpenHint}
                className="h-6 px-2 -ml-1 rounded-md text-(length:--fs-12) text-muted hover:text-primary hover-surface cursor-pointer"
              >
                {t.openBrowserShort}
              </button>
            )}
          </Channel>

          <Channel
            icon={
              appAudioOn && appAudioError ? (
                <span title={appAudioError}>
                  <TriangleAlert className="w-3.5 h-3.5 text-warning" />
                </span>
              ) : (
                <MonitorSpeaker className="w-3.5 h-3.5" />
              )
            }
            label={t.appAudioChannel}
            on={appAudioOn || !appAudioReady}
            toggleTitle={appAudioReady ? (s.appAudioEnabled ? t.clickToMute : t.clickToUnmute) : undefined}
            onToggle={appAudioReady ? () => void updateSettings({ appAudioEnabled: !s.appAudioEnabled }, true) : undefined}
            meter="appAudio"
            help={t.sendOnlyHelp}
            options={
              <div className="flex items-center gap-1 shrink-0">
                {appAudioReady && (
                  // Gives way to the channel name when the window is narrow.
                  <span className="h-5 px-2 rounded text-(length:--fs-11) font-medium hidden @min-[180px]:inline-flex items-center border border-subtle text-muted whitespace-nowrap">
                    {s.appAudioMode === 'System' ? t.appAudioAll : t.appAudioCount(s.appAudioApps.length)}
                  </span>
                )}
                <Popover
                  width={328}
                  trigger={(p) => {
                    toggleAppAudioPanel.current = p.toggle
                    return AppAudioTrigger(p)
                  }}
                >
                  <AppAudioPanel />
                </Popover>
              </div>
            }
          >
            {appAudioReady ? (
              <PrecisionSlider
                value={s.appAudioVolume}
                defaultValue={0.85}
                ariaLabel={t.appAudioChannel}
                {...percentSlider}
                {...sliderTitles}
                onChange={live('appAudioVolume')}
                onCommit={commit('appAudioVolume')}
              />
            ) : (
              // Opens the gear's panel, which stays put while this button gives way to the fader.
              <button
                type="button"
                onClick={() => toggleAppAudioPanel.current()}
                className="h-6 px-2 -ml-1 rounded-md text-(length:--fs-12) text-muted hover:text-primary hover-surface cursor-pointer"
              >
                {t.appAudioPick}
              </button>
            )}
          </Channel>
        </div>
      </section>

      <section className="min-w-0 pl-3 border-l border-subtle">
        <Channel
          icon={s.monitorEnabled ? <Headphones className="w-3.5 h-3.5" /> : <HeadphoneOff className="w-3.5 h-3.5" />}
          label={t.monitorChannel}
          on={s.monitorEnabled}
          toggleTitle={s.monitorEnabled ? t.clickToMute : t.clickToUnmute}
          onToggle={() => void updateSettings({ monitorEnabled: !s.monitorEnabled }, true)}
          meter="monitor"
          options={
            <button
              type="button"
              onClick={() => void updateSettings({ monitorFollowsSendVolume: !s.monitorFollowsSendVolume }, true)}
              title={s.monitorFollowsSendVolume ? t.monitorFollowSendOn : t.monitorFollowSendOff}
              aria-pressed={s.monitorFollowsSendVolume}
              className={`icon-btn w-6 h-6 shrink-0 ${s.monitorFollowsSendVolume ? '!text-[var(--accent)]' : ''}`}
            >
              {s.monitorFollowsSendVolume ? <Link2 className="w-3.5 h-3.5" /> : <Unlink2 className="w-3.5 h-3.5" />}
            </button>
          }
        >
          {s.monitorFollowsSendVolume ? (
            // Locked to the sound volume: it moves when that fader moves and can't be dragged on its own.
            <div className="w-full flex items-center gap-2" title={t.monitorFollowingHint}>
              <StudioSlider
                value={s.soundboardMuted ? 0 : s.virtualOutputVolume}
                min={0}
                max={1.5}
                step={0.01}
                onChange={() => {}}
                disabled
                className="flex-1"
              />
              <span className="w-[3.2em] text-right text-(length:--fs-12) tnum text-accent shrink-0">
                {formatPercent(s.soundboardMuted ? 0 : s.virtualOutputVolume)}
              </span>
            </div>
          ) : (
            <PrecisionSlider
              value={s.monitorVolume}
              defaultValue={0.85}
              ariaLabel={t.monitorChannel}
              {...percentSlider}
              {...sliderTitles}
              onChange={live('monitorVolume')}
              onCommit={commit('monitorVolume')}
            />
          )}
        </Channel>
      </section>
    </div>
  )
})

export function MixerDock() {
  const language = useSideMicStore((s) => s.settings.language)
  const stopAllHotkey = useSideMicStore((s) => s.settings.stopAllHotkey)
  const clips = useSideMicStore((s) => s.clips)
  const activeVoices = useSideMicStore((s) => s.activeVoices)
  const stopAll = useSideMicStore((s) => s.stopAll)
  const playlist = useSideMicStore((s) => s.playlist)
  const playlistNext = useSideMicStore((s) => s.playlistNext)
  const playlistPrevious = useSideMicStore((s) => s.playlistPrevious)
  const stopPlaylist = useSideMicStore((s) => s.stopPlaylist)
  const setPlaylistOptions = useSideMicStore((s) => s.setPlaylistOptions)
  const t = useT(language)

  // While a list plays, its sound is the one shown; otherwise prefer the newest voice that is not fading out.
  const nonFadingVoices = activeVoices.filter((v) => !v.isFadingOut)
  const playlistVoice = playlist.active
    ? nonFadingVoices.find((v) => v.clipId === playlist.currentClipId && !v.isLocalPreviewOnly)
    : undefined
  const primaryVoice =
    playlistVoice ??
    (nonFadingVoices.length > 0 ? nonFadingVoices[nonFadingVoices.length - 1] : activeVoices[activeVoices.length - 1]) ??
    null
  const transportBtn = 'icon-btn w-8 h-8 rounded-full disabled:opacity-30 disabled:cursor-default'
  const primaryClip = primaryVoice ? clips.find((c) => c.id === primaryVoice.clipId) : undefined
  const primaryTotalSec = primaryVoice
    ? Math.max(0, (primaryVoice.trimEndSec > primaryVoice.trimStartSec ? primaryVoice.trimEndSec : primaryVoice.durationSec) - primaryVoice.trimStartSec)
    : 0
  const primaryPosSec = primaryVoice ? Math.max(0, primaryVoice.positionSec - primaryVoice.trimStartSec) : 0
  const fmtClock = primaryTotalSec > 0 && primaryTotalSec < 1 ? formatSec : formatClock

  return (
    <footer className="p-3 border-t border-subtle bg-surface flex flex-col gap-3 shrink-0 select-none shadow-[0_-1px_0_rgba(0,0,0,0.25)]">
      {/* Now playing: transport, title and scrubber, then the panic button */}
      <div className="flex items-stretch gap-3">
        <div className="flex items-center gap-1 shrink-0" role="group" aria-label={t.nowPlaying}>
          <button
            type="button"
            disabled={!playlist.active}
            onClick={() => void playlistPrevious()}
            title={t.previousTrack}
            className={transportBtn}
          >
            <SkipBack className="w-4 h-4 fill-current" />
          </button>
          <button
            type="button"
            disabled={!primaryVoice}
            onClick={() => primaryVoice && void callSafe(api.pauseToggle(primaryVoice.voiceId))}
            title={primaryVoice?.isPaused ? t.resume : t.pause}
            data-state={!primaryVoice ? 'idle' : primaryVoice.isPaused ? 'paused' : 'playing'}
            className="transport-main"
          >
            {primaryVoice && !primaryVoice.isPaused ? (
              <Pause className="w-[18px] h-[18px] fill-current" />
            ) : (
              <Play className="w-[18px] h-[18px] fill-current translate-x-[1px]" />
            )}
          </button>
          <button
            type="button"
            disabled={!playlist.active}
            onClick={() => void playlistNext()}
            title={t.nextTrack}
            className={transportBtn}
          >
            <SkipForward className="w-4 h-4 fill-current" />
          </button>
        </div>

        <div className="flex-1 min-w-0 flex flex-col justify-center gap-1">
          <div className="flex items-center justify-between gap-3 h-7">
            {primaryVoice ? (
              <div className="flex items-center gap-2 min-w-0">
                <span className="text-(length:--fs-14) font-semibold text-primary truncate">{primaryVoice.name}</span>
                {playlist.active && playlistVoice && (
                  <span className="text-(length:--fs-11) leading-5 px-2 rounded bg-[var(--bg-hover)] text-secondary tnum shrink-0 flex items-center gap-1">
                    <ListMusic className="w-3 h-3" />
                    {playlist.index + 1}/{playlist.count}
                  </span>
                )}
                {playlist.active && playlist.nextName && (
                  <span className="text-(length:--fs-12) text-muted truncate">{t.playlistNextUp(playlist.nextName)}</span>
                )}
                {activeVoices.length > 1 && (
                  <span className="text-(length:--fs-11) leading-5 px-2 rounded bg-[var(--bg-hover)] text-secondary tnum shrink-0">
                    +{activeVoices.length - 1}
                  </span>
                )}
                {primaryVoice.isLocalPreviewOnly && (
                  <span className="text-(length:--fs-11) leading-5 px-2 rounded bg-[var(--bg-hover)] text-secondary shrink-0 flex items-center gap-1">
                    <Headphones className="w-3 h-3" />
                    {t.preview}
                  </span>
                )}
              </div>
            ) : (
              <span className="text-(length:--fs-13) text-muted truncate">{t.idle}</span>
            )}

            <span className="flex items-center gap-1 shrink-0">
              {playlist.active && (
                <span className="flex items-center gap-0.5 mr-2">
                  <button
                    type="button"
                    onClick={() => void setPlaylistOptions(!playlist.shuffle, playlist.repeat)}
                    title={t.shuffle}
                    aria-pressed={playlist.shuffle}
                    data-active={playlist.shuffle}
                    className="icon-btn"
                  >
                    <Shuffle className="w-4 h-4" />
                  </button>
                  <button
                    type="button"
                    onClick={() => void setPlaylistOptions(playlist.shuffle, !playlist.repeat)}
                    title={t.repeatList}
                    aria-pressed={playlist.repeat}
                    data-active={playlist.repeat}
                    className="icon-btn"
                  >
                    <Repeat className="w-4 h-4" />
                  </button>
                  <button type="button" onClick={() => void stopPlaylist()} title={t.stopPlaylist} className="icon-btn">
                    <X className="w-4 h-4" />
                  </button>
                </span>
              )}
              <span className="text-(length:--fs-13) tnum text-secondary font-medium">
                {primaryVoice ? fmtClock(primaryPosSec) : '0:00'}
                <span className="text-muted">
                  {' / '}
                  {primaryVoice ? fmtClock(primaryTotalSec) : '0:00'}
                </span>
              </span>
            </span>
          </div>

          <NowPlayingWaveform
            peaks={primaryClip?.waveformPeaks}
            durationSec={primaryVoice?.durationSec ?? 0}
            trimStartSec={primaryVoice?.trimStartSec ?? 0}
            trimEndSec={primaryVoice?.trimEndSec ?? 0}
            positionSec={primaryVoice?.positionSec ?? 0}
            accentColor={primaryVoice?.color ?? NEUTRAL_COLOR}
            isActive={Boolean(primaryVoice)}
            onSeek={(targetSec) => {
              if (primaryVoice) void callSafe(api.seekVoice(primaryVoice.voiceId, targetSec))
            }}
          />
        </div>

        <button
          type="button"
          onClick={() => void stopAll()}
          title={stopAllHotkey ? `${t.stopAll} · ${stopAllHotkey}` : t.stopAll}
          data-live={activeVoices.length > 0}
          className={`btn self-stretch h-auto min-h-[64px] min-w-[112px] w-auto max-w-[168px] px-3 flex-col !gap-1 !rounded-lg shrink-0 ${
            activeVoices.length > 0 ? 'btn-danger' : 'btn-danger-soft'
          }`}
        >
          <span className="flex items-center gap-2 text-(length:--fs-13) font-semibold">
            <Square className="w-2.5 h-2.5 fill-current" />
            <span>{t.stopAll}</span>
          </span>
          {stopAllHotkey && <span className={`keycap truncate max-w-full !text-(length:--fs-11) ${activeVoices.length > 0 ? '!bg-none !bg-black/20 !border-white/20 !text-white/90 !shadow-none' : ''}`}>{stopAllHotkey}</span>}
        </button>
      </div>

      <MixerChannels />
    </footer>
  )
}
