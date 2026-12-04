import { StrictMode, useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { createRoot } from 'react-dom/client'
import { ListMusic, Mic, MicOff, Pause, Play, SkipBack, SkipForward, Square, Volume2, VolumeX, X } from 'lucide-react'
import '../index.css'

type RemoteCategory = { id: string; name: string; color: string }
type RemoteClip = { id: string; name: string; categoryId: string; color: string; favorite: boolean; durationSec: number }
type RemoteVoice = {
  voiceId: string
  clipId: string
  name: string
  positionSec: number
  trimStartSec: number
  trimEndSec: number
  durationSec: number
  isPaused: boolean
}
type RemotePlaylist = { active: boolean; categoryId: string | null; index: number; count: number; currentClipId: string | null; nextName: string | null }
type RemoteState = {
  version: string
  categories: RemoteCategory[] | null
  clips: RemoteClip[] | null
  activeVoices: RemoteVoice[]
  playlist: RemotePlaylist
  activeCategoryId: string
  micMuted: boolean
  soundboardMuted: boolean
  language: 'zh' | 'en'
}

const text = {
  zh: {
    connecting: '正在连接…',
    offline: '连不上电脑，确认 VoxDeck 开着且手机和电脑在同一网络。',
    badKey: '链接已失效，请在电脑上重新扫码。',
    noSounds: '这个分类里还没有音效。',
    stopAll: '全部停止',
    playAll: '连续播放',
    mic: '麦克风',
    sounds: '音效',
    nextUp: '接下来',
    uncategorized: '未分类',
  },
  en: {
    connecting: 'Connecting…',
    offline: "Can't reach the PC. Check that VoxDeck is open and both are on the same network.",
    badKey: 'This link has expired. Scan the code on the PC again.',
    noSounds: 'No sounds in this category yet.',
    stopAll: 'Stop all',
    playAll: 'Play all',
    mic: 'Mic',
    sounds: 'Sounds',
    nextUp: 'Next',
    uncategorized: 'Uncategorized',
  },
}

const key = new URLSearchParams(location.search).get('k') ?? ''
let rpcId = 0

class RemoteError extends Error {
  constructor(message: string, readonly status: number) {
    super(message)
  }
}

async function rpc<T = unknown>(method: string, params?: unknown): Promise<T> {
  const res = await fetch('/api/rpc', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json', 'X-VoxDeck-Key': key },
    body: JSON.stringify({ id: String(++rpcId), method, params: params ?? {} }),
  })
  if (!res.ok) throw new RemoteError(res.statusText, res.status)
  const body = (await res.json()) as { ok: boolean; result?: T; error?: string }
  if (!body.ok) throw new RemoteError(body.error ?? 'error', 200)
  return body.result as T
}

