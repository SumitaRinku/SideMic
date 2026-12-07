import { useEffect, useMemo, useRef, useState } from 'react'
import { Check, ChevronDown, ChevronRight, Download, FolderOpen, Loader2, Pencil, Play, Plus, RefreshCw, Search, Trash2, X } from 'lucide-react'
import { api, bridge } from '../api/bridge'
import { callSafe } from '../lib/bridgeCall'
import { findGlobalHotkeyConflict } from '../lib/hotkeyConflicts'
import { useT } from '../i18n/translations'
import { useSideMicStore } from '../store/useSideMicStore'
import type { AppSettings, CustomModelInfo, GsvImportRequest, GsvStatus, NeuralPackState, TtsRole, TtsVoice } from '../types/sidemic'
import { HotkeyInput } from './HotkeyInput'
import { Collapse, Row, Section, Select, SliderRow } from './ui'
import { engineLabel, formatMb, roleSummary, splitVoices, useTtsVoices, voiceDisplayName, voiceLanguage } from './tts'
import { HelpTip } from './HelpTip'

type T = ReturnType<typeof useT>
type Tab = 'voice' | 'roles' | 'sources'

// The tab last looked at, kept while the app runs.
let lastTab: Tab = 'voice'

/** Settings › Text to speech: voice packs, picking a voice by ear, tuning it, and saved characters. */
export function TtsSettings() {
  const settings = useSideMicStore((s) => s.settings)
  const clips = useSideMicStore((s) => s.clips)
  const categories = useSideMicStore((s) => s.categories)
  const updateSettings = useSideMicStore((s) => s.updateSettings)
  const packs = useSideMicStore((s) => s.neuralPacks)
  const loadPacks = useSideMicStore((s) => s.loadNeuralPacks)
  const t = useT(settings.language)
  const { voices, effectiveId, loaded, reload } = useTtsVoices(settings.ttsVoiceId)
  const [previewing, setPreviewing] = useState<string | null>(null)
  const [engine, setEngine] = useState('all')
  const [gender, setGender] = useState('all')
  const [langFilter, setLangFilter] = useState<'all' | 'zh' | 'en' | 'other'>('all')
  const [query, setQuery] = useState('')
  const [showAllVoices, setShowAllVoices] = useState(false)
  const [mirrorDraft, setMirrorDraft] = useState(settings.ttsDownloadMirror)
  const [tab, setTabState] = useState<Tab>(lastTab)
  const setTab = (next: Tab) => {
    lastTab = next
    setTabState(next)
  }

  useEffect(() => {
    setMirrorDraft(settings.ttsDownloadMirror)
  }, [settings.ttsDownloadMirror])

  const loadCustom = useSideMicStore((s) => s.loadCustomTts)
  const customCount = useSideMicStore((s) => s.customTts.models.length)

  useEffect(() => {
    void loadPacks()
    void loadCustom()
  }, [loadPacks, loadCustom])

  // Tuning by hand means the settings no longer match a saved character.
  const tune = (partial: Partial<AppSettings>, immediate = false) => void updateSettings({ ...partial, ttsActiveRoleId: '' }, immediate)

  const preview = async (voiceId: string) => {
    setPreviewing(voiceId)
    await callSafe(
      api.ttsSpeak(t.ttsPreviewText, {
        preview: true,
        voiceId,
        rate: settings.ttsRate,
        pitch: settings.ttsPitch,
      }),
    )
    setPreviewing(null)
  }

  const engines = useMemo(() => [...new Set(voices.map((v) => v.engine))], [voices])
  const langBucket = (v: TtsVoice): 'zh' | 'en' | 'other' => {
    const l = v.language.toLowerCase()
    if (l.startsWith('zh')) return 'zh'
    if (l.startsWith('en')) return 'en'
    return 'other'
  }
  const availableLangs = useMemo(() => {
    const buckets = new Set(voices.map(langBucket))
    return (['zh', 'en', 'other'] as const).filter((b) => buckets.has(b))
  }, [voices])

  const shown = useMemo(() => {
    const q = query.trim().toLowerCase()
    return voices.filter((v) => {
      if (engine !== 'all' && v.engine !== engine) return false
      if (gender !== 'all' && v.gender !== gender) return false
      if (langFilter !== 'all' && langBucket(v) !== langFilter) return false
      if (q) {
        const display = voiceDisplayName(v, t).toLowerCase()
        const langName = voiceLanguage(v, settings.language).toLowerCase()
        const hay = `${display} ${v.name} ${v.model ?? ''} ${langName} ${v.language}`.toLowerCase()
        if (!hay.includes(q)) return false
      }
      return true
    })
  }, [voices, engine, gender, langFilter, query, settings.language, t])
  const { featured, more } = useMemo(() => splitVoices(shown, effectiveId), [shown, effectiveId])
  const searching = query.trim().length > 0 || langFilter !== 'all'
  const visibleFeatured = searching ? shown : featured
  const visibleMore = searching ? [] : more
  const genderLabel = (g: string) => (g === 'Female' ? t.ttsFemale : g === 'Male' ? t.ttsMale : '')
  const signed = (v: number) => (v > 0 ? `+${v}` : String(v))
  const anyNeural = packs.some((p) => p.installed) || customCount > 0
  // An imported model with one voice is named after the model: say where it came from instead.
  const source = (v: TtsVoice) =>
    v.engine === 'custom' ? (v.name === v.model ? t.ttsImportedEngine : (v.model ?? '')) : engineLabel(v.engine)
  const renderVoiceRow = (v: TtsVoice) => {
    const selected = v.id === effectiveId
    return (
      <div
        key={v.id}
        role="radio"
        aria-checked={selected}
        tabIndex={0}
        onClick={() => tune({ ttsVoiceId: v.id }, true)}
        onKeyDown={(e) => {
          if (e.target !== e.currentTarget) return
          if (e.key === 'Enter' || e.key === ' ') {
            e.preventDefault()
            tune({ ttsVoiceId: v.id }, true)
          }
        }}
        className={`flex items-center gap-3 min-h-9 px-2 -mx-2 rounded-md cursor-pointer ${
          selected ? 'bg-[var(--bg-hover)]' : 'hover-surface'
        }`}
      >
        <span className="w-4 shrink-0 text-accent">{selected && <Check className="w-3.5 h-3.5" />}</span>
        <span className="text-(length:--fs-13) text-primary">{voiceDisplayName(v, t)}</span>
        <span className="text-(length:--fs-12) text-muted truncate">
          {[source(v), genderLabel(v.gender), voiceLanguage(v, settings.language)].filter(Boolean).join(' · ')}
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
  }

  const tabs: { id: Tab; label: string }[] = [
    { id: 'voice', label: t.ttsTabVoice },
    {
      id: 'roles',
      label: settings.ttsRoles.length ? `${t.ttsRoles} ${settings.ttsRoles.length}` : t.ttsRoles,
    },
    { id: 'sources', label: t.ttsTabSources },
  ]

  return (
    <>
      <div className="px-5 pt-4 pb-1">
        <div className="seg" role="tablist" aria-label={t.tts}>
          {tabs.map((x) => (
            <button
              key={x.id}
              type="button"
              role="tab"
              aria-selected={tab === x.id}
              className="seg-item"
              data-active={tab === x.id}
              onClick={() => setTab(x.id)}
            >
              {x.label}
            </button>
          ))}
        </div>
      </div>

      <div key={tab} className="animate-panel-in">
      {tab === 'voice' && (
        <>
          <Section
            title={t.ttsVoice}
            action={
              <div className="flex gap-1">
                <button type="button" onClick={reload} title={t.ttsRefresh} className="icon-btn">
                  <RefreshCw className="w-3.5 h-3.5" />
                </button>
                <button
                  type="button"
                  onClick={() => void callSafe(api.ttsOpenSystemVoices())}
                  title={t.ttsAddVoicesHint}
                  className="btn btn-outline h-7"
                >
                  <Plus className="w-3.5 h-3.5" />
                  <span>{t.ttsAddVoices}</span>
                </button>
              </div>
            }
          >
            {loaded && voices.length === 0 ? (
              <p className="text-(length:--fs-12) text-warning py-1">
                {t.ttsNoVoices} {t.ttsAddVoicesHint}
              </p>
            ) : (
              <>
                <div className="flex flex-wrap items-center gap-2 py-1.5">
                  <label className="field h-7 flex items-center gap-1.5 w-full sm:w-[210px] cursor-text pr-1">
                    <Search className="w-3.5 h-3.5 text-muted shrink-0" />
                    <input
                      type="text"
                      value={query}
                      onChange={(e) => setQuery(e.target.value)}
                      placeholder={t.ttsSearchPlaceholder}
                      className="flex-1 min-w-0 bg-transparent outline-none text-(length:--fs-12) text-primary placeholder:text-[var(--text-muted)] select-text"
                    />
                    {query && (
                      <button
                        type="button"
                        onClick={() => setQuery('')}
                        title={t.clearSearch}
                        className="icon-btn w-5 h-5 shrink-0"
                      >
                        <X className="w-3 h-3" />
                      </button>
                    )}
                  </label>
                  {availableLangs.length > 1 && (
                    <div className="seg">
                      {(['all', ...availableLangs] as const).map((l) => (
                        <button
                          key={l}
                          type="button"
                          className="seg-item"
                          data-active={langFilter === l}
                          onClick={() => setLangFilter(l)}
                        >
                          {l === 'all' ? t.ttsLangAll : l === 'zh' ? t.ttsLangZh : l === 'en' ? t.ttsLangEn : t.ttsLangOther}
                        </button>
                      ))}
                    </div>
                  )}
                  {engines.length > 1 && (
                    <div className="seg">
                      {['all', ...engines].map((e) => (
                        <button
                          key={e}
                          type="button"
                          className="seg-item"
                          data-active={engine === e}
                          onClick={() => {
                            setEngine(e)
                            setShowAllVoices(false)
                          }}
                        >
                          {e === 'all' ? t.ttsAllEngines : engineLabel(e, t.ttsImportedEngine)}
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
                  <span className="ml-auto text-(length:--fs-12) text-muted tnum">
                    {!showAllVoices && visibleMore.length > 0
                      ? t.ttsVoiceCountCollapsed(visibleFeatured.length, shown.length)
                      : t.ttsVoiceCount(shown.length)}
                  </span>
                </div>
                <div className="max-h-[280px] overflow-y-auto -mx-2 px-2 flex flex-col" role="radiogroup" aria-label={t.ttsVoice}>
                  {visibleFeatured.map(renderVoiceRow)}
                  {visibleMore.length > 0 && (
                    <button
                      type="button"
                      aria-expanded={showAllVoices}
                      onClick={() => setShowAllVoices((v) => !v)}
                      className="flex items-center gap-2 min-h-8 px-2 -mx-2 mt-1 rounded-md text-(length:--fs-12) text-secondary hover:text-primary hover-surface cursor-pointer"
                    >
                      {showAllVoices ? <ChevronDown className="w-3.5 h-3.5 text-muted" /> : <ChevronRight className="w-3.5 h-3.5 text-muted" />}
                      <span>{showAllVoices ? t.ttsFewerVoices : t.ttsMoreVoices(visibleMore.length)}</span>
                    </button>
                  )}
                  {showAllVoices && visibleMore.map(renderVoiceRow)}
                </div>
              </>
            )}
          </Section>

          <Section title={t.ttsTuning}>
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
            <Row label={t.ttsPreviewRow}>
              <button
                type="button"
                onClick={() => void preview(effectiveId)}
                disabled={!effectiveId || previewing !== null}
                className="btn btn-outline"
              >
                {previewing === effectiveId ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <Play className="w-3.5 h-3.5" />}
                <span>{t.ttsPreview}</span>
              </button>
            </Row>
          </Section>

          <Section title={t.ttsOptions}>
            {anyNeural && (
              <Row label={t.ttsKeepAlive} help={t.ttsKeepAliveHelp}>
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
            <Row label={t.ttsHotkey} help={t.ttsHotkeyHelp}>
              <HotkeyInput
                value={settings.ttsHotkey}
                conflictLabel={findGlobalHotkeyConflict('ttsHotkey', settings, clips, categories, t)}
                onChange={(ttsHotkey) => void updateSettings({ ttsHotkey }, true)}
              />
            </Row>
          </Section>
        </>
      )}

      {tab === 'roles' && <RolesSection />}

      {tab === 'sources' && (
        <>
          <Section title={t.ttsPacks} help={t.ttsPacksHelp}>
            {(['kokoro', 'aishell3'] as const).map((id) => {
              const pack = packs.find((p) => p.id === id)
              return pack ? <PackRow key={id} pack={pack} t={t} /> : null
            })}
            <Row label={t.ttsMirror} help={t.ttsMirrorHelp}>
              <div className="flex items-center gap-1.5">
                <input
                  value={mirrorDraft}
                  onChange={(e) => setMirrorDraft(e.target.value)}
                  onBlur={() => {
                    const trimmed = mirrorDraft.trim()
                    setMirrorDraft(trimmed)
                    if (trimmed !== settings.ttsDownloadMirror) {
                      void updateSettings({ ttsDownloadMirror: trimmed }, true)
                    }
                  }}
                  onKeyDown={(e) => {
                    if (e.key === 'Enter') e.currentTarget.blur()
                  }}
                  placeholder="https://gh-proxy.com/"
                  className="field h-8 w-[200px] text-(length:--fs-12) select-text"
                />
                {mirrorDraft && (
                  <button
                    type="button"
                    onClick={() => {
                      setMirrorDraft('')
                      void updateSettings({ ttsDownloadMirror: '' }, true)
                    }}
                    title={t.clear}
                    className="icon-btn w-7 h-7"
                  >
                    <X className="w-3.5 h-3.5" />
                  </button>
                )}
              </div>
            </Row>
          </Section>

          <CustomModelsSection t={t} />
        </>
      )}
      </div>
    </>
  )
}

function CustomModelsSection({ t }: { t: T }) {
  const { models, import: state } = useSideMicStore((s) => s.customTts)
  const setCustom = useSideMicStore((s) => s.setCustomTts)
  const [gsvOpen, setGsvOpen] = useState(false)
  const stage =
    state.stage === 'runtime'
      ? t.ttsImportRuntime
      : state.stage === 'starting'
        ? t.gsvStartingHint
        : state.stage === 'checking'
          ? t.ttsImportChecking
          : t.ttsImportCopying
  const anyGsv = models.some((m) => m.kind === 'gpt-sovits')

  const startImport = async () => {
    const next = await callSafe(api.customTtsImport())
    if (next) setCustom(next)
  }

  return (
    <>
      <Section title={t.ttsCustom} help={t.ttsCustomHelp}>
        <div className="flex flex-wrap gap-2 py-2">
          <button
            type="button"
            onClick={() => void startImport()}
            disabled={state.busy}
            title={t.ttsImportOnnxHint}
            className="btn btn-outline h-7"
          >
            {state.busy ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <FolderOpen className="w-3.5 h-3.5" />}
            <span>{t.ttsImport}</span>
          </button>
          <button
            type="button"
            onClick={() => setGsvOpen((o) => !o)}
            disabled={state.busy}
            className="btn btn-outline h-7"
            aria-expanded={gsvOpen}
          >
            <Plus className="w-3.5 h-3.5" />
            <span>{t.gsvImport}</span>
          </button>
        </div>
        {state.busy && (
          <p className="text-(length:--fs-12) text-muted py-1 flex items-center gap-2">
            <Loader2 className="w-3.5 h-3.5 animate-spin" />
            {stage}
          </p>
        )}
        {!state.busy && state.error && <p className="text-(length:--fs-12) text-danger leading-snug py-1">{state.error}</p>}
        {!state.busy && !state.error && state.warning && <p className="text-(length:--fs-12) text-warning leading-snug py-1">{state.warning}</p>}
        <Collapse open={gsvOpen}>
          <GsvImportForm t={t} onDone={() => setGsvOpen(false)} />
        </Collapse>
        {models.map((m) => (
          <CustomModelRow key={m.id} model={m} t={t} />
        ))}
        {models.length === 0 && !gsvOpen && <p className="text-(length:--fs-12) text-muted py-1">{t.ttsNoCustom}</p>}
      </Section>
      {(gsvOpen || anyGsv) && <GsvServerPanel t={t} />}
    </>
  )
}

const gsvLanguages = ['zh', 'en', 'ja', 'yue', 'ko'] as const

/** GPT-SoVITS: two weight files and a 3-10 s reference clip with what it says. */
function GsvImportForm({ t, onDone }: { t: T; onDone: () => void }) {
  const setCustom = useSideMicStore((s) => s.setCustomTts)
  const [form, setForm] = useState<GsvImportRequest>({
    name: '',
    gptPath: '',
    sovitsPath: '',
    refAudioPath: '',
    refText: '',
    refLang: 'zh',
  })
  const set = (partial: Partial<GsvImportRequest>) => setForm((f) => ({ ...f, ...partial }))

  const pick = async (kind: 'gpt' | 'sovits' | 'audio') => {
    const near = form.gptPath || form.sovitsPath || form.refAudioPath || undefined
    const r = await callSafe(api.gsvPickFile(kind, near))
    if (!r?.path) return
    const path = r.path
    const g = r.guess ?? {}
    setForm((f) => {
      const next = { ...f }
      if (kind === 'gpt') next.gptPath = path
      if (kind === 'sovits') next.sovitsPath = path
      if (kind === 'audio') {
        next.refAudioPath = path
        next.refText = refTextFromName(path)
      }
      // Fill what is still empty from files lying next to the picked one.
      if (!next.gptPath && g.gptPath) next.gptPath = g.gptPath
      if (!next.sovitsPath && g.sovitsPath) next.sovitsPath = g.sovitsPath
      if (!next.refAudioPath && g.refAudioPath) {
        next.refAudioPath = g.refAudioPath
        next.refText = g.refText ?? ''
      }
      if (!next.name && g.name) next.name = g.name
      return next
    })
  }

  const ready = form.gptPath && form.sovitsPath && form.refAudioPath && form.refText.trim()
  const submit = async () => {
    const next = await callSafe(api.gsvImport({ ...form, refText: form.refText.trim() }))
    if (next) {
      setCustom(next)
      onDone()
    }
  }

  const fileRow = (label: string, hint: string, value: string, kind: 'gpt' | 'sovits' | 'audio') => (
    <div className="flex items-center gap-3 min-h-9">
      <span className="w-[116px] shrink-0 text-(length:--fs-12-5) text-secondary">{label}</span>
      <span className={`flex-1 min-w-0 truncate text-(length:--fs-12) ${value ? 'text-primary' : 'text-muted'}`} title={value}>
        {value ? baseName(value) : hint}
      </span>
      <button type="button" onClick={() => void pick(kind)} className="btn btn-outline h-7">
        <FolderOpen className="w-3.5 h-3.5" />
        <span>{t.gsvChoose}</span>
      </button>
    </div>
  )

  return (
    <div className="my-2 p-3 rounded-lg border border-subtle bg-[var(--bg-hover)] flex flex-col gap-1">
      <div className="text-(length:--fs-13) text-primary pb-1">{t.gsvFormTitle}</div>
      {fileRow(t.gsvGpt, '.ckpt', form.gptPath, 'gpt')}
      {fileRow(t.gsvSovits, '.pth', form.sovitsPath, 'sovits')}
      {fileRow(t.gsvRefAudio, t.gsvRefAudioHint, form.refAudioPath, 'audio')}
      <div className="flex items-center gap-3 min-h-9">
        <span className="w-[116px] shrink-0 text-(length:--fs-12-5) text-secondary">{t.gsvRefText}</span>
        <input
          value={form.refText}
          onChange={(e) => set({ refText: e.target.value })}
          placeholder={t.gsvRefTextHint}
          className="field h-8 flex-1 min-w-0 select-text"
        />
        <Select value={form.refLang} onChange={(refLang) => set({ refLang })} className="w-[116px] shrink-0">
          {gsvLanguages.map((l) => (
            <option key={l} value={l}>
              {t.gsvLang[l]}
            </option>
          ))}
        </Select>
      </div>
      <div className="flex items-center gap-3 min-h-9">
        <span className="w-[116px] shrink-0 text-(length:--fs-12-5) text-secondary">{t.gsvName}</span>
        <input
          value={form.name}
          maxLength={40}
          onChange={(e) => set({ name: e.target.value })}
          className="field h-8 flex-1 min-w-0 select-text"
        />
      </div>
      <div className="flex items-center justify-end gap-2 pt-1">
        <button type="button" onClick={onDone} className="btn btn-outline h-7">
          {t.ttsCancel}
        </button>
        <button type="button" onClick={() => void submit()} disabled={!ready} className="btn btn-primary h-7">
          {t.gsvDoImport}
        </button>
      </div>
    </div>
  )
}

/** Where SideMic finds the user's GPT-SoVITS, and whether it is up. */
function GsvServerPanel({ t }: { t: T }) {
  const settings = useSideMicStore((s) => s.settings)
  const updateSettings = useSideMicStore((s) => s.updateSettings)
  const [status, setStatus] = useState<GsvStatus | null>(null)
  const [busy, setBusy] = useState(false)
  const [url, setUrl] = useState(settings.ttsGsvUrl)
  const [folderError, setFolderError] = useState<string | null>(null)

  useEffect(() => {
    if (!bridge.isNativeHost) {
      setStatus({
        reachable: false,
        starting: false,
        launched: false,
        canLaunch: false,
      })
      return
    }
    void callSafe(api.gsvStatus()).then((s) => s && setStatus(s))
    return bridge.on<GsvStatus>('gsvStatus', setStatus)
  }, [settings.ttsGsvUrl, settings.ttsGsvFolder])

  useEffect(() => setUrl(settings.ttsGsvUrl), [settings.ttsGsvUrl])

  const run = async (call: () => Promise<GsvStatus>) => {
    setBusy(true)
    const s = await callSafe(call())
    if (s) setStatus(s)
    setBusy(false)
  }

  const commitUrl = () => {
    const v = url.trim() || 'http://127.0.0.1:9880'
    setUrl(v)
    if (v !== settings.ttsGsvUrl) void updateSettings({ ttsGsvUrl: v }, true)
  }

  const pickFolder = async () => {
    setFolderError(null)
    const r = await callSafe(api.gsvPickFolder())
    if (!r) return
    setFolderError(r.error ?? null)
  }

  const starting = busy || status?.starting
  const dot = status?.reachable ? 'bg-[var(--success)]' : starting ? 'bg-[var(--warning)]' : 'bg-[var(--border-strong)]'
  const label = status?.reachable ? t.gsvConnected : starting ? t.gsvStarting : t.gsvNotRunning

  return (
    <Section
      title="GPT-SoVITS"
      action={
        <div className="flex items-center gap-1">
          <span className="flex items-center gap-1.5 pr-1 text-(length:--fs-12) text-muted">
            <span className={`w-2 h-2 rounded-full ${dot}`} />
            {label}
          </span>
          {status?.launched ? (
            <button type="button" onClick={() => void run(api.gsvStop)} disabled={busy} className="btn btn-outline h-7">
              <X className="w-3.5 h-3.5" />
              <span>{t.gsvStop}</span>
            </button>
          ) : (
            !status?.reachable && (
              <button
                type="button"
                onClick={() => void run(api.gsvStart)}
                disabled={starting || !status?.canLaunch}
                title={status?.canLaunch ? undefined : t.gsvNeedFolder}
                className="btn btn-outline h-7"
              >
                {starting ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <Play className="w-3.5 h-3.5" />}
                <span>{t.gsvStart}</span>
              </button>
            )
          )}
          <button type="button" onClick={() => void run(api.gsvStatus)} disabled={busy} title={t.gsvCheck} className="icon-btn">
            <RefreshCw className="w-3.5 h-3.5" />
          </button>
        </div>
      }
    >
      {starting && <p className="text-(length:--fs-12) text-muted leading-snug">{t.gsvStartingHint}</p>}
      {!status?.reachable && !starting && status?.error && (
        <p className="text-(length:--fs-12) text-danger leading-snug break-words">
          {status.error}{' '}
          <button type="button" className="underline cursor-pointer" onClick={() => void callSafe(api.gsvOpenLog())}>
            {t.gsvLog}
          </button>
        </p>
      )}
      <Row label={t.gsvUrl} help={t.gsvUrlHelp}>
        <input
          value={url}
          onChange={(e) => setUrl(e.target.value)}
          onBlur={commitUrl}
          onKeyDown={(e) => e.key === 'Enter' && commitUrl()}
          className="field h-8 w-[190px] select-text tnum"
        />
      </Row>
      <div className="py-1.5">
        <div className="text-(length:--fs-12-5) text-primary">
          {t.gsvFolder}
          <HelpTip>{t.gsvFolderHelp}</HelpTip>
        </div>
        <div className="mt-1.5 flex items-center gap-2">
          <span
            className={`field h-8 flex-1 min-w-0 flex items-center truncate text-(length:--fs-12) ${settings.ttsGsvFolder ? 'text-primary' : 'text-muted'}`}
            title={settings.ttsGsvFolder}
          >
            <span className="truncate">{settings.ttsGsvFolder || t.gsvNoFolder}</span>
          </span>
          {settings.ttsGsvFolder && (
            <button
              type="button"
              onClick={() => {
                setFolderError(null)
                void updateSettings({ ttsGsvFolder: '' }, true)
              }}
              title={t.ttsRemove}
              className="icon-btn"
            >
              <X className="w-3.5 h-3.5" />
            </button>
          )}
          <button type="button" onClick={() => void pickFolder()} className="btn btn-outline h-8 shrink-0">
            <FolderOpen className="w-3.5 h-3.5" />
            <span>{t.gsvChoose}</span>
          </button>
        </div>
        {folderError && <p className="pt-1 text-(length:--fs-12) text-danger leading-snug">{folderError}</p>}
      </div>
    </Section>
  )
}

const baseName = (path: string) => path.split(/[\\/]/).pop() ?? path

/** Shared clips are named after what they say: "【开心】今天天气真好.wav" -> "今天天气真好". */
function refTextFromName(path: string) {
  return baseName(path)
    .replace(/\.[^.]+$/, '')
    .replace(/^\s*(【[^】]*】|\[[^\]]*\]|\([^)]*\))\s*/, '')
    .trim()
}

function CustomModelRow({ model, t }: { model: CustomModelInfo; t: T }) {
  const setCustom = useSideMicStore((s) => s.setCustomTts)
  const [confirming, setConfirming] = useState(false)
  const [editing, setEditing] = useState(false)
  const [name, setName] = useState(model.name)
  const confirmTimer = useRef<number | undefined>(undefined)

  useEffect(() => setName(model.name), [model.name])
  useEffect(() => () => window.clearTimeout(confirmTimer.current), [])

  const rename = async () => {
    setEditing(false)
    const trimmed = name.trim()
    if (!trimmed || trimmed === model.name) {
      setName(model.name)
      return
    }
    const next = await callSafe(api.customTtsRename(model.id, trimmed))
    if (next) setCustom(next)
  }

  return (
    <div className="flex items-center gap-3 py-2">
      <div className="min-w-0 flex-1">
        {editing ? (
          <input
            autoFocus
            value={name}
            maxLength={40}
            onChange={(e) => setName(e.target.value)}
            onBlur={() => void rename()}
            onKeyDown={(e) => {
              if (e.key === 'Enter') void rename()
              if (e.key === 'Escape') {
                e.preventDefault()
                e.stopPropagation()
                setName(model.name)
                setEditing(false)
              }
            }}
            className="field h-7 w-full max-w-[280px] select-text"
          />
        ) : (
          <div className="text-(length:--fs-13) text-primary truncate">{model.name}</div>
        )}
        <div className="text-(length:--fs-12) text-muted truncate">
          {(model.kind === 'gpt-sovits'
            ? ['GPT-SoVITS', model.refText ? `“${model.refText}”` : '', formatMb(model.sizeBytes)]
            : [model.kind === 'kokoro' ? 'Kokoro' : 'VITS', t.ttsCustomVoices(model.speakers), formatMb(model.sizeBytes)]
          )
            .filter(Boolean)
            .join(' · ')}
        </div>
      </div>
      <button type="button" onClick={() => setEditing(true)} title={t.ttsRename} className="icon-btn">
        <Pencil className="w-3.5 h-3.5" />
      </button>
      <button
        type="button"
        onClick={async () => {
          if (!confirming) {
            setConfirming(true)
            window.clearTimeout(confirmTimer.current)
            confirmTimer.current = window.setTimeout(() => setConfirming(false), 3000)
            return
          }
          window.clearTimeout(confirmTimer.current)
          setConfirming(false)
          const next = await callSafe(api.customTtsRemove(model.id))
          if (next) setCustom(next)
        }}
        className={`btn h-7 ${confirming ? 'btn-danger' : 'btn-outline'}`}
      >
        <Trash2 className="w-3.5 h-3.5" />
        <span>{confirming ? t.ttsRemoveConfirm : t.ttsRemove}</span>
      </button>
    </div>
  )
}

function PackRow({ pack, t }: { pack: NeuralPackState; t: T }) {
  const [confirming, setConfirming] = useState(false)
  const confirmTimer = useRef<number | undefined>(undefined)
  const loadPacks = useSideMicStore((s) => s.loadNeuralPacks)

  useEffect(() => () => window.clearTimeout(confirmTimer.current), [])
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
        <div className="text-(length:--fs-13) text-primary flex items-center gap-2">
          {name}
          {pack.installed && <span className="text-(length:--fs-11-5) text-success">{t.ttsInstalled}</span>}
        </div>
        <div className="text-(length:--fs-12) text-muted leading-snug">{desc}</div>
        {status && (
          <div className="mt-1.5 flex items-center gap-2">
            <span className="h-1 w-40 rounded-full bg-[var(--border-strong)] overflow-hidden">
              <span className="block h-full rounded-full bg-[var(--accent)]" style={{ width: `${Math.max(3, ratio * 100)}%` }} />
            </span>
            <span className="text-(length:--fs-11-5) text-muted tnum">{status}</span>
          </div>
        )}
        {pack.error && <div className="mt-1 text-(length:--fs-12) text-danger leading-snug">{pack.error}</div>}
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
              window.clearTimeout(confirmTimer.current)
              confirmTimer.current = window.setTimeout(() => setConfirming(false), 3000)
              return
            }
            window.clearTimeout(confirmTimer.current)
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
        <div className="flex items-center gap-1.5 shrink-0">
          <button type="button" onClick={() => void callSafe(api.neuralTtsInstall(pack.id))} className="btn btn-outline h-7">
            <Download className="w-3.5 h-3.5" />
            <span>{pack.error ? t.ttsRetry : t.ttsDownload(formatMb(pack.downloadBytes))}</span>
          </button>
          <button
            type="button"
            onClick={() => void callSafe(api.neuralTtsImportArchive(pack.id))}
            title={t.ttsImportLocalPackHint}
            className="icon-btn h-7 w-7 border border-subtle"
          >
            <FolderOpen className="w-3.5 h-3.5" />
          </button>
        </div>
      )}
    </div>
  )
}

function RolesSection() {
  const settings = useSideMicStore((s) => s.settings)
  const updateSettings = useSideMicStore((s) => s.updateSettings)
  const showToast = useSideMicStore((s) => s.showToast)
  const t = useT(settings.language)
  const { voices, effectiveId } = useTtsVoices(settings.ttsVoiceId)
  const [name, setName] = useState('')
  const [confirmDeleteId, setConfirmDeleteId] = useState<string | null>(null)
  const confirmTimer = useRef<number | undefined>(undefined)
  const roles = settings.ttsRoles

  useEffect(() => () => window.clearTimeout(confirmTimer.current), [])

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
      {
        ttsVoiceId: role.voiceId,
        ttsRate: role.rate,
        ttsPitch: role.pitch,
        ttsVolume: role.volume,
        ttsActiveRoleId: role.id,
      },
      true,
    )

  const remove = (role: TtsRole) =>
    void updateSettings(
      {
        ttsRoles: roles.filter((r) => r.id !== role.id),
        ttsActiveRoleId: settings.ttsActiveRoleId === role.id ? '' : settings.ttsActiveRoleId,
      },
      true,
    )

  return (
    <Section title={t.ttsRoles} help={t.ttsRolesHelp}>
      {roles.length === 0 ? (
        <p className="text-(length:--fs-12) text-muted py-1">{t.ttsNoRoles}</p>
      ) : (
        <div className="flex flex-col">
          {roles.map((role) => {
            const active = role.id === settings.ttsActiveRoleId
            return (
              <div
                key={role.id}
                className={`flex items-center gap-3 min-h-10 px-2 -mx-2 rounded-md ${active ? 'bg-[var(--bg-hover)]' : ''}`}
              >
                <span className="w-4 shrink-0 text-accent">{active && <Check className="w-3.5 h-3.5" />}</span>
                <div className="min-w-0 flex-1">
                  <div className="text-(length:--fs-13) text-primary truncate">{role.name}</div>
                  <div className="text-(length:--fs-12) text-muted truncate">{roleSummary(role, voices, t)}</div>
                </div>
                {!active && (
                  <button type="button" onClick={() => apply(role)} className="btn btn-outline h-7">
                    {t.ttsUseRole}
                  </button>
                )}
                <button
                  type="button"
                  onClick={() => {
                    if (confirmDeleteId !== role.id) {
                      setConfirmDeleteId(role.id)
                      window.clearTimeout(confirmTimer.current)
                      confirmTimer.current = window.setTimeout(() => setConfirmDeleteId((cur) => (cur === role.id ? null : cur)), 3000)
                      return
                    }
                    window.clearTimeout(confirmTimer.current)
                    setConfirmDeleteId(null)
                    remove(role)
                  }}
                  title={confirmDeleteId === role.id ? t.ttsRemoveConfirm : t.ttsRemove}
                  className={confirmDeleteId === role.id ? 'btn btn-danger h-7 text-(length:--fs-11-5)' : 'icon-btn'}
                >
                  <Trash2 className="w-3.5 h-3.5" />
                  {confirmDeleteId === role.id && <span>{t.ttsRemoveConfirm}</span>}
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
