import type { AppSettings, Category, SoundClip } from '../types/sidemic'

export type GlobalHotkeyField =
  | 'stopAllHotkey'
  | 'toggleMicMuteHotkey'
  | 'micPushToTalkHotkey'
  | 'toggleSoundboardMuteHotkey'
  | 'playRandomHotkey'
  | 'nextCategoryHotkey'
  | 'previousCategoryHotkey'
  | 'ttsHotkey'

type HotkeyLabels = {
  hkStopAll: string
  hkMicMute: string
  hkMicPtt: string
  hkSoundboardMute: string
  hkPlayRandom: string
  hkNextPage: string
  hkPreviousPage: string
  tts: string
}

function globalHotkeyEntries(settings: AppSettings, t: HotkeyLabels): Array<[GlobalHotkeyField, string, string]> {
  return [
    ['stopAllHotkey', settings.stopAllHotkey, t.hkStopAll],
    ['toggleMicMuteHotkey', settings.toggleMicMuteHotkey, t.hkMicMute],
    ['micPushToTalkHotkey', settings.micPushToTalkHotkey, t.hkMicPtt],
    ['toggleSoundboardMuteHotkey', settings.toggleSoundboardMuteHotkey, t.hkSoundboardMute],
    ['playRandomHotkey', settings.playRandomHotkey, t.hkPlayRandom],
    ['nextCategoryHotkey', settings.nextCategoryHotkey, t.hkNextPage],
    ['previousCategoryHotkey', settings.previousCategoryHotkey, t.hkPreviousPage],
    ['ttsHotkey', settings.ttsHotkey, t.tts],
  ]
}

function sceneConflict(hotkey: string, exceptSceneId: string | null, settings: AppSettings): string | null {
  return (
    settings.scenes.find((s) => s.id !== exceptSceneId && s.hotkey && s.hotkey.toLowerCase() === hotkey)?.name ?? null
  )
}

export function isMouseHotkey(hotkey: string | undefined): boolean {
  const trimmed = (hotkey ?? '').trim()
  if (!trimmed) return false
  const plus = trimmed.lastIndexOf('+')
  const key = (plus >= 0 ? trimmed.slice(plus + 1) : trimmed).trim().toLowerCase()
  return key === 'mousemiddle' || key === 'mousex1' || key === 'mousex2'
}

export function findClipHotkeyConflict(
  hotkey: string,
  clipId: string,
  categoryId: string,
  settings: AppSettings,
  clips: SoundClip[],
  categories: Category[],
  t: HotkeyLabels,
): string | null {
  const lower = hotkey.trim().toLowerCase()
  if (!lower) return null

  if (!settings.randomizeSharedHotkeys) {
    const shared = clips.find(
      (c) =>
        c.id !== clipId &&
        c.hotkey.toLowerCase() === lower &&
        (!settings.scopeHotkeysToCategory || c.categoryId === categoryId),
    )
    if (shared) return shared.name
  }

  const cat = categories.find((c) => (c.hotkey ?? '').toLowerCase() === lower)
  if (cat) return cat.name

  const scene = sceneConflict(lower, null, settings)
  if (scene) return scene

  return globalHotkeyEntries(settings, t).find(([, key]) => key.toLowerCase() === lower)?.[2] ?? null
}

export function findCategoryHotkeyConflict(
  hotkey: string | undefined,
  categoryId: string,
  settings: AppSettings,
  clips: SoundClip[],
  categories: Category[],
  t: HotkeyLabels,
): string | null {
  const lower = (hotkey ?? '').trim().toLowerCase()
  if (!lower) return null

  const clip = clips.find((c) => c.hotkey.toLowerCase() === lower)
  if (clip) return clip.name

  const other = categories.find((c) => c.id !== categoryId && (c.hotkey ?? '').toLowerCase() === lower)
  if (other) return other.name

  const scene = sceneConflict(lower, null, settings)
  if (scene) return scene

  return globalHotkeyEntries(settings, t).find(([, key]) => key.toLowerCase() === lower)?.[2] ?? null
}

export function findGlobalHotkeyConflict(
  selfField: GlobalHotkeyField,
  settings: AppSettings,
  clips: SoundClip[],
  categories: Category[],
  t: HotkeyLabels,
): string | null {
  const lower = settings[selfField].trim().toLowerCase()
  if (!lower) return null

  const otherGlobal = globalHotkeyEntries(settings, t).find(
    ([field, key]) => field !== selfField && key.toLowerCase() === lower,
  )
  if (otherGlobal) return otherGlobal[2]

  const cat = categories.find((c) => (c.hotkey ?? '').toLowerCase() === lower)
  if (cat) return cat.name

  const clip = clips.find((c) => c.hotkey.toLowerCase() === lower)
  if (clip) return clip.name

  return sceneConflict(lower, null, settings)
}

export function findSceneHotkeyConflict(
  hotkey: string,
  sceneId: string,
  settings: AppSettings,
  clips: SoundClip[],
  categories: Category[],
  t: HotkeyLabels,
): string | null {
  const lower = hotkey.trim().toLowerCase()
  if (!lower) return null

  const other = sceneConflict(lower, sceneId, settings)
  if (other) return other

  const clip = clips.find((c) => c.hotkey.toLowerCase() === lower)
  if (clip) return clip.name

  const cat = categories.find((c) => (c.hotkey ?? '').toLowerCase() === lower)
  if (cat) return cat.name

  return globalHotkeyEntries(settings, t).find(([, key]) => key.toLowerCase() === lower)?.[2] ?? null
}
