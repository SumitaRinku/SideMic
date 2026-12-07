import { useCallback, useEffect, useRef, useState } from 'react'
import { api, bridge } from '../api/bridge'
import { useSideMicStore } from '../store/useSideMicStore'
import type { TtsRole, TtsVoice } from '../types/sidemic'

type VoiceList = { voices: TtsVoice[]; effectiveVoiceId: string }
let cache: VoiceList | null = null
let loading: Promise<VoiceList> | null = null

const RECOMMENDED_KOKORO = new Set(['zf_001', 'zf_002', 'zf_086', 'zm_009', 'zm_010', 'zm_029', 'af_maple'])
const RECOMMENDED_AISHELL3 = new Set(['SSB0009', 'SSB0033', 'SSB0057', 'SSB0073', 'SSB0139', 'SSB0241'])

/** Built-in neural packs ship 100+ speakers; keep a balanced handful up front and tuck the rest away. */
export function isRecommendedVoice(v: TtsVoice) {
  if (v.engine === 'kokoro') return RECOMMENDED_KOKORO.has(v.name)
  if (v.engine === 'aishell3') return RECOMMENDED_AISHELL3.has(v.name)
  return true
}

export function splitVoices(voices: TtsVoice[], selectedId: string) {
  const featured: TtsVoice[] = []
  const more: TtsVoice[] = []
  for (const v of voices) {
    if (isRecommendedVoice(v) || v.id === selectedId) featured.push(v)
    else more.push(v)
  }
  return { featured, more }
}

const devVoices: TtsVoice[] = [
  { id: 'dev-huihui', name: 'Microsoft Huihui', language: 'zh-CN', gender: 'Female', engine: 'windows' },
  { id: 'dev-kangkang', name: 'Microsoft Kangkang', language: 'zh-CN', gender: 'Male', engine: 'windows' },
  { id: 'dev-yaoyao', name: 'Microsoft Yaoyao', language: 'zh-CN', gender: 'Female', engine: 'windows' },
  { id: 'dev-zira', name: 'Microsoft Zira Desktop', language: 'en-US', gender: 'Female', engine: 'windows' },
  ...['af_maple', 'af_sol', 'bf_vale', 'zf_001', 'zf_002', 'zf_086', 'zm_009', 'zm_010', 'zm_029', 'zm_100'].map((name, i) => ({
    id: `neural:kokoro:${i}`,
    name,
    language: name.startsWith('z') ? 'zh-CN' : 'en-US',
    gender: name[1] === 'm' ? 'Male' : 'Female',
    engine: 'kokoro',
  })),
  ...['SSB0005', 'SSB0009', 'SSB0073'].map((name, i) => ({
    id: `neural:aishell3:${i}`,
    name,
    language: 'zh-CN',
    gender: '',
    engine: 'aishell3',
  })),
  { id: 'neural:custom-dev1:0', name: 'zh_CN-xiao_ya-medium-int8', language: '', gender: '', engine: 'custom', model: 'zh_CN-xiao_ya-medium-int8' },
]

function load(refresh: boolean): Promise<VoiceList> {
  if (!bridge.isNativeHost) return Promise.resolve({ voices: devVoices, effectiveVoiceId: devVoices[0].id })
  if (!loading || refresh) {
    loading = api
      .getTtsVoices(refresh)
      .then((r) => (cache = r))
      .catch((): VoiceList => (cache = { voices: [], effectiveVoiceId: '' }))
  }
  return loading
}

/**
 * Installed voices (Windows + downloaded neural models), fetched once per session and again when a
 * voice pack is installed or removed; `reload` re-reads them after adding Windows voices.
 */
export function useTtsVoices(selectedId: string) {
  const [data, setData] = useState<VoiceList | null>(cache)
  const installed = useSideMicStore(
    (s) =>
      s.neuralPacks
        .filter((p) => p.installed)
        .map((p) => p.id)
        .join(',') +
      '|' +
      s.customTts.models.map((m) => `${m.id}:${m.name}`).join(',')
  )
  const firstInstalled = useRef(installed)

  useEffect(() => {
    let alive = true
    // A pack finished or was removed since this list was read: read it again.
    const refresh = installed !== firstInstalled.current
    firstInstalled.current = installed
    void load(refresh).then((r) => alive && setData(r))
    return () => {
      alive = false
    }
  }, [installed])

  const reload = useCallback(() => void load(true).then(setData), [])
  const voices = data?.voices ?? []
  const effectiveId = voices.some((v) => v.id === selectedId) ? selectedId : (data?.effectiveVoiceId ?? '')
  return { voices, effectiveId, loaded: data !== null, reload }
}

type Labels = { ttsFemale: string; ttsMale: string }

/**
 * A name people can tell apart: "Huihui" for Windows voices; "女声 086" / "Maple" for Kokoro;
 * "SSB0005" for AISHELL-3, whose speakers only have recording ids.
 */
export function voiceDisplayName(v: TtsVoice, t: Labels) {
  if (v.engine === 'kokoro') {
    const idx = v.name.indexOf('_')
    if (idx < 0) return v.name
    const prefix = v.name.slice(0, idx)
    const id = v.name.slice(idx + 1)
    if (prefix.startsWith('z')) return `${prefix[1] === 'm' ? t.ttsMale : t.ttsFemale} ${id}`
    return id ? id.charAt(0).toUpperCase() + id.slice(1) : v.name
  }
  if (v.engine === 'aishell3' || v.engine === 'custom') return v.name
  return v.name
    .split(' - ')[0]
    .replace(/^Microsoft\s+/i, '')
    .replace(/\s+Desktop$/i, '')
    .trim()
}

export const engineLabel = (engine: string, importedLabel = 'Imported') =>
  engine === 'kokoro' ? 'Kokoro' : engine === 'aishell3' ? 'AISHELL-3' : engine === 'custom' ? importedLabel : 'Windows'

/** Where a voice comes from: the engine, or for an imported model its name. */
export const voiceSource = (v: TtsVoice) => (v.engine === 'custom' ? (v.model ?? '') : engineLabel(v.engine))

export function voiceLanguage(v: TtsVoice, uiLang: string) {
  if (!v.language) return ''
  try {
    return new Intl.DisplayNames([uiLang], { type: 'language' }).of(v.language) ?? v.language
  } catch {
    return v.language
  }
}

/** "Kokoro 女声 086 · 语速 +2 · 音调 -1" */
export function roleSummary(role: TtsRole, voices: TtsVoice[], t: Labels & { ttsRate: string; ttsPitch: string }) {
  const v = voices.find((x) => x.id === role.voiceId)
  const parts = [v ? (v.engine === 'custom' && v.name === v.model ? v.name : `${voiceSource(v)} ${voiceDisplayName(v, t)}`) : '—']
  const signed = (n: number) => (n > 0 ? `+${n}` : String(n))
  if (role.rate) parts.push(`${t.ttsRate} ${signed(role.rate)}`)
  if (role.pitch) parts.push(`${t.ttsPitch} ${signed(role.pitch)}`)
  if (role.volume !== 100) parts.push(`${role.volume}%`)
  return parts.join(' · ')
}

export function formatMb(bytes: number) {
  return `${Math.round(bytes / 1024 / 1024)} MB`
}
