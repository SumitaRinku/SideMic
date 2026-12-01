import { useState } from 'react'
import { Download, FolderUp } from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import { HotkeyInput } from './HotkeyInput'
import { Modal, Row, Section, SliderRow, Toggle } from './ui'

export function SettingsModal() {
  const show = useVoxDeckStore((s) => s.showSettingsModal)
  const setShow = useVoxDeckStore((s) => s.setShowSettingsModal)
  const setShowOnboardingWizard = useVoxDeckStore((s) => s.setShowOnboardingWizard)
  const settings = useVoxDeckStore((s) => s.settings)
  const ffmpegAvailable = useVoxDeckStore((s) => s.ffmpegAvailable)
  const dataDirectory = useVoxDeckStore((s) => s.dataDirectory)
  const updateSettings = useVoxDeckStore((s) => s.updateSettings)
  const showToast = useVoxDeckStore((s) => s.showToast)
  const t = useT(settings.language)

  const [includeAudioInBackup, setIncludeAudioInBackup] = useState(true)

  if (!show) return null

  const handleExport = async () => {
    const res = await api.exportBackupDialog(includeAudioInBackup)
    if (res.exported) showToast(t.backupExported)
  }

  const handleImport = async () => {
    const res = await api.importBackupDialog()
    if (res.imported) showToast(t.backupImported)
  }

  return (
    <Modal title={t.settings} onClose={() => setShow(false)} width={540}>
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
      </Section>

      <Section title={t.audio}>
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
      </Section>

      <Section title={t.general}>
        <Row label={t.minimizeToTray}>
          <Toggle checked={settings.minimizeToTray} onChange={(minimizeToTray) => void updateSettings({ minimizeToTray }, true)} />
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
    </Modal>
  )
}
