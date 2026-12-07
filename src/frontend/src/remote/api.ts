export type RemoteCategory = { id: string; name: string; icon?: string }
export type RemoteClip = {
  id: string
  name: string
  categoryId: string
  color: string
  favorite: boolean
  durationSec: number
  hotkey: string
}
export type RemoteVoice = {
  voiceId: string
  clipId: string
  name: string
  color: string
  positionSec: number
  trimStartSec: number
  trimEndSec: number
  durationSec: number
  isPaused: boolean
  isLooping: boolean
}
export type RemotePlaylist = {
  active: boolean
  categoryId: string | null
  shuffle: boolean
  repeat: boolean
  index: number
  count: number
  currentClipId: string | null
  nextName: string | null
}
export type RemoteState = {
  version: string
  categories: RemoteCategory[] | null
  clips: RemoteClip[] | null
  activeVoices: RemoteVoice[]
  playlist: RemotePlaylist
  activeCategoryId: string
  micMuted: boolean
  soundboardMuted: boolean
  language: string
  theme: 'dark' | 'light'
  sendVolume: number
  micGainDb: number
  micPassthrough: boolean
  browserVolume: number
  browserMixEnabled: boolean
  browserOpen: boolean
  duckingEnabled: boolean
  playlistShuffle: boolean
  playlistRepeat: boolean
  ttsRecent: string[]
  ttsRoles: { id: string; name: string }[]
  ttsActiveRoleId: string
  /** The computer's name, and what it calls this phone. */
  pcName: string
  deviceName: string
}

/** Why the PC isn't letting this phone in (yet). */
export type DeviceGate = 'pending' | 'blocked' | 'paused' | 'unknown'
export const deviceGates: readonly string[] = ['pending', 'blocked', 'paused', 'unknown']

export class RemoteError extends Error {
  constructor(
    message: string,
    readonly status: number,
    readonly code?: string,
  ) {
    super(message)
  }
}

const key = new URLSearchParams(location.search).get('k') ?? ''

const storageKey = 'sidemic.remote.device'
/** Where phones paired before the rename kept their id; read so the PC still knows them. */
const legacyStorageKey = 'voxdeck.remote.device'

function readDevice(key: string): { id: string; name: string } | null {
  try {
    const saved = JSON.parse(localStorage.getItem(key) ?? 'null') as { id?: string; name?: string } | null
    if (saved?.id && /^[0-9a-f]{32}$/.test(saved.id)) return { id: saved.id, name: saved.name || guessDeviceName() }
  } catch {
    // Unreadable: make a new one.
  }
  return null
}

/**
 * Who this phone is, kept in the browser: the PC allows or blocks a device by this id. The page is
 * served over plain http on the LAN, where crypto.randomUUID isn't available, so the id is made by hand.
 */
function loadDevice(): { id: string; name: string } {
  let device = readDevice(storageKey) ?? readDevice(legacyStorageKey)
  if (!device) {
    const bytes = crypto.getRandomValues(new Uint8Array(16))
    device = { id: Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join(''), name: guessDeviceName() }
  }
  try {
    localStorage.setItem(storageKey, JSON.stringify(device))
  } catch {
    // Private mode: this visit only, and the PC will ask again next time.
  }
  return device
}

/** "iPhone · Safari", "SM-S9180 · Chrome": enough for someone at the PC to tell phones apart. */
export function guessDeviceName(ua = navigator.userAgent, touch = navigator.maxTouchPoints) {
  let os = 'Device'
  if (/iPhone/.test(ua)) os = 'iPhone'
  else if (/iPad/.test(ua) || (/Macintosh/.test(ua) && touch > 1)) os = 'iPad'
  else if (/Android/.test(ua)) {
    const model = /Android[^;)]*;\s*([^;)]+?)(?:\s+Build\/|\))/.exec(ua)?.[1]?.trim()
    os = model && model.length > 1 && model !== 'K' ? model : 'Android'
  } else if (/Windows/.test(ua)) os = 'Windows'
  else if (/Mac OS X/.test(ua)) os = 'Mac'

  const browser = /MicroMessenger/.test(ua)
    ? 'WeChat'
    : /\bQQ\//.test(ua)
      ? 'QQ'
      : /EdgA|EdgiOS|Edg\//.test(ua)
        ? 'Edge'
        : /Firefox|FxiOS/.test(ua)
          ? 'Firefox'
          : /CriOS|Chrome/.test(ua)
            ? 'Chrome'
            : /Safari/.test(ua)
              ? 'Safari'
              : ''
  return browser ? `${os} · ${browser}` : os
}

export const device = loadDevice()
let rpcId = 0

export async function rpc<T = unknown>(method: string, params?: unknown): Promise<T> {
  const res = await fetch('/api/rpc', {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      'X-SideMic-Key': key,
      'X-SideMic-Device': device.id,
      'X-SideMic-Device-Name': encodeURIComponent(device.name),
    },
    body: JSON.stringify({ id: String(++rpcId), method, params: params ?? {} }),
  })
  if (!res.ok) throw new RemoteError(res.statusText, res.status)
  const body = (await res.json()) as { ok: boolean; result?: T; error?: string; code?: string | null }
  if (!body.ok) throw new RemoteError(body.error ?? 'error', 200, body.code ?? undefined)
  return body.result as T
}

/** Where a voice is now, carried forward from the last poll so progress moves between polls. */
export function voiceProgress(v: RemoteVoice, sinceMs: number) {
  const start = v.trimStartSec
  const end = v.trimEndSec > 0 ? v.trimEndSec : v.durationSec
  const length = Math.max(0.001, end - start)
  let pos = v.positionSec + (v.isPaused ? 0 : sinceMs / 1000)
  if (v.isLooping) pos = start + ((pos - start) % length)
  pos = Math.min(end, Math.max(start, pos))
  return { fraction: (pos - start) / length, remainingSec: end - pos }
}

export function formatTime(sec: number) {
  // Short sounds read better in tenths, like the cards on the PC.
  if (sec < 10) return `${Math.max(0, sec).toFixed(1)}s`
  const s = Math.max(0, Math.round(sec))
  return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}`
}
