import { useT } from '../i18n/translations'
import { useSideMicStore } from '../store/useSideMicStore'
import type { AppSettings, MusicProcessingPreset } from '../types/sidemic'
import { Modal, Row, Section, SliderRow, StatusNote, Toggle } from './ui'

const PRESETS: MusicProcessingPreset[] = ['Off', 'VoiceChat', 'Warm', 'Clarity', 'Custom']

const PRESET_VALUES: Record<
  Exclude<MusicProcessingPreset, 'Off' | 'Custom'>,
  Pick<
    AppSettings,
    | 'musicHighPassHz'
    | 'musicHighCutEnabled'
    | 'musicBassDb'
    | 'musicMidDb'
    | 'musicTrebleDb'
    | 'musicCompressorEnabled'
    | 'musicCompressorStrength'
    | 'musicLimiterEnabled'
    | 'musicLimiterCeilingDb'
  >
> = {
  VoiceChat: {
    musicHighPassHz: 80,
    musicHighCutEnabled: true,
    musicBassDb: -1.5,
    musicMidDb: 1.0,
    musicTrebleDb: -1.0,
    musicCompressorEnabled: true,
    musicCompressorStrength: 0.45,
    musicLimiterEnabled: true,
    musicLimiterCeilingDb: -1.5,
  },
  Warm: {
    musicHighPassHz: 70,
    musicHighCutEnabled: true,
    musicBassDb: 1.0,
    musicMidDb: -2.5,
    musicTrebleDb: -2.0,
    musicCompressorEnabled: true,
    musicCompressorStrength: 0.35,
    musicLimiterEnabled: true,
    musicLimiterCeilingDb: -1.5,
  },
  Clarity: {
    musicHighPassHz: 75,
    musicHighCutEnabled: false,
    musicBassDb: -1.0,
    musicMidDb: 1.5,
    musicTrebleDb: 2.0,
    musicCompressorEnabled: true,
    musicCompressorStrength: 0.3,
    musicLimiterEnabled: true,
    musicLimiterCeilingDb: -1.0,
  },
}

const signedDb = (v: number) => `${v > 0 ? '+' : ''}${v.toFixed(1)} dB`

export function MusicProcessorModal() {
  const show = useSideMicStore((s) => s.showMusicModal)
  const setShow = useSideMicStore((s) => s.setShowMusicModal)
  const returnToSettings = useSideMicStore((s) => s.musicReturnToSettings)
  const setReturnToSettings = useSideMicStore((s) => s.setMusicReturnToSettings)
  const openSettingsAt = useSideMicStore((s) => s.openSettingsAt)
  const settings = useSideMicStore((s) => s.settings)
  const updateSettings = useSideMicStore((s) => s.updateSettings)
  const t = useT(settings.language)

  const closeModal = () => {
    setShow(false)
    if (returnToSettings) {
      setReturnToSettings(false)
      openSettingsAt('audio')
    }
  }

  const selectPreset = (preset: MusicProcessingPreset) => {
    if (preset === 'Off' || preset === 'Custom') {
      void updateSettings({ musicPreset: preset }, true)
      return
    }
    void updateSettings({ musicPreset: preset, ...PRESET_VALUES[preset] }, true)
  }

  const updateCustom = (partial: Partial<AppSettings>, immediate = false) => {
    void updateSettings({ ...partial, musicPreset: 'Custom' }, immediate)
  }

  const isOff = settings.musicPreset === 'Off'

  return (
    <Modal
      open={show}
      title={t.musicProcessing}
      onClose={closeModal}
      width={560}
      footer={
        <>
          <span className="text-(length:--fs-11-5) text-muted">{t.musicPresets[settings.musicPreset]}</span>
          <button type="button" onClick={closeModal} className="btn btn-primary">
            {t.finish}
          </button>
        </>
      }
    >
      <Section title={t.musicPreset}>
        <div className="space-y-2.5">
          <div className="seg w-full">
            {PRESETS.map((preset) => (
              <button
                key={preset}
                type="button"
                data-active={settings.musicPreset === preset}
                onClick={() => selectPreset(preset)}
                className="seg-item flex-1"
              >
                {t.musicPresets[preset]}
              </button>
            ))}
          </div>
          <StatusNote tone={isOff ? 'warn' : 'ok'}>{t.musicPresetHints[settings.musicPreset]}</StatusNote>
          <p className="text-(length:--fs-11-5) text-muted leading-snug">{t.musicScopeHint}</p>
        </div>
      </Section>

      <Section title={t.musicFiltersEq}>
        <SliderRow
          label={t.musicHighPass}
          value={settings.musicHighPassHz}
          min={0}
          max={160}
          step={5}
          format={(v) => (v < 25 ? t.off : `${v} Hz`)}
          onChange={(musicHighPassHz) => updateCustom({ musicHighPassHz })}
          onDoubleClick={() => updateCustom({ musicHighPassHz: 0 }, true)}
        />
        <Row label={t.musicHighCut}>
          <Toggle
            checked={settings.musicHighCutEnabled}
            onChange={(musicHighCutEnabled) => updateCustom({ musicHighCutEnabled }, true)}
          />
        </Row>
        <SliderRow
          label={t.musicBass}
          value={settings.musicBassDb}
          min={-12}
          max={12}
          step={0.5}
          format={signedDb}
          onChange={(musicBassDb) => updateCustom({ musicBassDb })}
          onDoubleClick={() => updateCustom({ musicBassDb: 0 }, true)}
        />
        <SliderRow
          label={t.musicMid}
          value={settings.musicMidDb}
          min={-12}
          max={12}
          step={0.5}
          format={signedDb}
          onChange={(musicMidDb) => updateCustom({ musicMidDb })}
          onDoubleClick={() => updateCustom({ musicMidDb: 0 }, true)}
        />
        <SliderRow
          label={t.musicTreble}
          value={settings.musicTrebleDb}
          min={-12}
          max={12}
          step={0.5}
          format={signedDb}
          onChange={(musicTrebleDb) => updateCustom({ musicTrebleDb })}
          onDoubleClick={() => updateCustom({ musicTrebleDb: 0 }, true)}
        />
      </Section>

      <Section title={t.musicDynamics}>
        <Row label={t.musicCompressor}>
          <Toggle
            checked={settings.musicCompressorEnabled}
            onChange={(musicCompressorEnabled) => updateCustom({ musicCompressorEnabled }, true)}
          />
        </Row>
        <SliderRow
          label={t.musicCompressorStrength}
          value={settings.musicCompressorStrength}
          min={0}
          max={1}
          step={0.05}
          disabled={!settings.musicCompressorEnabled}
          format={(v) => `${Math.round(v * 100)}%`}
          onChange={(musicCompressorStrength) => updateCustom({ musicCompressorStrength })}
          onDoubleClick={() => updateCustom({ musicCompressorStrength: 0.45 }, true)}
        />
        <Row label={t.musicLimiter}>
          <Toggle
            checked={settings.musicLimiterEnabled}
            onChange={(musicLimiterEnabled) => updateCustom({ musicLimiterEnabled }, true)}
          />
        </Row>
        <SliderRow
          label={t.musicLimiterCeiling}
          value={settings.musicLimiterCeilingDb}
          min={-3.0}
          max={-0.3}
          step={0.1}
          disabled={!settings.musicLimiterEnabled}
          format={(v) => `${v.toFixed(1)} dB`}
          onChange={(musicLimiterCeilingDb) => updateCustom({ musicLimiterCeilingDb })}
          onDoubleClick={() => updateCustom({ musicLimiterCeilingDb: -1.5 }, true)}
        />
      </Section>
    </Modal>
  )
}
