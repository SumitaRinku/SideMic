import { useState } from 'react'
import {
  AudioLines,
  Bug,
  Check,
  Copy,
  Download,
  ExternalLink,
  FolderOpen,
  FolderUp,
  Info,
  Keyboard,
  MessageSquareText,
  Moon,
  RefreshCw,
  RotateCcw,
  Scale,
  Settings2,
  Shield,
  Smartphone,
  Sun,
  Tag,
} from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { callSafe } from '../lib/bridgeCall'
import { findCategoryHotkeyConflict, findGlobalHotkeyConflict, type GlobalHotkeyField } from '../lib/hotkeyConflicts'
import { type SettingsPage, useVoxDeckStore } from '../store/useVoxDeckStore'
import type { CloseBehavior, TransitionMode } from '../types/voxdeck'
import { FfmpegInstaller } from './DevicePieces'
import { HotkeyInput } from './HotkeyInput'
import { RemoteSettings } from './RemoteSettings'
import { TtsSettings } from './TtsSettings'
import { Modal, Row, Section, Select, SliderRow, Toggle } from './ui'
import { UpdateProgress, downloadRatio } from './UpdateProgress'
import { VoxDeckLogo } from './VoxDeckLogo'

const REPO_URL = 'https://github.com/SumitaRinku/VoxDeck'
const RELEASES_URL = `${REPO_URL}/releases`
const ISSUES_URL = `${REPO_URL}/issues`
const LICENSE_URL = `${REPO_URL}/blob/main/LICENSE`

function GitHubIcon({ className = 'w-3.5 h-3.5' }: { className?: string }) {
  return (
    <svg viewBox="0 0 16 16" className={className} fill="currentColor" aria-hidden="true">
      <path d="M8 0C3.58 0 0 3.58 0 8c0 3.54 2.29 6.53 5.47 7.59.4.07.55-.17.55-.38 0-.19-.01-.82-.01-1.49-2.01.37-2.53-.49-2.69-.94-.09-.23-.48-.94-.82-1.13-.28-.15-.68-.52-.01-.53.63-.01 1.08.58 1.23.82.72 1.21 1.87.87 2.33.66.07-.52.28-.87.51-1.07-1.78-.2-3.64-.89-3.64-3.95 0-.87.31-1.59.82-2.15-.08-.2-.36-1.02.08-2.12 0 0 .67-.21 2.2.82.64-.18 1.32-.27 2-.27s1.36.09 2 .27c1.53-1.04 2.2-.82 2.2-.82.44 1.1.16 1.92.08 2.12.51.56.82 1.27.82 2.15 0 3.07-1.87 3.75-3.65 3.95.29.25.54.73.54 1.48 0 1.07-.01 1.93-.01 2.2 0 .21.15.46.55.38A8.01 8.01 0 0 0 16 8c0-4.42-3.58-8-8-8" />
    </svg>
  )
}

function openExternal(url: string) {
  if (typeof window !== 'undefined' && (window as { chrome?: { webview?: unknown } }).chrome?.webview) {
    void callSafe(api.openExternalUrl(url))
    return
  }
  window.open(url, '_blank', 'noopener,noreferrer')
}

