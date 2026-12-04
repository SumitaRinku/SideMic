import { useEffect, useMemo, useState } from 'react'
import { Check, Download, Loader2, Play, Plus, RefreshCw, Trash2, X } from 'lucide-react'
import { api } from '../api/bridge'
import { callSafe } from '../lib/bridgeCall'
import { useT } from '../i18n/translations'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import type { AppSettings, NeuralPackState, TtsRole } from '../types/voxdeck'
import { HotkeyInput } from './HotkeyInput'
import { Row, Section, Select, SliderRow } from './ui'
import { engineLabel, formatMb, roleSummary, useTtsVoices, voiceDisplayName, voiceLanguage } from './tts'

type T = ReturnType<typeof useT>

/** Settings › Text to speech: voice packs, picking a voice by ear, tuning it, and saved characters. */
export function TtsSettings() {
  const settings = useVoxDeckStore((s) => s.settings)
  const updateSettings = useVoxDeckStore((s) => s.updateSettings)
  const packs = useVoxDeckStore((s) => s.neuralPacks)
  const loadPacks = useVoxDeckStore((s) => s.loadNeuralPacks)
  const t = useT(settings.language)
  const { voices, effectiveId, loaded, reload } = useTtsVoices(settings.ttsVoiceId)
  const [previewing, setPreviewing] = useState<string | null>(null)
  const [engine, setEngine] = useState('all')
  const [gender, setGender] = useState('all')

  useEffect(() => {
    void loadPacks()
  }, [loadPacks])

  // Tuning by hand means the settings no longer match a saved character.
  const tune = (partial: Partial<AppSettings>, immediate = false) =>
    void updateSettings({ ...partial, ttsActiveRoleId: '' }, immediate)

  const preview = async (voiceId: string) => {
    setPreviewing(voiceId)
    await callSafe(api.ttsSpeak(t.ttsPreviewText, { preview: true, voiceId, rate: settings.ttsRate, pitch: settings.ttsPitch }))
    setPreviewing(null)
  }

  const engines = useMemo(() => [...new Set(voices.map((v) => v.engine))], [voices])
  const shown = voices.filter(
    (v) => (engine === 'all' || v.engine === engine) && (gender === 'all' || v.gender === gender)
  )
  const genderLabel = (g: string) => (g === 'Female' ? t.ttsFemale : g === 'Male' ? t.ttsMale : '')
  const signed = (v: number) => (v > 0 ? `+${v}` : String(v))
  const anyNeural = packs.some((p) => p.installed)

  return (
    <>
      <Section title={t.ttsPacks}>
        <p className="text-[12px] text-muted leading-snug pb-2">{t.ttsPacksHint}</p>
        {(['kokoro', 'aishell3'] as const).map((id) => {
          const pack = packs.find((p) => p.id === id)
          return pack ? <PackRow key={id} pack={pack} t={t} /> : null
        })}
      </Section>

      <Section
        title={t.tts}
        action={
          <div className="flex gap-1">
            <button type="button" onClick={reload} title={t.ttsRefresh} className="icon-btn">
              <RefreshCw className="w-3.5 h-3.5" />
            </button>
            <button type="button" onClick={() => void callSafe(api.ttsOpenSystemVoices())} title={t.ttsAddVoicesHint} className="btn btn-outline h-7">
              <Plus className="w-3.5 h-3.5" />
              <span>{t.ttsAddVoices}</span>
            </button>
          </div>
        }
      >
        {loaded && voices.length === 0 ? (
          <p className="text-[12px] text-warning py-1">
            {t.ttsNoVoices} {t.ttsAddVoicesHint}
          </p>
        ) : (
          <>
            <div className="flex items-center gap-2 py-1.5">
              {engines.length > 1 && (
                <div className="seg">
                  {['all', ...engines].map((e) => (
                    <button key={e} type="button" className="seg-item" data-active={engine === e} onClick={() => setEngine(e)}>
                      {e === 'all' ? t.ttsAllEngines : engineLabel(e)}
                    </button>
                  ))}
                </div>
              )}
              <div className="seg">
                {['all', 'Female', 'Male'].map((g) => (
                  <button key={g} type="button" className="seg-item" data-active={gender === g} onClick={() => setGender(g)}>
                    {g === 'all' ? t.ttsAllGenders : genderLabel(g)}
                  </button>
                ))}
              </div>
              <span className="ml-auto text-[12px] text-muted tnum">{t.ttsVoiceCount(shown.length)}</span>
            </div>
            <div className="max-h-[248px] overflow-y-auto -mx-2 px-2 flex flex-col" role="radiogroup" aria-label={t.ttsVoice}>
              {shown.map((v) => {
                const selected = v.id === effectiveId
                return (
                  <div
                    key={v.id}
                    role="radio"
                    aria-checked={selected}
                    tabIndex={0}
                    onClick={() => tune({ ttsVoiceId: v.id }, true)}
                    onKeyDown={(e) => (e.key === 'Enter' || e.key === ' ') && tune({ ttsVoiceId: v.id }, true)}
                    className={`flex items-center gap-3 min-h-9 px-2 -mx-2 rounded-md cursor-pointer ${
                      selected ? 'bg-[var(--bg-hover)]' : 'hover-surface'
                    }`}
                  >
                    <span className="w-4 shrink-0 text-accent">{selected && <Check className="w-3.5 h-3.5" />}</span>
                    <span className="text-[13px] text-primary">{voiceDisplayName(v, t)}</span>
                    <span className="text-[12px] text-muted truncate">
                      {[engineLabel(v.engine), genderLabel(v.gender), voiceLanguage(v, settings.language)].filter(Boolean).join(' · ')}
                    </span>
                    <button
                      type="button"
                      onClick={(e) => {
                        e.stopPropagation()
                        void preview(v.id)
                      }}
                      disabled={previewing !== null}
                      title={`${t.ttsPreview} · ${t.ttsPreviewHint}`}
                      className="ml-auto icon-btn"
                    >
                      {previewing === v.id ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <Play className="w-3.5 h-3.5" />}
                    </button>
                  </div>
                )
              })}
            </div>
          </>
        )}

        <SliderRow
          label={t.ttsRate}
          value={settings.ttsRate}
          min={-10}
          max={10}
          step={1}
          format={signed}
          onChange={(ttsRate) => tune({ ttsRate })}
          onDoubleClick={() => tune({ ttsRate: 0 }, true)}
        />
        <SliderRow
          label={t.ttsPitch}
          value={settings.ttsPitch}
          min={-10}
          max={10}
          step={1}
          format={signed}
          onChange={(ttsPitch) => tune({ ttsPitch })}
          onDoubleClick={() => tune({ ttsPitch: 0 }, true)}
        />
        <SliderRow
          label={t.ttsVolume}
          value={settings.ttsVolume}
          min={0}
          max={100}
          step={1}
          format={(v) => `${v}%`}
          onChange={(ttsVolume) => tune({ ttsVolume })}
          onDoubleClick={() => tune({ ttsVolume: 100 }, true)}
        />
        <Row label={t.ttsPreview} hint={t.ttsPreviewHint}>
          <button type="button" onClick={() => void preview(effectiveId)} disabled={!effectiveId || previewing !== null} className="btn btn-outline">
            {previewing === effectiveId ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <Play className="w-3.5 h-3.5" />}
            <span>{t.ttsPreview}</span>
          </button>
        </Row>
        {anyNeural && (
          <Row label={t.ttsKeepAlive} hint={t.ttsKeepAliveHint}>
            <Select
              value={String(settings.ttsNeuralKeepAliveMin)}
              onChange={(v) => void updateSettings({ ttsNeuralKeepAliveMin: Number(v) }, true)}
              className="w-[110px]"
            >
              {[1, 5, 15, 60].map((n) => (
                <option key={n} value={n}>
                  {t.ttsMinutes(n)}
                </option>
              ))}
            </Select>
          </Row>
        )}
        <Row label={t.ttsHotkey} hint={t.ttsHotkeyHint}>
          <HotkeyInput value={settings.ttsHotkey} onChange={(ttsHotkey) => void updateSettings({ ttsHotkey }, true)} />
        </Row>
      </Section>

      <RolesSection />
    </>
  )
}

