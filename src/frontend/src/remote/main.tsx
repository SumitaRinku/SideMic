import { StrictMode, useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { createRoot } from 'react-dom/client'
import {
  ListMusic,
  MessageSquareText,
  SendHorizontal,
  Mic,
  MicOff,
  Pause,
  Play,
  Repeat,
  Search,
  Shuffle,
  SkipBack,
  SkipForward,
  SlidersHorizontal,
  Square,
  Star,
  Volume2,
  VolumeX,
  X,
} from 'lucide-react'
import '../index.css'
import {
  device,
  deviceGates,
  formatTime,
  rpc,
  RemoteError,
  voiceProgress,
  type DeviceGate,
  type RemoteCategory,
  type RemoteClip,
  type RemoteState,
  type RemoteVoice,
} from './api'
import { CategoryIcon } from '../lib/categoryIcons'
import { remoteText, type RemoteText } from './text'

const ALL = '__all'
const FAVORITES = '__favorites'

/** Phone-only preferences; the PC doesn't need to know them. */
function useLocalPref<T>(name: string, initial: T) {
  const [value, setValue] = useState<T>(() => {
    try {
      const raw = localStorage.getItem(`sidemic.remote.${name}`)
      return raw === null ? initial : (JSON.parse(raw) as T)
    } catch {
      return initial
    }
  })
  const set = (next: T) => {
    setValue(next)
    try {
      localStorage.setItem(`sidemic.remote.${name}`, JSON.stringify(next))
    } catch {
      // Private mode: keep it for this visit only.
    }
  }
  return [value, set] as const
}

function problemOf(e: unknown): 'offline' | 'badKey' | DeviceGate | null {
  if (e instanceof RemoteError) {
    if (e.status === 403) return 'badKey'
    if (e.code && deviceGates.includes(e.code)) return e.code as DeviceGate
    if (e.status === 200) return null
  }
  return 'offline'
}

/** Waiting to be allowed, blocked, or new devices paused at the PC. The page keeps polling meanwhile. */
function GateScreen({ gate, t, pcName }: { gate: DeviceGate; t: RemoteText; pcName?: string }) {
  const { title, body } = {
    pending: { title: t.gatePendingTitle, body: t.gatePendingBody },
    blocked: { title: t.gateBlockedTitle, body: t.gateBlockedBody },
    paused: { title: t.gatePausedTitle, body: t.gatePausedBody },
    unknown: { title: t.gateUnknownTitle, body: t.gateUnknownBody },
  }[gate]
  return (
    <div className="min-h-dvh flex flex-col items-center justify-center gap-3 px-8 text-center">
      <span className="font-semibold text-[16px] text-primary">SideMic{pcName ? ` · ${pcName}` : ''}</span>
      <span className={`w-10 h-10 rounded-full grid place-items-center ${gate === 'pending' ? 'bg-elevated' : 'bg-[var(--danger-soft)]'}`}>
        {gate === 'pending' ? (
          <span className="w-4 h-4 rounded-full border-2 border-[var(--accent)] border-t-transparent animate-spin" />
        ) : (
          <X className="w-5 h-5 text-danger" />
        )}
      </span>
      <h1 className="text-[17px] font-semibold text-primary">{title}</h1>
      <p className="text-[14px] text-secondary leading-relaxed max-w-[320px]">{body}</p>
      <p className="text-[12.5px] text-muted">{t.thisDevice(device.name)}</p>
    </div>
  )
}

function RemoteApp() {
  const [state, setState] = useState<RemoteState | null>(null)
  const [receivedAt, setReceivedAt] = useState(0)
  const [categories, setCategories] = useState<RemoteCategory[]>([])
  const [clips, setClips] = useState<RemoteClip[]>([])
  const [problem, setProblem] = useState<'offline' | 'badKey' | DeviceGate | null>(null)
  const [viewCategory, setViewCategory] = useState<string | null>(null)
  const [query, setQuery] = useState('')
  const [searching, setSearching] = useState(false)
  const [composing, setComposing] = useState(false)
  const [speech, setSpeech] = useState('')
  const [ttsSending, setTtsSending] = useState(false)
  const [toast, setToast] = useState<string | null>(null)
  const toastTimer = useRef<number | undefined>(undefined)
  const [sheet, setSheet] = useState<'mixer' | 'voices' | { clip: RemoteClip } | null>(null)
  const [, setNow] = useState(0)
  const [columns, setColumns] = useLocalPref<2 | 3 | 4>('columns', 2)
  const [haptics, setHaptics] = useLocalPref('haptics', true)
  const version = useRef<string | undefined>(undefined)
  const inFlight = useRef(false)

  const refresh = useCallback(async () => {
    if (inFlight.current) return
    inFlight.current = true
    try {
      const s = await rpc<RemoteState>('remote.getState', { knownVersion: version.current })
      version.current = s.version
      if (s.categories) setCategories(s.categories)
      if (s.clips) setClips(s.clips)
      setState(s)
      setReceivedAt(performance.now())
      setProblem(null)
    } catch (e) {
      setProblem(problemOf(e))
    } finally {
      inFlight.current = false
    }
  }, [])

  useEffect(() => {
    void refresh()
    const poll = window.setInterval(() => document.visibilityState === 'visible' && void refresh(), 1000)
    const onVisible = () => document.visibilityState === 'visible' && void refresh()
    document.addEventListener('visibilitychange', onVisible)
    return () => {
      window.clearInterval(poll)
      document.removeEventListener('visibilitychange', onVisible)
    }
  }, [refresh])

  // Progress bars move between polls.
  const anyMoving = state?.activeVoices.some((v) => !v.isPaused) ?? false
  useEffect(() => {
    if (!anyMoving) return
    const tick = window.setInterval(() => setNow(performance.now()), 200)
    return () => window.clearInterval(tick)
  }, [anyMoving])

  const lang = (state?.language ?? navigator.language).startsWith('en') ? 'en' : 'zh'
  const t = remoteText[lang]
  const theme = state?.theme === 'light' ? 'light' : 'dark'
  useEffect(() => {
    document.documentElement.lang = lang === 'en' ? 'en' : 'zh-CN'
    document.documentElement.className = theme
    document.querySelector('meta[name="theme-color"]')?.setAttribute('content', theme === 'light' ? '#eceef1' : '#111318')
  }, [lang, theme])

  // The PC moved to another page (hotkey, click): follow it.
  const lastPcCategory = useRef<string | undefined>(undefined)
  useEffect(() => {
    if (state && state.activeCategoryId !== lastPcCategory.current) {
      lastPcCategory.current = state.activeCategoryId
      setViewCategory((v) => (v === ALL || v === FAVORITES ? v : null))
    }
  }, [state])

  const knownCategory = useMemo(() => new Set(categories.map((c) => c.id)), [categories])
  const currentTab = viewCategory ?? state?.activeCategoryId ?? categories[0]?.id ?? ALL
  const hasFavorites = clips.some((c) => c.favorite)

  const shownClips = useMemo(() => {
    const q = query.trim().toLowerCase()
    if (searching && q) return clips.filter((c) => c.name.toLowerCase().includes(q) || c.hotkey.toLowerCase().includes(q))
    if (currentTab === ALL) return clips
    if (currentTab === FAVORITES) return clips.filter((c) => c.favorite)
    return clips.filter((c) => (knownCategory.has(c.categoryId) ? c.categoryId === currentTab : currentTab === 'default'))
  }, [clips, currentTab, knownCategory, query, searching])

  const buzz = () => haptics && navigator.vibrate?.(12)

  const showToast = useCallback((msg: string) => {
    window.clearTimeout(toastTimer.current)
    setToast(msg)
    toastTimer.current = window.setTimeout(() => setToast(null), 3500)
  }, [])

  useEffect(() => () => window.clearTimeout(toastTimer.current), [])

  const handleActionError = useCallback(
    (e: unknown) => {
      const p = problemOf(e)
      if (p) {
        setProblem(p)
      } else {
        showToast(e instanceof Error && e.message ? e.message : t.actionError)
      }
    },
    [showToast, t.actionError],
  )

  // Act, then poll at once so the screen catches up without waiting for the next tick.
  const act = (method: string, params?: unknown) => {
    buzz()
    void rpc(method, params).then(refresh, handleActionError)
  }

  const selectTab = (id: string) => {
    setViewCategory(id)
    setSearching(false)
    setQuery('')
    window.scrollTo({ top: 0 })
    if (id !== ALL && id !== FAVORITES) act('categories.setActive', { categoryId: id, source: 'remote' })
  }

  // A list needs a category on the PC; "All" and "Favorites" send the sounds shown, in order.
  const startList = (startClipId?: string) => {
    const real = currentTab !== ALL && currentTab !== FAVORITES && !(searching && query.trim())
    act(
      'playlist.start',
      real ? { categoryId: currentTab, startClipId } : { categoryId: null, clipIds: shownClips.map((c) => c.id), startClipId },
    )
  }

  // Window title: which PC this is, so two open remotes can be told apart.
  useEffect(() => {
    document.title = state?.pcName ? `SideMic · ${state.pcName}` : 'SideMic'
  }, [state?.pcName])

  // The PC hasn't let this phone in, or stopped letting it: say why, and keep asking.
  if (problem && deviceGates.includes(problem)) {
    return <GateScreen gate={problem as DeviceGate} t={t} pcName={state?.pcName} />
  }

  if (!state) {
    return (
      <div className="min-h-dvh grid place-items-center px-8 text-center text-[15px] text-secondary">
        {problem === 'badKey' ? t.badKey : problem === 'offline' ? t.offline : t.connecting}
      </div>
    )
  }

  const since = performance.now() - receivedAt
  const voices = state.activeVoices
  const playlist = state.playlist
  const voiceByClip = new Map<string, RemoteVoice>()
  for (const v of voices) voiceByClip.set(v.clipId, v)
  const main = voices.find((v) => v.clipId === playlist.currentClipId) ?? voices[voices.length - 1]
  const shuffleOn = playlist.active ? playlist.shuffle : state.playlistShuffle
  const repeatOn = playlist.active ? playlist.repeat : state.playlistRepeat
  const setListOptions = (shuffle: boolean, repeat: boolean) => act('playlist.setOptions', { shuffle, repeat })

  const tabs: { id: string; name: string; category?: RemoteCategory }[] = [
    { id: ALL, name: t.all },
    ...(hasFavorites ? [{ id: FAVORITES, name: t.favorites }] : []),
    ...categories.map((c) => ({ id: c.id, name: c.name, category: c })),
  ]

  return (
    <div className="min-h-dvh flex flex-col text-[15px] select-none [-webkit-touch-callout:none] [-webkit-tap-highlight-color:transparent]">
      <header
        className="sticky top-0 z-10 bg-app/95 backdrop-blur border-b border-subtle"
        style={{ paddingTop: 'env(safe-area-inset-top)' }}
      >
        <div className="flex items-center gap-1.5 pl-4 pr-2 h-12">
          {searching ? (
            <input
              autoFocus
              value={query}
              onChange={(e) => setQuery(e.target.value)}
              placeholder={t.search}
              enterKeyHint="search"
              className="flex-1 min-w-0 h-9 rounded-md bg-inset border border-subtle px-3 text-[15px] text-primary outline-none focus:border-strong select-text"
            />
          ) : (
            <>
              <div className="min-w-0 flex-1 flex flex-col justify-center leading-tight">
                <span className="font-semibold text-[15px] text-primary">SideMic</span>
                <span className="flex items-center gap-1.5 min-w-0 text-[11.5px] text-muted">
                  <span
                    className={`w-1.5 h-1.5 rounded-full shrink-0 ${problem ? 'bg-danger' : 'bg-success'}`}
                    aria-label={problem ? t.reconnecting : t.connected}
                  />
                  <span className="truncate">{problem ? t.reconnecting : state.pcName || t.connected}</span>
                </span>
              </div>
              <ToggleChip on={!state.micMuted} label={state.micMuted ? t.micOff : t.mic} onClick={() => act('mic.toggleMute')}>
                {state.micMuted ? <MicOff className="w-4 h-4" /> : <Mic className="w-4 h-4" />}
              </ToggleChip>
              <ToggleChip on={!state.soundboardMuted} label={state.soundboardMuted ? t.soundsOff : t.sounds} onClick={() => act('sounds.toggleMute')}>
                {state.soundboardMuted ? <VolumeX className="w-4 h-4" /> : <Volume2 className="w-4 h-4" />}
              </ToggleChip>
            </>
          )}
          {!searching && (
            <IconButton label={t.tts} active={composing} onClick={() => setComposing(!composing)}>
              <MessageSquareText className="w-5 h-5" />
            </IconButton>
          )}
          <IconButton
            label={searching ? t.close : t.search}
            onClick={() => {
              setSearching(!searching)
              setQuery('')
            }}
          >
            {searching ? <X className="w-5 h-5" /> : <Search className="w-5 h-5" />}
          </IconButton>
          <IconButton label={t.mixer} onClick={() => setSheet('mixer')}>
            <SlidersHorizontal className="w-5 h-5" />
          </IconButton>
        </div>
        {problem && <div className="px-4 pb-2 text-[12.5px] text-danger">{problem === 'badKey' ? t.badKey : t.reconnecting}</div>}
        {composing && !searching && (
          <div className="px-4 pb-2.5 flex flex-col gap-2">
            <form
              className="flex gap-2"
              onSubmit={async (e) => {
                e.preventDefault()
                const line = speech.trim()
                if (!line || ttsSending) return
                buzz()
                setTtsSending(true)
                try {
                  await rpc('tts.speak', { text: line })
                  setSpeech('')
                  void refresh()
                } catch (err) {
                  handleActionError(err)
                } finally {
                  setTtsSending(false)
                }
              }}
            >
              <input
                value={speech}
                maxLength={500}
                onChange={(e) => setSpeech(e.target.value)}
                placeholder={t.ttsPlaceholder}
                enterKeyHint="send"
                className="flex-1 min-w-0 h-10 rounded-md bg-inset border border-subtle px-3 text-[15px] text-primary outline-none focus:border-strong select-text"
              />
              <button
                type="submit"
                disabled={!speech.trim() || ttsSending}
                aria-label={t.ttsSend}
                className="h-10 px-3.5 rounded-md bg-[var(--accent-strong)] text-white flex items-center gap-1.5 disabled:opacity-40"
              >
                {ttsSending ? (
                  <span className="w-4 h-4 rounded-full border-2 border-white border-t-transparent animate-spin" />
                ) : (
                  <SendHorizontal className="w-4 h-4" />
                )}
                {t.ttsSend}
              </button>
            </form>
            {state.ttsRoles.length > 0 && (
              <div className="flex gap-1.5 overflow-x-auto [scrollbar-width:none]">
                {state.ttsRoles.map((role) => {
                  const active = role.id === state.ttsActiveRoleId
                  return (
                    <button
                      key={role.id}
                      type="button"
                      aria-pressed={active}
                      onClick={() => act('tts.applyRole', { roleId: role.id })}
                      className={`shrink-0 h-8 px-3 rounded-full border text-[13px] ${
                        active ? 'border-[var(--accent)] text-accent bg-[var(--accent-soft)]' : 'border-subtle text-secondary'
                      }`}
                    >
                      {role.name}
                    </button>
                  )
                })}
              </div>
            )}
            {state.ttsRecent.length > 0 && (
              <div className="flex gap-1.5 overflow-x-auto [scrollbar-width:none]">
                {state.ttsRecent.map((line) => (
                  <button
                    key={line}
                    type="button"
                    onClick={() => act('tts.speak', { text: line })}
                    className="shrink-0 max-w-[220px] truncate h-8 px-3 rounded-md border border-subtle text-[13px] text-secondary active:bg-elevated"
                  >
                    {line}
                  </button>
                ))}
              </div>
            )}
          </div>
        )}
        {!searching && (
          <nav className="flex gap-1.5 overflow-x-auto px-4 pb-2.5 [scrollbar-width:none]">
            {tabs.map((tab) => (
              <button
                key={tab.id}
                type="button"
                onClick={() => selectTab(tab.id)}
                className={`shrink-0 h-9 px-3.5 rounded-md text-[14px] border flex items-center gap-2 ${
                  tab.id === currentTab ? 'bg-elevated border-strong text-primary' : 'border-transparent text-secondary'
                }`}
              >
                {tab.id === FAVORITES ? (
                  <Star className="w-3.5 h-3.5" />
                ) : tab.category ? (
                  <CategoryIcon cat={tab.category} className="w-3.5 h-3.5" />
                ) : null}
                {tab.name}
              </button>
            ))}
          </nav>
        )}
      </header>

      <main className="flex-1 px-3 pt-3 pb-4">
        {shownClips.length === 0 ? (
          <p className="text-center text-muted py-16">{searching && query.trim() ? t.noResults : t.noSounds}</p>
        ) : (
          <div className="grid gap-2" style={{ gridTemplateColumns: `repeat(${columns}, minmax(0, 1fr))` }}>
            {shownClips.map((clip) => (
              <SoundButton
                key={clip.id}
                clip={clip}
                voice={voiceByClip.get(clip.id)}
                since={since}
                compact={columns === 4}
                onPlay={() => act('playback.play', { clipId: clip.id })}
                onLongPress={() => {
                  buzz()
                  setSheet({ clip })
                }}
              />
            ))}
          </div>
        )}
        {shownClips.length > 1 && (
          <div className="mt-3 flex gap-2">
            <button
              type="button"
              onClick={() => startList()}
              className="flex-1 h-11 rounded-lg border border-subtle text-secondary flex items-center justify-center gap-2 active:bg-elevated"
            >
              <ListMusic className="w-4 h-4" />
              {t.playAll}
            </button>
            <SquareToggle on={shuffleOn} label={t.shuffle} onClick={() => setListOptions(!shuffleOn, repeatOn)}>
              <Shuffle className="w-4 h-4" />
            </SquareToggle>
            <SquareToggle on={repeatOn} label={t.repeat} onClick={() => setListOptions(shuffleOn, !repeatOn)}>
              <Repeat className="w-4 h-4" />
            </SquareToggle>
          </div>
        )}
      </main>

      <footer
        className="sticky bottom-0 bg-surface border-t border-subtle px-3 pt-2.5"
        style={{ paddingBottom: 'calc(env(safe-area-inset-bottom) + 10px)' }}
      >
        {main && (
          <NowPlaying
            voice={main}
            since={since}
            extra={voices.length - 1}
            playlist={playlist}
            t={t}
            onOpenList={() => setSheet('voices')}
            act={act}
          />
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

      {toast && (
        <div
          role="alert"
          className="fixed bottom-20 left-1/2 -translate-x-1/2 z-30 max-w-[calc(100vw-2rem)] px-4 py-2 rounded-full bg-elevated border border-strong shadow-xl text-[13px] text-danger truncate"
        >
          {toast}
        </div>
      )}

      {sheet === 'mixer' && (
        <Sheet title={t.mixer} onClose={() => setSheet(null)} t={t}>
          <MixerPanel state={state} t={t} act={act} />
          <h3 className="text-[12.5px] text-muted mt-5 mb-2">{t.display}</h3>
          <Line label={t.columns}>
            <div className="flex rounded-md border border-subtle overflow-hidden">
              {([2, 3, 4] as const).map((n) => (
                <button
                  key={n}
                  type="button"
                  onClick={() => setColumns(n)}
                  className={`w-11 h-9 tnum ${columns === n ? 'bg-elevated text-primary' : 'text-secondary'}`}
                >
                  {n}
                </button>
              ))}
            </div>
          </Line>
          <Line label={t.haptics}>
            <Switch checked={haptics} onChange={setHaptics} label={t.haptics} />
          </Line>
        </Sheet>
      )}

      {sheet === 'voices' && (
        <Sheet title={t.nowPlaying} onClose={() => setSheet(null)} t={t}>
          {voices.length === 0 ? (
            <p className="text-muted py-6 text-center">—</p>
          ) : (
            <ul className="flex flex-col gap-1">
              {voices.map((v) => {
                const p = voiceProgress(v, since)
                return (
                  <li key={v.voiceId} className="flex items-center gap-2 py-1.5">
                    <div className="min-w-0 flex-1">
                      <div className="truncate text-primary">{v.name}</div>
                      <Progress fraction={p.fraction} color={v.color} />
                      <div className="text-[12px] text-muted tnum mt-1">-{formatTime(p.remainingSec)}</div>
                    </div>
                    <IconButton label={v.isPaused ? t.resume : t.pause} onClick={() => act('playback.pauseToggle', { voiceId: v.voiceId })}>
                      {v.isPaused ? <Play className="w-5 h-5" /> : <Pause className="w-5 h-5" />}
                    </IconButton>
                    <IconButton label={t.stop} onClick={() => act('playback.stopClip', { id: v.voiceId })}>
                      <X className="w-5 h-5" />
                    </IconButton>
                  </li>
                )
              })}
            </ul>
          )}
        </Sheet>
      )}

      {sheet && typeof sheet === 'object' && (
        <Sheet title={sheet.clip.name} onClose={() => setSheet(null)} t={t}>
          <div className="flex flex-col gap-2">
            <SheetAction
              onClick={() => {
                act('playback.play', { clipId: sheet.clip.id })
                setSheet(null)
              }}
            >
              <Play className="w-4 h-4" />
              {t.play}
            </SheetAction>
            {voiceByClip.has(sheet.clip.id) && (
              <SheetAction
                onClick={() => {
                  act('playback.stopClip', { id: sheet.clip.id })
                  setSheet(null)
                }}
              >
                <Square className="w-4 h-4" />
                {t.stop}
              </SheetAction>
            )}
            {shownClips.length > 1 && (
              <SheetAction
                onClick={() => {
                  startList(sheet.clip.id)
                  setSheet(null)
                }}
              >
                <ListMusic className="w-4 h-4" />
                {t.playFromHere}
              </SheetAction>
            )}
          </div>
        </Sheet>
      )}
    </div>
  )
}

function SoundButton({
  clip,
  voice,
  since,
  compact,
  onPlay,
  onLongPress,
}: {
  clip: RemoteClip
  voice: RemoteVoice | undefined
  since: number
  compact: boolean
  onPlay: () => void
  onLongPress: () => void
}) {
  const timer = useRef<number | undefined>(undefined)
  const fired = useRef(false)
  const origin = useRef({ x: 0, y: 0 })
  const cancel = () => window.clearTimeout(timer.current)
  const progress = voice ? voiceProgress(voice, since) : null

  useEffect(() => () => window.clearTimeout(timer.current), [])

  return (
    <button
      type="button"
      onPointerDown={(e) => {
        fired.current = false
        origin.current = { x: e.clientX, y: e.clientY }
        timer.current = window.setTimeout(() => {
          fired.current = true
          onLongPress()
        }, 450)
      }}
      onPointerMove={(e) => {
        if (Math.abs(e.clientX - origin.current.x) + Math.abs(e.clientY - origin.current.y) > 10) cancel()
      }}
      onPointerUp={cancel}
      onPointerCancel={cancel}
      onPointerLeave={cancel}
      onContextMenu={(e) => e.preventDefault()}
      onClick={() => {
        if (fired.current) {
          fired.current = false
          return
        }
        onPlay()
      }}
      data-playing={Boolean(voice)}
      className={`pad overflow-hidden rounded-xl text-left ${
        compact ? 'min-h-[56px] px-2 py-2' : 'min-h-[68px] px-3 py-2.5'
      }`}
      style={{ '--pad-color': clip.color } as React.CSSProperties}
    >
      <span className="pad-strip" aria-hidden />
      <span className={`block leading-snug font-medium text-primary line-clamp-2 break-words ${compact ? 'text-[13px]' : 'text-[15px]'}`}>
        {clip.name}
      </span>
      <span className="block mt-0.5 text-[11.5px] text-muted tnum truncate">
        {progress ? `-${formatTime(progress.remainingSec)}` : clip.durationSec > 0 ? formatTime(clip.durationSec) : ''}
        {clip.favorite && !compact && <Star className="inline w-3 h-3 ml-1.5 -mt-0.5" />}
      </span>
      {progress && (
        <span className="absolute left-0 bottom-0 h-[3px]" style={{ width: `${progress.fraction * 100}%`, background: clip.color }} />
      )}
    </button>
  )
}

function NowPlaying({
  voice,
  since,
  extra,
  playlist,
  t,
  onOpenList,
  act,
}: {
  voice: RemoteVoice
  since: number
  extra: number
  playlist: RemoteState['playlist']
  t: RemoteText
  onOpenList: () => void
  act: (method: string, params?: unknown) => void
}) {
  const p = voiceProgress(voice, since)
  const details = [
    `-${formatTime(p.remainingSec)}`,
    extra > 0 ? t.playingCount(extra + 1) : null,
    playlist.active ? `${playlist.index + 1}/${playlist.count}` : null,
    playlist.active && playlist.nextName ? t.nextUpLabel(playlist.nextName) : null,
  ].filter(Boolean)

  return (
    <div className="mb-2.5">
      <div className="flex items-center gap-1">
        <button type="button" onClick={onOpenList} className="min-w-0 flex-1 text-left">
          <div className="truncate text-primary">{voice.name}</div>
          <div className="text-[12px] text-muted tnum truncate">{details.join(' · ')}</div>
        </button>
        {playlist.active && (
          <IconButton label={t.previous} onClick={() => act('playlist.previous')}>
            <SkipBack className="w-5 h-5" />
          </IconButton>
        )}
        <IconButton label={voice.isPaused ? t.resume : t.pause} onClick={() => act('playback.pauseToggle', { voiceId: voice.voiceId })}>
          {voice.isPaused ? <Play className="w-5 h-5" /> : <Pause className="w-5 h-5" />}
        </IconButton>
        {playlist.active ? (
          <>
            <IconButton label={t.next} onClick={() => act('playlist.next')}>
              <SkipForward className="w-5 h-5" />
            </IconButton>
            <IconButton label={t.stopList} onClick={() => act('playlist.stop')}>
              <X className="w-5 h-5" />
            </IconButton>
          </>
        ) : (
          <IconButton label={t.stop} onClick={() => act('playback.stopClip', { id: voice.voiceId })}>
            <X className="w-5 h-5" />
          </IconButton>
        )}
      </div>
      <Progress fraction={p.fraction} color={voice.color} />
    </div>
  )
}

function MixerPanel({ state, t, act }: { state: RemoteState; t: RemoteText; act: (method: string, params?: unknown) => void }) {
  const pct = (v: number) => `${Math.round(v * 100)}%`
  const db = (v: number) => `${v > 0 ? '+' : ''}${v.toFixed(1)} dB`
  return (
    <div className="flex flex-col gap-4">
      <Level
        label={t.send}
        value={state.sendVolume}
        min={0}
        max={1.5}
        step={0.01}
        format={pct}
        disabled={state.soundboardMuted}
        onChange={(value) => act('remote.setLevel', { target: 'send', value })}
        toggle={<Switch checked={!state.soundboardMuted} onChange={() => act('sounds.toggleMute')} label={t.sounds} />}
      />
      {state.micPassthrough && (
        <Level
          label={t.micGain}
          value={state.micGainDb}
          min={-18}
          max={18}
          step={0.5}
          format={db}
          disabled={state.micMuted}
          onChange={(value) => act('remote.setLevel', { target: 'mic', value })}
          toggle={<Switch checked={!state.micMuted} onChange={() => act('mic.toggleMute')} label={t.mic} />}
        />
      )}
      {state.browserOpen && (
        <Level
          label={t.browser}
          value={state.browserVolume}
          min={0}
          max={1.5}
          step={0.01}
          format={pct}
          disabled={!state.browserMixEnabled}
          onChange={(value) => act('remote.setLevel', { target: 'browser', value })}
          toggle={
            <Switch
              checked={state.browserMixEnabled}
              onChange={() => act('remote.toggle', { target: 'browserMix' })}
              label={t.browserMix}
            />
          }
        />
      )}
      {state.micPassthrough && (
        <Line label={t.ducking}>
          <Switch checked={state.duckingEnabled} onChange={() => act('remote.toggle', { target: 'ducking' })} label={t.ducking} />
        </Line>
      )}
    </div>
  )
}

/** A fader that ignores the PC's value while the finger is on it, and sends at most every 120 ms. */
function Level({
  label,
  value,
  min,
  max,
  step,
  format,
  disabled,
  onChange,
  toggle,
}: {
  label: string
  value: number
  min: number
  max: number
  step: number
  format: (v: number) => string
  disabled?: boolean
  onChange: (v: number) => void
  toggle: ReactNode
}) {
  const [draft, setDraft] = useState<number | null>(null)
  const lastSent = useRef(0)
  const lastValue = useRef<number | null>(null)
  const pending = useRef<number | undefined>(undefined)
  const draftTimer = useRef<number | undefined>(undefined)
  const shown = draft ?? value

  useEffect(
    () => () => {
      window.clearTimeout(pending.current)
      window.clearTimeout(draftTimer.current)
    },
    [],
  )

  const send = (v: number, final: boolean) => {
    window.clearTimeout(pending.current)
    const wait = 120 - (performance.now() - lastSent.current)
    if (final || wait <= 0) {
      if (v === lastValue.current) return
      lastSent.current = performance.now()
      lastValue.current = v
      onChange(v)
    } else {
      pending.current = window.setTimeout(() => send(v, true), wait)
    }
  }

  const end = () => {
    if (draft !== null) send(draft, true)
    lastValue.current = null
    window.clearTimeout(draftTimer.current)
    // Hold the draft a moment so the slider doesn't jump back before the next poll arrives.
    draftTimer.current = window.setTimeout(() => setDraft(null), 1200)
  }

  return (
    <div>
      <div className="flex items-center gap-2 mb-1.5">
        <span className={`text-[14px] ${disabled ? 'text-muted' : 'text-primary'}`}>{label}</span>
        <span className="text-[13px] text-muted tnum">{format(shown)}</span>
        <div className="ml-auto">{toggle}</div>
      </div>
      <input
        type="range"
        min={min}
        max={max}
        step={step}
        value={shown}
        aria-label={label}
        onChange={(e) => {
          window.clearTimeout(draftTimer.current)
          const v = Number(e.target.value)
          setDraft(v)
          send(v, false)
        }}
        onPointerUp={end}
        onPointerCancel={end}
        onKeyUp={end}
        className={`w-full h-8 [accent-color:var(--accent)] ${disabled ? 'opacity-50' : ''}`}
      />
    </div>
  )
}

function Progress({ fraction, color }: { fraction: number; color: string }) {
  return (
    <div className="h-[3px] mt-1.5 rounded-full bg-inset overflow-hidden">
      <div className="h-full rounded-full" style={{ width: `${Math.min(100, fraction * 100)}%`, background: color }} />
    </div>
  )
}

function Sheet({ title, onClose, t, children }: { title: string; onClose: () => void; t: RemoteText; children: ReactNode }) {
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && onClose()
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])
  return (
    <div className="fixed inset-0 z-20 flex flex-col justify-end">
      <button type="button" aria-label={t.close} className="absolute inset-0 bg-black/50" onClick={onClose} />
      <div
        role="dialog"
        aria-label={title}
        className="relative max-h-[85dvh] overflow-y-auto rounded-t-xl bg-elevated border-t border-strong px-4 pt-3"
        style={{ paddingBottom: 'calc(env(safe-area-inset-bottom) + 16px)' }}
      >
        <div className="flex items-center mb-3">
          <h2 className="text-[16px] font-semibold text-primary truncate">{title}</h2>
          <div className="ml-auto -mr-2">
            <IconButton label={t.close} onClick={onClose}>
              <X className="w-5 h-5" />
            </IconButton>
          </div>
        </div>
        {children}
      </div>
    </div>
  )
}

function SheetAction({ onClick, children }: { onClick: () => void; children: ReactNode }) {
  return (
    <button
      type="button"
      onClick={onClick}
      className="h-12 rounded-lg border border-subtle px-4 flex items-center gap-3 text-primary active:bg-surface"
    >
      {children}
    </button>
  )
}

function Line({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div className="flex items-center gap-3 min-h-11">
      <span className="text-[14px] text-primary flex-1">{label}</span>
      {children}
    </div>
  )
}

function Switch({ checked, onChange, label }: { checked: boolean; onChange: (v: boolean) => void; label: string }) {
  return (
    <button
      type="button"
      role="switch"
      aria-checked={checked}
      aria-label={label}
      onClick={() => onChange(!checked)}
      className={`relative w-11 h-6 rounded-full border transition-colors ${checked ? 'bg-[var(--accent-strong)] border-transparent' : 'bg-inset border-strong'}`}
    >
      <span className={`absolute top-0.5 w-5 h-5 rounded-full bg-white transition-[left] ${checked ? 'left-[22px]' : 'left-0.5'}`} />
    </button>
  )
}

function ToggleChip({ on, label, onClick, children }: { on: boolean; label: string; onClick: () => void; children: ReactNode }) {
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
      <span className="hidden min-[420px]:inline">{label}</span>
    </button>
  )
}

function SquareToggle({ on, label, onClick, children }: { on: boolean; label: string; onClick: () => void; children: ReactNode }) {
  return (
    <button
      type="button"
      onClick={onClick}
      aria-pressed={on}
      aria-label={label}
      title={label}
      className={`w-11 h-11 shrink-0 rounded-lg border grid place-items-center ${
        on ? 'border-strong bg-elevated text-accent' : 'border-subtle text-muted'
      }`}
    >
      {children}
    </button>
  )
}

function IconButton({ label, onClick, active, children }: { label: string; onClick: () => void; active?: boolean; children: ReactNode }) {
  return (
    <button
      type="button"
      aria-label={label}
      aria-pressed={active}
      title={label}
      onClick={onClick}
      className={`w-11 h-11 shrink-0 rounded-lg grid place-items-center active:bg-elevated ${active ? 'text-accent' : 'text-secondary'}`}
    >
      {children}
    </button>
  )
}

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <RemoteApp />
  </StrictMode>,
)