function remaining(v: RemoteVoice) {
  const end = v.trimEndSec > 0 ? v.trimEndSec : v.durationSec
  const s = Math.max(0, Math.round(end - v.positionSec))
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`
}

function RemoteApp() {
  const [state, setState] = useState<RemoteState | null>(null)
  const [categories, setCategories] = useState<RemoteCategory[]>([])
  const [clips, setClips] = useState<RemoteClip[]>([])
  const [problem, setProblem] = useState<'offline' | 'badKey' | null>(null)
  const [viewCategory, setViewCategory] = useState<string | null>(null)
  const version = useRef<string | undefined>(undefined)

  const refresh = useCallback(async () => {
    try {
      const s = await rpc<RemoteState>('remote.getState', { knownVersion: version.current })
      version.current = s.version
      if (s.categories) setCategories(s.categories)
      if (s.clips) setClips(s.clips)
      setState(s)
      setProblem(null)
    } catch (e) {
      setProblem(e instanceof RemoteError && e.status === 403 ? 'badKey' : 'offline')
    }
  }, [])

  useEffect(() => {
    void refresh()
    const timer = window.setInterval(() => {
      if (document.visibilityState === 'visible') void refresh()
    }, 1000)
    const onVisible = () => document.visibilityState === 'visible' && void refresh()
    document.addEventListener('visibilitychange', onVisible)
    return () => {
      window.clearInterval(timer)
      document.removeEventListener('visibilitychange', onVisible)
    }
  }, [refresh])

  const lang = state?.language === 'en' ? 'en' : 'zh'
  const t = text[lang]
  useEffect(() => {
    document.documentElement.lang = lang === 'en' ? 'en' : 'zh-CN'
  }, [lang])

  // Follows the PC's page unless the phone picked one itself.
  const currentCategory = viewCategory ?? state?.activeCategoryId ?? categories[0]?.id ?? ''
  const shownClips = useMemo(() => {
    const known = new Set(categories.map((c) => c.id))
    return clips.filter((c) => (known.has(c.categoryId) ? c.categoryId === currentCategory : currentCategory === 'default'))
  }, [clips, categories, currentCategory])

  // Act, then poll at once so the screen catches up without waiting for the next tick.
  const act = (method: string, params?: unknown) => {
    if (navigator.vibrate) navigator.vibrate(12)
    void rpc(method, params).then(refresh, () => setProblem('offline'))
  }

  const selectCategory = (id: string) => {
    setViewCategory(id)
    act('categories.setActive', { categoryId: id, source: 'remote' })
  }

  // The PC moved to another page (hotkey, click): follow it.
  const lastPcCategory = useRef<string | undefined>(undefined)
  useEffect(() => {
    if (state && state.activeCategoryId !== lastPcCategory.current) {
      lastPcCategory.current = state.activeCategoryId
      setViewCategory(null)
    }
  }, [state])

  if (!state) {
    return (
      <div className="min-h-dvh grid place-items-center px-8 text-center text-[15px] text-secondary">
        {problem === 'badKey' ? text.zh.badKey : problem === 'offline' ? text.zh.offline : text.zh.connecting}
      </div>
    )
  }

  const voices = state.activeVoices
  const playlist = state.playlist
  const playingIds = new Set(voices.map((v) => v.clipId))
  const main = voices.find((v) => v.clipId === playlist.currentClipId) ?? voices[voices.length - 1]

  return (
    <div className="min-h-dvh flex flex-col text-[15px]">
      <header
        className="sticky top-0 z-10 bg-app/95 backdrop-blur border-b border-subtle"
        style={{ paddingTop: 'env(safe-area-inset-top)' }}
      >
        <div className="flex items-center gap-2 px-4 h-12">
          <span className="font-semibold text-[16px] text-primary">VoxDeck</span>
          {problem && <span className="text-[12px] text-danger truncate">{problem === 'badKey' ? t.badKey : t.offline}</span>}
          <div className="ml-auto flex gap-2">
            <ToggleChip on={!state.micMuted} label={t.mic} onClick={() => act('mic.toggleMute')}>
              {state.micMuted ? <MicOff className="w-4 h-4" /> : <Mic className="w-4 h-4" />}
            </ToggleChip>
            <ToggleChip on={!state.soundboardMuted} label={t.sounds} onClick={() => act('sounds.toggleMute')}>
              {state.soundboardMuted ? <VolumeX className="w-4 h-4" /> : <Volume2 className="w-4 h-4" />}
            </ToggleChip>
          </div>
        </div>
        <nav className="flex gap-1.5 overflow-x-auto px-4 pb-2.5 [scrollbar-width:none]">
          {categories.map((c) => {
            const active = c.id === currentCategory
            return (
              <button
                key={c.id}
                type="button"
                onClick={() => selectCategory(c.id)}
                className={`shrink-0 h-9 px-3.5 rounded-md text-[14px] border ${
                  active ? 'bg-elevated border-strong text-primary' : 'border-transparent text-secondary'
                }`}
              >
                <span className="inline-block w-2 h-2 rounded-full mr-2 align-middle" style={{ background: c.color }} />
                {c.name}
              </button>
            )
          })}
        </nav>
      </header>

      <main className="flex-1 px-3 pt-3 pb-4">
        {shownClips.length === 0 ? (
          <p className="text-center text-muted py-16">{t.noSounds}</p>
        ) : (
          <div className="grid grid-cols-2 gap-2 sm:grid-cols-3">
            {shownClips.map((clip) => {
              const playing = playingIds.has(clip.id)
              return (
                <button
                  key={clip.id}
                  type="button"
                  onClick={() => act('playback.play', { clipId: clip.id })}
                  className="min-h-[68px] rounded-lg bg-surface border text-left px-3 py-2.5 active:bg-elevated"
                  style={{ borderColor: playing ? clip.color : 'var(--border-subtle)' }}
                >
                  <span className="block text-[15px] leading-snug text-primary line-clamp-2 break-words">{clip.name}</span>
                </button>
              )
            })}
          </div>
        )}
        {shownClips.length > 1 && (
          <button
            type="button"
            onClick={() => act('playlist.start', { categoryId: currentCategory })}
            className="mt-3 w-full h-11 rounded-lg border border-subtle text-secondary flex items-center justify-center gap-2"
          >
            <ListMusic className="w-4 h-4" />
            {t.playAll}
          </button>
        )}
      </main>

      <footer
        className="sticky bottom-0 bg-surface border-t border-subtle px-3 pt-2.5"
        style={{ paddingBottom: 'calc(env(safe-area-inset-bottom) + 10px)' }}
      >
        {main && (
          <div className="flex items-center gap-2 mb-2.5">
            <div className="min-w-0 flex-1">
              <div className="truncate text-primary">{main.name}</div>
              <div className="text-[12px] text-muted tnum truncate">
                {remaining(main)}
                {voices.length > 1 && ` · +${voices.length - 1}`}
                {playlist.active && ` · ${playlist.index + 1}/${playlist.count}`}
                {playlist.active && playlist.nextName && ` · ${t.nextUp}: ${playlist.nextName}`}
              </div>
            </div>
            {playlist.active && (
              <IconButton label="prev" onClick={() => act('playlist.previous')}>
                <SkipBack className="w-5 h-5" />
              </IconButton>
            )}
            <IconButton label="pause" onClick={() => act('playback.pauseToggle', { voiceId: main.voiceId })}>
              {main.isPaused ? <Play className="w-5 h-5" /> : <Pause className="w-5 h-5" />}
            </IconButton>
            {playlist.active ? (
              <>
                <IconButton label="next" onClick={() => act('playlist.next')}>
                  <SkipForward className="w-5 h-5" />
                </IconButton>
                <IconButton label="stop list" onClick={() => act('playlist.stop')}>
                  <X className="w-5 h-5" />
                </IconButton>
              </>
            ) : (
              <IconButton label="stop" onClick={() => act('playback.stopClip', { id: main.voiceId })}>
                <X className="w-5 h-5" />
              </IconButton>
            )}
          </div>
        )}
        <button
          type="button"
          onClick={() => act('playback.stopAll')}
          disabled={voices.length === 0}
          className="w-full h-12 rounded-lg bg-danger-soft text-danger font-medium flex items-center justify-center gap-2 disabled:opacity-40"
        >
          <Square className="w-4 h-4 fill-current" />
          {t.stopAll}
        </button>
      </footer>
    </div>
  )
}

function ToggleChip({ on, label, onClick, children }: { on: boolean; label: string; onClick: () => void; children: React.ReactNode }) {
  return (
    <button
      type="button"
      onClick={onClick}
      aria-pressed={on}
      aria-label={label}
      className={`h-9 px-2.5 rounded-md flex items-center gap-1.5 text-[13px] border ${
        on ? 'border-subtle text-secondary' : 'border-transparent bg-danger-soft text-danger'
      }`}
    >
      {children}
      {label}
    </button>
  )
}

function IconButton({ label, onClick, children }: { label: string; onClick: () => void; children: React.ReactNode }) {
  return (
    <button
      type="button"
      aria-label={label}
      onClick={onClick}
      className="w-11 h-11 shrink-0 rounded-lg grid place-items-center text-secondary active:bg-elevated"
    >
      {children}
    </button>
  )
}

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <RemoteApp />
  </StrictMode>
)