function PackRow({ pack, t }: { pack: NeuralPackState; t: T }) {
  const [confirming, setConfirming] = useState(false)
  const loadPacks = useVoxDeckStore((s) => s.loadNeuralPacks)
  const name = pack.id === 'kokoro' ? t.ttsKokoroName : t.ttsAishellName
  const desc = pack.id === 'kokoro' ? t.ttsKokoroDesc : t.ttsAishellDesc
  const ratio = pack.totalBytes > 0 ? pack.receivedBytes / pack.totalBytes : 0

  const status = pack.busy
    ? pack.stage === 'verifying'
      ? t.ttsVerifying
      : pack.stage === 'extracting'
        ? t.ttsExtracting
        : t.ttsDownloading(formatMb(pack.receivedBytes), formatMb(pack.totalBytes))
    : null

  return (
    <div className="flex items-center gap-3 py-2">
      <div className="min-w-0 flex-1">
        <div className="text-[13px] text-primary flex items-center gap-2">
          {name}
          {pack.installed && <span className="text-[11.5px] text-success">{t.ttsInstalled}</span>}
        </div>
        <div className="text-[12px] text-muted leading-snug">{desc}</div>
        {status && (
          <div className="mt-1.5 flex items-center gap-2">
            <span className="h-1 w-40 rounded-full bg-[var(--border-strong)] overflow-hidden">
              <span className="block h-full rounded-full bg-[var(--accent)]" style={{ width: `${Math.max(3, ratio * 100)}%` }} />
            </span>
            <span className="text-[11.5px] text-muted tnum">{status}</span>
          </div>
        )}
        {pack.error && <div className="mt-1 text-[12px] text-danger leading-snug">{pack.error}</div>}
      </div>
      {pack.busy ? (
        <button type="button" onClick={() => void callSafe(api.neuralTtsCancel(pack.id))} className="btn btn-outline h-7">
          <X className="w-3.5 h-3.5" />
          <span>{t.ttsCancel}</span>
        </button>
      ) : pack.installed ? (
        <button
          type="button"
          onClick={async () => {
            if (!confirming) {
              setConfirming(true)
              window.setTimeout(() => setConfirming(false), 3000)
              return
            }
            setConfirming(false)
            await callSafe(api.neuralTtsRemove(pack.id))
            void loadPacks()
          }}
          className={`btn h-7 ${confirming ? 'btn-danger' : 'btn-outline'}`}
        >
          <Trash2 className="w-3.5 h-3.5" />
          <span>{confirming ? t.ttsRemoveConfirm : t.ttsRemove}</span>
        </button>
      ) : (
        <button type="button" onClick={() => void callSafe(api.neuralTtsInstall(pack.id))} className="btn btn-outline h-7">
          <Download className="w-3.5 h-3.5" />
          <span>{pack.error ? t.ttsRetry : t.ttsDownload(formatMb(pack.downloadBytes))}</span>
        </button>
      )}
    </div>
  )
}

