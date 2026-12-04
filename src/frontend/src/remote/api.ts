export type RemoteCategory = { id: string; name: string; color: string }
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
}

export class RemoteError extends Error {
  constructor(message: string, readonly status: number) {
    super(message)
  }
}

const key = new URLSearchParams(location.search).get('k') ?? ''
let rpcId = 0

export async function rpc<T = unknown>(method: string, params?: unknown): Promise<T> {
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
