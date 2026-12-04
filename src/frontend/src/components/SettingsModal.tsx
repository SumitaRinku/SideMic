import { useState } from 'react'
import {
  AudioLines,
  Download,
  FolderUp,
  Info,
  Keyboard,
  MessageSquareText,
  RefreshCw,
  RotateCcw,
  Settings2,
  Smartphone,
} from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { callSafe } from '../lib/bridgeCall'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import type { CloseBehavior } from '../types/voxdeck'
import { HotkeyInput } from './HotkeyInput'
import { RemoteSettings } from './RemoteSettings'
import { TtsSettings } from './TtsSettings'
import { Modal, Row, Section, Select, SliderRow, Toggle } from './ui'
import { UpdateProgress, downloadRatio } from './UpdateProgress'

type Page = 'general' | 'hotkeys' | 'audio' | 'tts' | 'remote' | 'about'

// The page last looked at, kept while the app runs.
let lastPage: Page = 'general'

export function SettingsModal() {
  const show = useVoxDeckStore((s) => s.showSettingsModal)
  const setShow = useVoxDeckStore((s) => s.setShowSettingsModal)
  const setShowMusicModal = useVoxDeckStore((s) => s.setShowMusicModal)
  const setShowOnboardingWizard = useVoxDeckStore((s) => s.setShowOnboardingWizard)
  const settings = useVoxDeckStore((s) => s.settings)
  const clips = useVoxDeckStore((s) => s.clips)
  const ffmpegAvailable = useVoxDeckStore((s) => s.ffmpegAvailable)
  const dataDirectory = useVoxDeckStore((s) => s.dataDirectory)
  const updateSettings = useVoxDeckStore((s) => s.updateSettings)
  const normalizeAllClips = useVoxDeckStore((s) => s.normalizeAllClips)
  const showToast = useVoxDeckStore((s) => s.showToast)
  const updateState = useVoxDeckStore((s) => s.updateState)
  const t = useT(settings.language)

  const [includeAudioInBackup, setIncludeAudioInBackup] = useState(true)
  const [normalizingAll, setNormalizingAll] = useState(false)
  const [page, setPageState] = useState<Page>(lastPage)
  const setPage = (p: Page) => {
    lastPage = p
    setPageState(p)
  }

  if (!show) return null

  const handleExport = async () => {
    const res = await callSafe(api.exportBackupDialog(includeAudioInBackup))
    if (res?.exported) showToast(t.backupExported)
  }

  const handleImport = async () => {
    const res = await callSafe(api.importBackupDialog())
    if (res?.imported) showToast(t.backupImported)
  }

  const pages: { id: Page; label: string; icon: typeof Settings2 }[] = [
    { id: 'general', label: t.general, icon: Settings2 },
    { id: 'hotkeys', label: t.hotkeys, icon: Keyboard },
    { id: 'audio', label: t.audio, icon: AudioLines },
    { id: 'tts', label: t.tts, icon: MessageSquareText },
    { id: 'remote', label: t.remote, icon: Smartphone },
    { id: 'about', label: t.aboutUpdates, icon: Info },
  ]

  return (
    <Modal title={t.settings} onClose={() => setShow(false)} width={800} height={680}>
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
      <div key={page} className="flex-1 min-w-0 overflow-y-auto">
        {page === 'general' && (
          <>
            <Section title={t.general}>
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
              <Row label={t.ffmpeg}>
                <span className={`text-[12px] ${ffmpegAvailable ? 'text-secondary' : 'text-muted'}`}>
                  {ffmpegAvailable ? t.ffmpegFound : t.ffmpegMissing}
                </span>
              </Row>
              {dataDirectory && (
                <Row label={t.dataFolder}>
                  <span className="text-[12px] text-muted truncate max-w-[280px]" title={dataDirectory}>
                    {dataDirectory}
                  </span>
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
          </>
        )}
        {page === 'hotkeys' && (
          <>
            <Section title={t.hotkeys}>
              <Row label={t.hkStopAll}>
                <HotkeyInput value={settings.stopAllHotkey} onChange={(stopAllHotkey) => void updateSettings({ stopAllHotkey }, true)} />
              </Row>
              <Row label={t.hkMicMute}>
                <HotkeyInput
                  value={settings.toggleMicMuteHotkey}
                  onChange={(toggleMicMuteHotkey) => void updateSettings({ toggleMicMuteHotkey }, true)}
                />
              </Row>
              <Row label={t.hkSoundboardMute}>
                <HotkeyInput
                  value={settings.toggleSoundboardMuteHotkey}
                  onChange={(toggleSoundboardMuteHotkey) => void updateSettings({ toggleSoundboardMuteHotkey }, true)}
                />
              </Row>
              <Row label={t.hkNextPage}>
                <HotkeyInput
                  value={settings.nextCategoryHotkey}
                  onChange={(nextCategoryHotkey) => void updateSettings({ nextCategoryHotkey }, true)}
                />
              </Row>
              <Row label={t.hkPreviousPage}>
                <HotkeyInput
                  value={settings.previousCategoryHotkey}
                  onChange={(previousCategoryHotkey) => void updateSettings({ previousCategoryHotkey }, true)}
                />
              </Row>
              <Row label={t.scopeHotkeys} hint={t.scopeHotkeysHint}>
                <Toggle
                  checked={settings.scopeHotkeysToCategory}
                  onChange={(scopeHotkeysToCategory) => void updateSettings({ scopeHotkeysToCategory }, true)}
                />
              </Row>
            </Section>
          </>
        )}
        {page === 'audio' && (
          <>
            <Section title={t.audio}>
              <Row label={t.musicProcessing} hint={t.musicPresets[settings.musicPreset]}>
                <button
                  type="button"
                  onClick={() => {
                    setShow(false)
                    setShowMusicModal(true)
                  }}
                  className="btn btn-outline h-7"
                >
                  {t.configure}
                </button>
              </Row>
              <SliderRow
                label={t.gateThreshold}
                value={settings.noiseGateThresholdDb}
                min={-70}
                max={-20}
                step={1}
                format={(v) => `${v} dB`}
                onChange={(noiseGateThresholdDb) => void updateSettings({ noiseGateThresholdDb })}
              />
              <Row label={t.ducking}>
                <Toggle checked={settings.duckingEnabled} onChange={(duckingEnabled) => void updateSettings({ duckingEnabled }, true)} />
              </Row>
              {settings.duckingEnabled && (
                <SliderRow
                  label={t.duckingAmount}
                  value={settings.duckingAmountDb}
                  min={-24}
                  max={-3}
                  step={1}
                  format={(v) => `${v} dB`}
                  onChange={(duckingAmountDb) => void updateSettings({ duckingAmountDb })}
                />
              )}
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
            <Section title={t.aboutUpdates}>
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

            <Section title={t.backup}>
              <Row label={t.includeAudio}>
                <Toggle checked={includeAudioInBackup} onChange={setIncludeAudioInBackup} />
              </Row>
              <div className="flex items-center gap-2 pt-2">
                <button type="button" onClick={() => void handleExport()} className="btn btn-outline">
                  <Download className="w-3.5 h-3.5" />
                  <span>{t.exportBackup}</span>
                </button>
                <button type="button" onClick={() => void handleImport()} className="btn btn-outline">
                  <FolderUp className="w-3.5 h-3.5" />
                  <span>{t.importBackup}</span>
                </button>
              </div>
            </Section>
          </>
        )}
      </div>
    </Modal>
  )
}