function RolesSection() {
  const settings = useVoxDeckStore((s) => s.settings)
  const updateSettings = useVoxDeckStore((s) => s.updateSettings)
  const showToast = useVoxDeckStore((s) => s.showToast)
  const t = useT(settings.language)
  const { voices, effectiveId } = useTtsVoices(settings.ttsVoiceId)
  const [name, setName] = useState('')
  const roles = settings.ttsRoles

  const save = () => {
    const trimmed = name.trim()
    if (!trimmed || !effectiveId) return
    const role: TtsRole = {
      id: crypto.randomUUID().replace(/-/g, ''),
      name: trimmed,
      voiceId: effectiveId,
      rate: settings.ttsRate,
      pitch: settings.ttsPitch,
      volume: settings.ttsVolume,
    }
    void updateSettings({ ttsRoles: [...roles, role], ttsActiveRoleId: role.id }, true)
    setName('')
    showToast(t.ttsRoleSaved(trimmed))
  }

  const apply = (role: TtsRole) =>
    void updateSettings(
      { ttsVoiceId: role.voiceId, ttsRate: role.rate, ttsPitch: role.pitch, ttsVolume: role.volume, ttsActiveRoleId: role.id },
      true
    )

  const remove = (role: TtsRole) =>
    void updateSettings(
      {
        ttsRoles: roles.filter((r) => r.id !== role.id),
        ttsActiveRoleId: settings.ttsActiveRoleId === role.id ? '' : settings.ttsActiveRoleId,
      },
      true
    )

  return (
    <Section title={t.ttsRoles}>
      <p className="text-[12px] text-muted leading-snug pb-2">{t.ttsRolesHint}</p>
      {roles.length === 0 ? (
        <p className="text-[12px] text-muted py-1">{t.ttsNoRoles}</p>
      ) : (
        <div className="flex flex-col">
          {roles.map((role) => {
            const active = role.id === settings.ttsActiveRoleId
            return (
              <div key={role.id} className={`flex items-center gap-3 min-h-10 px-2 -mx-2 rounded-md ${active ? 'bg-[var(--bg-hover)]' : ''}`}>
                <span className="w-4 shrink-0 text-accent">{active && <Check className="w-3.5 h-3.5" />}</span>
                <div className="min-w-0 flex-1">
                  <div className="text-[13px] text-primary truncate">{role.name}</div>
                  <div className="text-[12px] text-muted truncate">{roleSummary(role, voices, t)}</div>
                </div>
                {!active && (
                  <button type="button" onClick={() => apply(role)} className="btn btn-outline h-7">
                    {t.ttsUseRole}
                  </button>
                )}
                <button type="button" onClick={() => remove(role)} title={t.ttsRemove} className="icon-btn">
                  <Trash2 className="w-3.5 h-3.5" />
                </button>
              </div>
            )
          })}
        </div>
      )}
      <div className="flex gap-2 pt-2">
        <input
          value={name}
          maxLength={24}
          onChange={(e) => setName(e.target.value)}
          onKeyDown={(e) => e.key === 'Enter' && !e.nativeEvent.isComposing && save()}
          placeholder={t.ttsRoleName}
          className="field h-8 flex-1 min-w-0 select-text"
        />
        <button type="button" onClick={save} disabled={!name.trim() || !effectiveId} className="btn btn-outline h-8">
          <Plus className="w-3.5 h-3.5" />
          <span>{t.ttsSaveRole}</span>
        </button>
      </div>
    </Section>
  )
}