export function SettingsModal() {
  const show = useVoxDeckStore((s) => s.showSettingsModal)
  const setShow = useVoxDeckStore((s) => s.setShowSettingsModal)
  const page = useVoxDeckStore((s) => s.settingsPage)
  const setPage = useVoxDeckStore((s) => s.setSettingsPage)
  const setShowMusicModal = useVoxDeckStore((s) => s.setShowMusicModal)
  const setMusicReturnToSettings = useVoxDeckStore((s) => s.setMusicReturnToSettings)
  const setShowRoutingModal = useVoxDeckStore((s) => s.setShowRoutingModal)
  const setShowOnboardingWizard = useVoxDeckStore((s) => s.setShowOnboardingWizard)
  const settings = useVoxDeckStore((s) => s.settings)
  const clips = useVoxDeckStore((s) => s.clips)
  const categories = useVoxDeckStore((s) => s.categories)
  const ffmpegAvailable = useVoxDeckStore((s) => s.ffmpegAvailable)
  const dataDirectory = useVoxDeckStore((s) => s.dataDirectory)
  const isElevated = useVoxDeckStore((s) => s.isElevated)
  const updateSettings = useVoxDeckStore((s) => s.updateSettings)
  const updateCategory = useVoxDeckStore((s) => s.updateCategory)
  const normalizeAllClips = useVoxDeckStore((s) => s.normalizeAllClips)
  const showToast = useVoxDeckStore((s) => s.showToast)
  const updateState = useVoxDeckStore((s) => s.updateState)
  const t = useT(settings.language)

  const [includeAudioInBackup, setIncludeAudioInBackup] = useState(true)
  const [normalizingAll, setNormalizingAll] = useState(false)
  const [confirmingImport, setConfirmingImport] = useState(false)
  const [copiedRepo, setCopiedRepo] = useState(false)

  const handleCopyRepo = async () => {
    try {
      await navigator.clipboard.writeText(REPO_URL)
      setCopiedRepo(true)
      showToast(t.copiedLink)
      window.setTimeout(() => setCopiedRepo(false), 1800)
    } catch {
      openExternal(REPO_URL)
    }
  }

  const hkConflict = (field: GlobalHotkeyField) => findGlobalHotkeyConflict(field, settings, clips, categories, t)

  const handleExport = async () => {
    const res = await callSafe(api.exportBackupDialog(includeAudioInBackup))
    if (res?.exported) showToast(t.backupExported)
  }

  const handleImport = async () => {
    if (!confirmingImport) {
      setConfirmingImport(true)
      window.setTimeout(() => setConfirmingImport(false), 3000)
      return
    }
    setConfirmingImport(false)
    const res = await callSafe(api.importBackupDialog())
    if (res?.imported) showToast(t.backupImported)
  }

  const pages: { id: SettingsPage; label: string; icon: typeof Settings2 }[] = [
    { id: 'general', label: t.general, icon: Settings2 },
    { id: 'hotkeys', label: t.hotkeys, icon: Keyboard },
    { id: 'audio', label: t.audio, icon: AudioLines },
    { id: 'tts', label: t.tts, icon: MessageSquareText },
    { id: 'remote', label: t.remote, icon: Smartphone },
    { id: 'about', label: t.aboutUpdates, icon: Info },
  ]

  return (
    <Modal open={show} title={t.settings} onClose={() => setShow(false)} width={800} height={680}>
      <nav className="w-[168px] shrink-0 border-r border-subtle p-2 flex flex-col gap-0.5 overflow-y-auto" aria-label={t.settings}>
        {pages.map(({ id, label, icon: Icon }) => (
          <button
            key={id}
            type="button"
            onClick={() => setPage(id)}
            aria-current={page === id ? 'page' : undefined}
            className={`h-8 px-2.5 rounded-md flex items-center gap-2.5 text-[12.5px] text-left cursor-pointer transition-colors ${
              page === id ? 'bg-[var(--bg-hover)] text-primary font-medium' : 'text-secondary hover-surface'
            }`}
          >
            <Icon className={`w-4 h-4 shrink-0 ${page === id ? 'text-accent' : ''}`} />
            <span className="truncate">{label}</span>
          </button>
        ))}
      </nav>
      <div key={page} className="flex-1 min-w-0 overflow-y-auto animate-panel-in">
        {page === 'general' && (
          <>
            <Section title={t.general}>
              <Row label={t.languageLabel}>
                <div className="seg">
                  <button
                    type="button"
                    data-active={settings.language === 'zh-CN'}
                    onClick={() => void updateSettings({ language: 'zh-CN' }, true)}
                    className="seg-item"
                  >
                    中文
                  </button>
                  <button
                    type="button"
                    data-active={settings.language === 'en-US'}
                    onClick={() => void updateSettings({ language: 'en-US' }, true)}
                    className="seg-item"
                  >
                    English
                  </button>
                </div>
              </Row>
              <Row label={t.themeLabel}>
                <div className="seg">
                  <button
                    type="button"
                    data-active={settings.theme === 'dark'}
                    onClick={() => void updateSettings({ theme: 'dark' }, true)}
                    className="seg-item"
                  >
                    <Moon className="w-3 h-3" />
                    <span>{t.themeDark}</span>
                  </button>
                  <button
                    type="button"
                    data-active={settings.theme === 'light'}
                    onClick={() => void updateSettings({ theme: 'light' }, true)}
                    className="seg-item"
                  >
                    <Sun className="w-3 h-3" />
                    <span>{t.themeLight}</span>
                  </button>
                </div>
              </Row>
              <Row label={t.closeBehaviorLabel}>
                <Select
                  value={settings.closeBehavior}
                  onChange={(v) => {
                    const closeBehavior = v as CloseBehavior
                    void updateSettings(
                      {
                        closeBehavior,
                        minimizeToTray: closeBehavior === 'MinimizeToTray',
                      },
                      true,
                    )
                  }}
                  className="w-[150px]"
                >
                  <option value="Ask">{t.closeBehaviors.Ask}</option>
                  <option value="MinimizeToTray">{t.closeBehaviors.MinimizeToTray}</option>
                  <option value="Exit">{t.closeBehaviors.Exit}</option>
                </Select>
              </Row>
              <Row label={t.showPadWaveforms}>
                <Toggle
                  checked={settings.showPadWaveforms}
                  onChange={(showPadWaveforms) => void updateSettings({ showPadWaveforms }, true)}
                />
              </Row>
              <Row label={t.launchOnStartup}>
                <Toggle checked={settings.launchOnStartup} onChange={(launchOnStartup) => void updateSettings({ launchOnStartup }, true)} />
              </Row>
              <Row label={t.copyOnImport}>
                <Toggle
                  checked={settings.copyFilesToLibrary}
                  onChange={(copyFilesToLibrary) => void updateSettings({ copyFilesToLibrary }, true)}
                />
              </Row>
              <Row label={t.ffmpeg} hint={ffmpegAvailable ? undefined : t.onboardingFfmpegDesc}>
                <FfmpegInstaller compact />
              </Row>
              {dataDirectory && (
                <Row label={t.dataFolder}>
                  <span className="text-[12px] text-muted truncate max-w-[240px]" title={dataDirectory}>
                    {dataDirectory}
                  </span>
                  <button
                    type="button"
                    onClick={() => void callSafe(api.openDataFolder())}
                    title={t.openDataFolder}
                    className="icon-btn w-7 h-7"
                  >
                    <FolderOpen className="w-3.5 h-3.5" />
                  </button>
                </Row>
              )}
              <div className="pt-1">
                <button
                  type="button"
                  onClick={() => {
                    setShow(false)
                    setShowOnboardingWizard(true)
                  }}
                  className="text-[12px] text-accent hover:underline cursor-pointer"
                >
                  {t.runSetup}
                </button>
              </div>
            </Section>

            <Section title={t.backup}>
              <Row label={t.includeAudio}>
                <Toggle checked={includeAudioInBackup} onChange={setIncludeAudioInBackup} />
              </Row>
              <div className="flex items-center gap-2 pt-2">
                <button type="button" onClick={() => void handleExport()} className="btn btn-outline">
                  <Download className="w-3.5 h-3.5" />
                  <span>{t.exportBackup}</span>
                </button>
                <button
                  type="button"
                  onClick={() => void handleImport()}
                  className={confirmingImport ? 'btn btn-danger' : 'btn btn-outline'}
                >
                  <FolderUp className="w-3.5 h-3.5" />
                  <span>{confirmingImport ? t.importBackupConfirm : t.importBackup}</span>
                </button>
              </div>
            </Section>
          </>
        )}
        {page === 'hotkeys' && (
          <>
            <Section title={t.hotkeys}>
              <Row label={t.hkStopAll}>
                <HotkeyInput
                  value={settings.stopAllHotkey}
                  conflictLabel={hkConflict('stopAllHotkey')}
                  onChange={(stopAllHotkey) => void updateSettings({ stopAllHotkey }, true)}
                />
              </Row>
              <Row label={t.hkMicMute}>
                <HotkeyInput
                  value={settings.toggleMicMuteHotkey}
                  conflictLabel={hkConflict('toggleMicMuteHotkey')}
                  onChange={(toggleMicMuteHotkey) => void updateSettings({ toggleMicMuteHotkey }, true)}
                />
              </Row>
              <Row label={t.micMode}>
                <div className="seg">
                  <button
                    type="button"
                    data-active={settings.micInputMode !== 'PushToTalk'}
                    onClick={() => void updateSettings({ micInputMode: 'Open' }, true)}
                    className="seg-item"
                  >
                    {t.micModeOpen}
                  </button>
                  <button
                    type="button"
                    data-active={settings.micInputMode === 'PushToTalk'}
                    onClick={() => void updateSettings({ micInputMode: 'PushToTalk' }, true)}
                    className="seg-item"
                  >
                    {t.micModePtt}
                  </button>
                </div>
              </Row>
              <Row label={t.hkMicPtt} hint={t.hkMicPttHint}>
                <HotkeyInput
                  value={settings.micPushToTalkHotkey}
                  conflictLabel={hkConflict('micPushToTalkHotkey')}
                  onChange={(micPushToTalkHotkey) => void updateSettings({ micPushToTalkHotkey }, true)}
                />
              </Row>
              {settings.micInputMode === 'PushToTalk' && (
                <>
                  <SliderRow
                    label={t.micPttRelease}
                    hint={t.micPttReleaseHint}
                    value={settings.micPushToTalkReleaseMs}
                    min={0}
                    max={500}
                    step={25}
                    format={(v) => `${v} ms`}
                    onChange={(micPushToTalkReleaseMs) => void updateSettings({ micPushToTalkReleaseMs }, true)}
                  />
                  <Row label={t.micPttCue} hint={t.micPttCueHint}>
                    <Toggle
                      checked={settings.micPushToTalkCueEnabled}
                      onChange={(micPushToTalkCueEnabled) => void updateSettings({ micPushToTalkCueEnabled }, true)}
                    />
                  </Row>
                </>
              )}
              <Row label={t.hkSoundboardMute}>
                <HotkeyInput
                  value={settings.toggleSoundboardMuteHotkey}
                  conflictLabel={hkConflict('toggleSoundboardMuteHotkey')}
                  onChange={(toggleSoundboardMuteHotkey) => void updateSettings({ toggleSoundboardMuteHotkey }, true)}
                />
              </Row>
              <Row label={t.hkNextPage}>
                <HotkeyInput
                  value={settings.nextCategoryHotkey}
                  conflictLabel={hkConflict('nextCategoryHotkey')}
                  onChange={(nextCategoryHotkey) => void updateSettings({ nextCategoryHotkey }, true)}
                />
              </Row>
              <Row label={t.hkPreviousPage}>
                <HotkeyInput
                  value={settings.previousCategoryHotkey}
                  conflictLabel={hkConflict('previousCategoryHotkey')}
                  onChange={(previousCategoryHotkey) => void updateSettings({ previousCategoryHotkey }, true)}
                />
              </Row>
              <Row label={t.hkPlayRandom} hint={t.hkPlayRandomHint}>
                <HotkeyInput
                  value={settings.playRandomHotkey}
                  conflictLabel={hkConflict('playRandomHotkey')}
                  onChange={(playRandomHotkey) => void updateSettings({ playRandomHotkey }, true)}
                />
              </Row>
              <Row label={t.ttsHotkey} hint={t.ttsHotkeyHint}>
                <HotkeyInput
                  value={settings.ttsHotkey}
                  conflictLabel={hkConflict('ttsHotkey')}
                  onChange={(ttsHotkey) => void updateSettings({ ttsHotkey }, true)}
                />
              </Row>
              <Row label={t.scopeHotkeys} hint={t.scopeHotkeysHint}>
                <Toggle
                  checked={settings.scopeHotkeysToCategory}
                  onChange={(scopeHotkeysToCategory) => void updateSettings({ scopeHotkeysToCategory }, true)}
                />
              </Row>
              <Row label={t.randomizeSharedHotkeys} hint={t.randomizeSharedHotkeysHint}>
                <Toggle
                  checked={settings.randomizeSharedHotkeys}
                  onChange={(randomizeSharedHotkeys) => void updateSettings({ randomizeSharedHotkeys }, true)}
                />
              </Row>
              <Row label={t.hotkeyOverlay} hint={t.hotkeyOverlayHint}>
                <Toggle
                  checked={settings.hotkeyOverlayEnabled}
                  onChange={(hotkeyOverlayEnabled) => void updateSettings({ hotkeyOverlayEnabled }, true)}
                />
              </Row>
              <Row label={t.hotkeyCue} hint={t.hotkeyCueHint}>
                <Toggle
                  checked={settings.hotkeyCueEnabled}
                  onChange={(hotkeyCueEnabled) => void updateSettings({ hotkeyCueEnabled }, true)}
                />
              </Row>
            </Section>

            {categories.length > 0 && (
              <Section title={t.categoryHotkeys}>
                <p className="text-[12px] text-muted leading-snug pb-1.5">{t.categoryHotkeysHint}</p>
                {categories.map((cat) => (
                  <Row
                    key={cat.id}
                    label={
                      <span className="inline-flex items-center gap-2">
                        <span className="w-2 h-2 rounded-full shrink-0" style={{ backgroundColor: cat.color }} />
                        <span className="truncate">{cat.name}</span>
                      </span>
                    }
                  >
                    <HotkeyInput
                      value={cat.hotkey ?? ''}
                      conflictLabel={findCategoryHotkeyConflict(cat.hotkey, cat.id, settings, clips, categories, t)}
                      onChange={(hotkey) => void updateCategory({ ...cat, hotkey })}
                    />
                  </Row>
                ))}
              </Section>
            )}

            <Section title={t.adminPrivilege}>
              <Row label={isElevated ? t.adminRunning : t.adminHint}>
                {isElevated ? (
                  <span className="inline-flex items-center gap-1.5 text-[12px] text-success">
                    <Shield className="w-3.5 h-3.5" />
                    <span>OK</span>
                  </span>
                ) : (
                  <button type="button" onClick={() => void callSafe(api.restartAsAdmin())} className="btn btn-outline h-7 shrink-0">
                    <Shield className="w-3.5 h-3.5 text-accent" />
                    <span>{t.restartAsAdmin}</span>
                  </button>
                )}
              </Row>
            </Section>
          </>
        )}
        {page === 'audio' && (
          <>
            <Section title={t.audio}>
              <Row label={t.audioDevices}>
                <button
                  type="button"
                  onClick={() => {
                    setShow(false)
                    setShowRoutingModal(true)
                  }}
                  className="btn btn-outline h-7"
                >
                  {t.configure}
                </button>
              </Row>
              <Row label={t.musicProcessing} hint={t.musicPresets[settings.musicPreset]}>
                <button
                  type="button"
                  onClick={() => {
                    setMusicReturnToSettings(true)
                    setShow(false)
                    setShowMusicModal(true)
                  }}
                  className="btn btn-outline h-7"
                >
                  {t.configure}
                </button>
              </Row>
              <Row label={t.noiseGateEnabledLabel}>
                <Toggle
                  checked={settings.noiseGateEnabled}
                  onChange={(noiseGateEnabled) => void updateSettings({ noiseGateEnabled }, true)}
                />
              </Row>
              <SliderRow
                label={t.gateThreshold}
                value={settings.noiseGateThresholdDb}
                min={-70}
                max={-20}
                step={1}
                disabled={!settings.noiseGateEnabled}
                format={(v) => `${v} dB`}
                onChange={(noiseGateThresholdDb) => void updateSettings({ noiseGateThresholdDb })}
              />
              <Row label={t.ducking}>
                <Toggle checked={settings.duckingEnabled} onChange={(duckingEnabled) => void updateSettings({ duckingEnabled }, true)} />
              </Row>
              {settings.duckingEnabled && (
                <>
                  <SliderRow
                    label={t.duckingAmount}
                    value={settings.duckingAmountDb}
                    min={-24}
                    max={-3}
                    step={1}
                    format={(v) => `${v} dB`}
                    onChange={(duckingAmountDb) => void updateSettings({ duckingAmountDb })}
                  />
                  <SliderRow
                    label={t.duckingThreshold}
                    hint={t.duckingThresholdHint}
                    value={settings.duckingThresholdDb}
                    min={-55}
                    max={-20}
                    step={1}
                    format={(v) => `${v} dB`}
                    onChange={(duckingThresholdDb) => void updateSettings({ duckingThresholdDb })}
                    onDoubleClick={() => void updateSettings({ duckingThresholdDb: -38 }, true)}
                  />
                </>
              )}
              <Row label={t.transitionModeLabel}>
                <Select
                  value={settings.transitionMode}
                  onChange={(v) => void updateSettings({ transitionMode: v as TransitionMode }, true)}
                  className="w-[150px]"
                >
                  {(['None', 'FadeIn', 'FadeOut', 'FadeInOut'] as TransitionMode[]).map((m) => (
                    <option key={m} value={m}>
                      {t.transitionModes[m]}
                    </option>
                  ))}
                </Select>
              </Row>
              <SliderRow
                label={t.transitionDurationLabel}
                value={settings.transitionDurationSec}
                min={0.2}
                max={5.0}
                step={0.1}
                disabled={settings.transitionMode === 'None'}
                format={(v) => `${v.toFixed(1)} s`}
                onChange={(transitionDurationSec) => void updateSettings({ transitionDurationSec })}
              />
              <SliderRow
                label={t.normalizeTarget}
                value={settings.normalizeTargetDb}
                min={-24}
                max={-8}
                step={1}
                format={(v) => `${v} dB`}
                onChange={(normalizeTargetDb) => void updateSettings({ normalizeTargetDb })}
              />
              <Row label={t.autoNormalizeOnImport}>
                <Toggle
                  checked={settings.autoNormalizeOnImport}
                  onChange={(autoNormalizeOnImport) => void updateSettings({ autoNormalizeOnImport }, true)}
                />
              </Row>
              <div className="pt-1 flex justify-end">
                <button
                  type="button"
                  disabled={normalizingAll || clips.length === 0}
                  onClick={() => {
                    setNormalizingAll(true)
                    void normalizeAllClips().finally(() => setNormalizingAll(false))
                  }}
                  className="btn btn-outline h-7"
                >
                  {normalizingAll ? t.normalizingAll : t.normalizeAll}
                </button>
              </div>
            </Section>
          </>
        )}
        {page === 'tts' && <TtsSettings />}
        {page === 'remote' && <RemoteSettings />}
        {page === 'about' && (
          <>
            <div className="px-5 py-5 border-b border-subtle bg-[linear-gradient(180deg,var(--accent-soft)_0%,transparent_100%)]">
              <div className="flex items-start gap-4">
                <VoxDeckLogo className="w-14 h-14 shrink-0 drop-shadow-[0_6px_14px_rgba(234,88,12,0.28)]" />
                <div className="min-w-0 flex-1">
                  <div className="flex flex-wrap items-center gap-2">
                    <h3 className="text-[18px] font-semibold tracking-tight text-primary leading-none">VoxDeck</h3>
                    <span className="font-mono text-[11px] px-2 py-0.5 rounded-full bg-elevated border border-strong text-secondary tnum">
                      {updateState.currentVersion ? `v${updateState.currentVersion}` : 'dev'}
                    </span>
                  </div>
                  <p className="text-[12.5px] text-secondary mt-1.5 leading-snug">{t.aboutTagline}</p>
                  <div className="mt-3 flex flex-wrap items-center gap-2">
                    <button type="button" onClick={() => openExternal(REPO_URL)} className="btn btn-outline h-7 px-2.5 text-[12px]">
                      <GitHubIcon className="w-3.5 h-3.5" />
                      <span>{t.openGithub}</span>
                      <ExternalLink className="w-3 h-3 text-muted" />
                    </button>
                    <button type="button" onClick={() => openExternal(RELEASES_URL)} className="btn btn-outline h-7 px-2.5 text-[12px]">
                      <Tag className="w-3.5 h-3.5 text-secondary" />
                      <span>{t.releaseNotes}</span>
                    </button>
                    <button type="button" onClick={() => openExternal(ISSUES_URL)} className="btn btn-ghost h-7 px-2.5 text-[12px]">
                      <Bug className="w-3.5 h-3.5" />
                      <span>{t.reportIssue}</span>
                    </button>
                  </div>
                </div>
              </div>
            </div>

            <Section title={t.updates}>
              <Row
                label={`${t.version} ${updateState.currentVersion || '—'}`}
                hint={
                  {
                    notInstalled: t.updateNotInstalled,
                    idle: undefined,
                    checking: t.updateChecking,
                    upToDate: t.updateUpToDate,
                    downloading: t.updateDownloading(updateState.newVersion ?? '', Math.round(downloadRatio(updateState) * 100)),
                    ready: t.updateReady(updateState.newVersion ?? ''),
                    error: updateState.error ? `${t.updateError}: ${updateState.error}` : t.updateError,
                  }[updateState.status]
                }
              >
                {updateState.status === 'ready' ? (
                  <button type="button" onClick={() => void callSafe(api.applyUpdate())} className="btn btn-primary">
                    <RotateCcw className="w-3.5 h-3.5" />
                    <span>{t.restartToUpdate}</span>
                  </button>
                ) : (
                  <button
                    type="button"
                    disabled={
                      updateState.status === 'notInstalled' || updateState.status === 'checking' || updateState.status === 'downloading'
                    }
                    onClick={() => void callSafe(api.checkForUpdates())}
                    className="btn btn-outline disabled:opacity-45 disabled:pointer-events-none"
                  >
                    <RefreshCw className={`w-3.5 h-3.5 ${updateState.status === 'checking' ? 'animate-spin' : ''}`} />
                    <span>{t.checkForUpdates}</span>
                  </button>
                )}
              </Row>
              {updateState.status === 'downloading' && <UpdateProgress state={updateState} />}
            </Section>

            <Section title={t.legalAndLinks}>
              <Row label={t.repositoryLabel}>
                <div className="flex items-center gap-1.5">
                  <button
                    type="button"
                    onClick={() => openExternal(REPO_URL)}
                    className="inline-flex items-center gap-1 font-mono text-[12px] text-accent hover:underline cursor-pointer"
                  >
                    <span>github.com/SumitaRinku/VoxDeck</span>
                    <ExternalLink className="w-3 h-3" />
                  </button>
                  <button
                    type="button"
                    onClick={() => void handleCopyRepo()}
                    title={REPO_URL}
                    className="icon-btn w-7 h-7"
                  >
                    {copiedRepo ? <Check className="w-3.5 h-3.5 text-success" /> : <Copy className="w-3.5 h-3.5" />}
                  </button>
                </div>
              </Row>
              <Row label={t.licenseLabel} hint={t.licenseValue}>
                <button
                  type="button"
                  onClick={() => openExternal(LICENSE_URL)}
                  className="inline-flex items-center gap-1 text-[12px] text-secondary hover:text-primary hover:underline cursor-pointer"
                >
                  <Scale className="w-3.5 h-3.5" />
                  <span>{t.viewLicense}</span>
                </button>
              </Row>
              <div className="pt-2.5 mt-2 border-t border-subtle flex items-center justify-between gap-2 text-[11.5px] text-muted">
                <span>Copyright © 2026 SumitaRinku</span>
              </div>
            </Section>
          </>
        )}
      </div>
    </Modal>
  )
}
