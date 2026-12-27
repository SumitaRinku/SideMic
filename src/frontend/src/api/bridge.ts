import type {
  ActiveVoiceState,
  AppSettings,
  AudioEngineStatus,
  BrowserState,
  BrowserViewport,
  Category,
  DeviceInventory,
  DriverInstallProgress,
  FfmpegInstallProgress,
  InitialAppState,
  LoopbackTestResult,
  MeterSnapshot,
  SoundClip,
  AppView,
  UpdateState,
  LibraryInfo,
  PlaylistState,
  RemoteInfo,
  RemoteDevicesState,
  PackImportResult,
  TtsVoice,
  NeuralPackState,
  CustomTtsState,
  GsvStatus,
  GsvImportRequest,
  GsvGuess,
} from '../types/sidemic'

interface WebView2Bridge {
  postMessage: (message: unknown) => void
  postMessageWithAdditionalObjects: (message: unknown, additionalObjects: unknown[]) => void
  addEventListener: (type: 'message', listener: (ev: MessageEvent) => void) => void
}

declare global {
  interface Window {
    chrome?: {
      webview?: WebView2Bridge
    }
  }
}

type EventHandler = (payload: unknown) => void

class SideMicBridge {
  private pending = new Map<string, { resolve: (v: unknown) => void; reject: (e: Error) => void }>()
  private listeners = new Map<string, Set<EventHandler>>()
  private seq = 0

  constructor() {
    const wv = window.chrome?.webview
    if (wv) {
      wv.addEventListener('message', (ev: MessageEvent) => {
        const data = typeof ev.data === 'string' ? JSON.parse(ev.data) : ev.data
        if (!data || typeof data !== 'object') return

        if ('id' in data && data.id) {
          const item = this.pending.get(data.id)
          if (item) {
            this.pending.delete(data.id)
            if (data.ok) {
              item.resolve(data.result)
            } else {
              item.reject(new Error(data.error || 'Unknown RPC error'))
            }
          }
          return
        }

        if ('event' in data && data.event) {
          const set = this.listeners.get(data.event)
          if (set) {
            for (const fn of set) fn(data.payload)
          }
        }
      })
    }
  }

  public get isNativeHost(): boolean {
    return Boolean(window.chrome?.webview)
  }

  public on<T = unknown>(eventName: string, handler: (payload: T) => void): () => void {
    let set = this.listeners.get(eventName)
    if (!set) {
      set = new Set()
      this.listeners.set(eventName, set)
    }
    const wrapped = handler as EventHandler
    set.add(wrapped)
    return () => set!.delete(wrapped)
  }

  public postDroppedFiles(files: FileList | File[], categoryId?: string): void {
    const wv = window.chrome?.webview
    const arr = Array.from(files)
    if (wv?.postMessageWithAdditionalObjects && arr.length > 0) {
      wv.postMessageWithAdditionalObjects({ type: 'dropFiles', categoryId: categoryId ?? 'default' }, arr)
    }
  }

  public call<T = unknown>(method: string, params?: Record<string, unknown>): Promise<T> {
    const wv = window.chrome?.webview
    if (!wv) {
      return Promise.reject(new Error(`WebView2 host unavailable for ${method}`))
    }

    const id = `rpc_${++this.seq}_${Date.now()}`
    return new Promise<T>((resolve, reject) => {
      this.pending.set(id, {
        resolve: resolve as (v: unknown) => void,
        reject,
      })
      wv.postMessage(JSON.stringify({ id, method, params: params ?? {} }))
    })
  }
}

export const bridge = new SideMicBridge()

export const api = {
  getInitialState: () => bridge.call<InitialAppState>('app.getInitialState'),
  minimizeWindow: () => bridge.call<boolean>('window.minimize'),
  toggleMaximizeWindow: () => bridge.call<boolean>('window.toggleMaximize'),
  closeWindow: () => bridge.call<boolean>('window.close'),
  minimizeToTray: () => bridge.call<boolean>('window.minimizeToTray'),
  exitApp: () => bridge.call<boolean>('window.exit'),
  startWindowDrag: () => bridge.call<boolean>('window.startDrag'),
  startWindowResizeTop: () => bridge.call<boolean>('window.startResizeTop'),

  listDevices: () => bridge.call<DeviceInventory>('devices.list'),
  fixDeviceHealth: (deviceId: string) =>
    bridge.call<{ fixedOk: boolean; devices: DeviceInventory }>('devices.fixHealth', { deviceId }),
  openSoundSettings: () => bridge.call<boolean>('devices.openSoundSettings'),
  verifyLoopback: (renderDeviceId?: string | null, captureDeviceId?: string | null) =>
    bridge.call<LoopbackTestResult>('devices.verifyLoopback', { renderDeviceId, captureDeviceId }),
  playMonitorTestTone: () => bridge.call<boolean>('audio.playMonitorTestTone'),
  reconfigureAudio: () => bridge.call<AudioEngineStatus>('audio.reconfigure'),

  installDriverOnline: () => bridge.call<boolean>('driver.installOnline'),
  installDriverFromZip: () => bridge.call<boolean>('driver.installFromZip'),
  openDriverOfficialPage: () => bridge.call<boolean>('driver.openOfficialPage'),

  installFfmpeg: () => bridge.call<boolean>('ffmpeg.install'),
  cancelFfmpegInstall: () => bridge.call<boolean>('ffmpeg.cancel'),
  importLocalFfmpeg: () => bridge.call<boolean>('ffmpeg.importLocal'),

  importClipsDialog: (categoryId: string) =>
    bridge.call<SoundClip[]>('clips.importDialog', { categoryId }),
  generateDemoClips: () => bridge.call<SoundClip[]>('clips.generateDemo'),
  updateClip: (clip: SoundClip) => bridge.call<SoundClip>('clips.update', { clip }),
  deleteClip: (clipId: string) => bridge.call<boolean>('clips.delete', { clipId }),
  restoreClip: (clip: SoundClip) => bridge.call<SoundClip>('clips.restore', { clip }),
  batchUpdateClips: (
    clipIds: string[],
    patch: { categoryId?: string; playMode?: SoundClip['playMode']; loop?: boolean; favorite?: boolean },
  ) => bridge.call<{ count: number; clips: SoundClip[] }>('clips.batchUpdate', { clipIds, ...patch }),
  batchDeleteClips: (clipIds: string[]) => bridge.call<{ count: number }>('clips.batchDelete', { clipIds }),
  batchRestoreClips: (clips: SoundClip[]) => bridge.call<{ count: number; clips: SoundClip[] }>('clips.batchRestore', { clips }),
  duplicateClip: (clipId: string) => bridge.call<SoundClip>('clips.duplicate', { clipId }),
  reorderClips: (clipIds: string[]) => bridge.call<SoundClip[]>('clips.reorder', { clipIds }),
  normalizeClip: (clipId: string) => bridge.call<SoundClip>('clips.normalize', { clipId }),
  normalizeAllClips: () => bridge.call<{ count: number; clips: SoundClip[] }>('clips.normalizeAll'),
  normalizeSelectedClips: (clipIds: string[]) =>
    bridge.call<{ count: number; clips: SoundClip[] }>('clips.normalizeSelected', { clipIds }),
  getClipWaveform: (clipId: string) => bridge.call<SoundClip>('clips.getWaveform', { clipId }),

  createCategory: (name: string) => bridge.call<Category>('categories.create', { name }),
  updateCategory: (category: Category) =>
    bridge.call<Category>('categories.update', { category }),
  deleteCategory: (categoryId: string) =>
    bridge.call<boolean>('categories.delete', { categoryId }),

  playClip: (clipId: string, localPreviewOnly = false) =>
    bridge.call<{ voiceId: string }>('playback.play', { clipId, localPreviewOnly }),
  releaseHoldClip: (clipId: string) => bridge.call<boolean>('playback.releaseHold', { clipId }),
  stopClip: (id: string) => bridge.call<boolean>('playback.stopClip', { id }),
  stopAll: () => bridge.call<boolean>('playback.stopAll'),
  pauseToggle: (voiceId?: string) => bridge.call<boolean>('playback.pauseToggle', { voiceId }),
  seekVoice: (voiceId: string, positionSec: number) =>
    bridge.call<boolean>('playback.seek', { voiceId, positionSec }),

  updateSettings: (settings: AppSettings) =>
    bridge.call<AppSettings>('settings.update', { settings }),

  /** Saves the current sound settings as a new scene, or over the scene `id`. Resolves to the scene id. */
  saveScene: (name: string, id?: string) => bridge.call<string>('scenes.save', { name, id }),
  applyScene: (id: string) => bridge.call<string>('scenes.apply', { id }),
  updateScene: (id: string, change: { name?: string; hotkey?: string }) =>
    bridge.call<boolean>('scenes.update', { id, ...change }),
  deleteScene: (id: string) => bridge.call<boolean>('scenes.delete', { id }),

  startHotkeyRecord: () => bridge.call<boolean>('hotkeys.startRecord'),
  cancelHotkeyRecord: () => bridge.call<boolean>('hotkeys.cancelRecord'),

  exportBackupDialog: (includeAudio: boolean) =>
    bridge.call<{ exported: boolean; path?: string }>('backup.exportDialog', { includeAudio }),
  importBackupDialog: () =>
    bridge.call<{ imported: boolean; missingCount?: number }>('backup.importDialog'),

  getLibraryInfo: () => bridge.call<LibraryInfo>('library.getInfo'),
  moveLibraryDialog: () => bridge.call<{ changed: boolean; info?: LibraryInfo }>('library.moveDialog'),
  openLibraryDialog: () => bridge.call<{ changed: boolean; info?: LibraryInfo }>('library.openDialog'),
  resetLibraryLocation: () => bridge.call<{ changed: boolean; info?: LibraryInfo }>('library.resetLocation'),
  consolidateLibrary: () => bridge.call<{ changed: number }>('library.consolidate'),
  relinkMissingDialog: () => bridge.call<{ relinked: number; stillMissing: number }>('library.relinkDialog'),
  removeUnusedLibraryFiles: () => bridge.call<{ count: number; bytes: number }>('library.removeUnused'),
  openLibraryFolder: () => bridge.call<boolean>('system.openLibraryFolder'),

  openBrowser: (url?: string) => bridge.call<boolean>('browser.open', url ? { url } : {}),
  closeBrowser: () => bridge.call<boolean>('browser.close'),
  checkForUpdates: () => bridge.call<UpdateState>('update.check'),

  startPlaylist: (params: { categoryId?: string | null; clipIds?: string[]; startClipId?: string }) =>
    bridge.call<PlaylistState>('playlist.start', params),
  playlistNext: () => bridge.call<PlaylistState>('playlist.next'),
  playlistPrevious: () => bridge.call<PlaylistState>('playlist.previous'),
  stopPlaylist: () => bridge.call<PlaylistState>('playlist.stop'),
  setPlaylistOptions: (shuffle: boolean, repeat: boolean) =>
    bridge.call<PlaylistState>('playlist.setOptions', { shuffle, repeat }),

  setActiveCategory: (categoryId: string) =>
    bridge.call<boolean>('categories.setActive', { categoryId, source: 'ui' }),

  exportPackDialog: (categoryId: string) =>
    bridge.call<{ exported: boolean; path?: string; count?: number; skipped?: number }>('packs.exportDialog', { categoryId }),
  importPackDialog: () => bridge.call<PackImportResult>('packs.importDialog'),

  getRemoteInfo: () => bridge.call<RemoteInfo>('remote.getInfo'),
  regenerateRemoteToken: () => bridge.call<RemoteInfo>('remote.regenerateToken'),
  remoteDevices: () => bridge.call<RemoteDevicesState>('remote.devices'),
  remoteDeviceAllow: (id: string) => bridge.call<RemoteDevicesState>('remote.deviceAllow', { id }),
  remoteDeviceDeny: (id: string) => bridge.call<RemoteDevicesState>('remote.deviceDeny', { id }),
  remoteDeviceSetBlocked: (id: string, blocked: boolean) => bridge.call<RemoteDevicesState>('remote.deviceSetBlocked', { id, blocked }),
  remoteDeviceRename: (id: string, name: string) => bridge.call<RemoteDevicesState>('remote.deviceRename', { id, name }),
  remoteDeviceForget: (id: string) => bridge.call<RemoteDevicesState>('remote.deviceForget', { id }),
  remoteSetBlockNew: (blockNew: boolean) => bridge.call<RemoteDevicesState>('remote.setBlockNew', { blockNew }),

  getTtsVoices: (refresh = false) => bridge.call<{ voices: TtsVoice[]; effectiveVoiceId: string }>('tts.getVoices', { refresh }),
  /** preview: only you hear it. voiceId/rate/pitch override the saved choice for that one call. */
  ttsSpeak: (
    text: string,
    opts: { preview?: boolean; voiceId?: string; rate?: number; pitch?: number; returnFocus?: boolean } = {}
  ) => bridge.call<{ voiceId: string }>('tts.speak', { text, ...opts }),
  ttsForget: (text: string) => bridge.call<boolean>('tts.forget', { text }),
  ttsSaveAsClip: (text: string, categoryId: string) => bridge.call<SoundClip>('tts.saveAsClip', { text, categoryId }),
  ttsOpenSystemVoices: () => bridge.call<boolean>('tts.openSystemVoices'),
  ttsReturnFocus: () => bridge.call<boolean>('tts.returnFocus'),
  neuralTtsState: () => bridge.call<NeuralPackState[]>('tts.neuralState'),
  neuralTtsInstall: (id: string) => bridge.call<NeuralPackState[]>('tts.neuralInstall', { id }),
  neuralTtsImportArchive: (id: string) => bridge.call<NeuralPackState[]>('tts.neuralImportArchiveDialog', { id }),
  neuralTtsCancel: (id: string) => bridge.call<boolean>('tts.neuralCancel', { id }),
  neuralTtsRemove: (id: string) => bridge.call<NeuralPackState[]>('tts.neuralRemove', { id }),
  customTtsList: () => bridge.call<CustomTtsState>('tts.customList'),
  customTtsImport: () => bridge.call<CustomTtsState>('tts.customImportDialog'),
  customTtsRemove: (id: string) => bridge.call<CustomTtsState>('tts.customRemove', { id }),
  customTtsRename: (id: string, name: string) => bridge.call<CustomTtsState>('tts.customRename', { id, name }),
  gsvPickFile: (kind: 'gpt' | 'sovits' | 'audio', near?: string) =>
    bridge.call<{ path: string | null; guess: GsvGuess | null }>('tts.gsvPickFile', { kind, near }),
  gsvImport: (request: GsvImportRequest) => bridge.call<CustomTtsState>('tts.gsvImport', { ...request }),
  gsvStatus: () => bridge.call<GsvStatus>('tts.gsvStatus'),
  gsvStart: () => bridge.call<GsvStatus>('tts.gsvStart'),
  gsvStop: () => bridge.call<GsvStatus>('tts.gsvStop'),
  gsvPickFolder: () => bridge.call<{ folder: string | null; error: string | null }>('tts.gsvPickFolder'),
  gsvOpenLog: () => bridge.call<boolean>('tts.gsvOpenLog'),
  applyUpdate: () => bridge.call<boolean>('update.apply'),
  openExternalUrl: (url: string) => bridge.call<boolean>('system.openExternalUrl', { url }),
  openDataFolder: () => bridge.call<boolean>('system.openDataFolder'),
  revealFile: (path: string) => bridge.call<boolean>('system.revealFile', { path }),
  restartAsAdmin: () => bridge.call<boolean>('system.restartAsAdmin'),
  setBrowserViewport: (viewport: BrowserViewport) => bridge.call<boolean>('browser.viewport', { viewport }),
  navigateBrowser: (input: string) => bridge.call<boolean>('browser.navigate', { input }),
  browserCommand: (command: 'back' | 'forward' | 'reload' | 'stop' | 'mute' | 'exitFullscreen', flag?: boolean) =>
    bridge.call<boolean>('browser.command', flag === undefined ? { command } : { command, flag }),
}

/** Bridge rejections are not guaranteed to be Error instances; never let a toast render blank. */
export function errorMessage(e: unknown): string {
  if (e instanceof Error && e.message) return e.message
  if (typeof e === 'string' && e) return e
  return document.documentElement.lang.startsWith('en') ? 'Unknown error' : '操作失败'
}

export type BridgeEventTypes = {
  meters: MeterSnapshot
  playbackState: ActiveVoiceState[]
  devicesChanged: DeviceInventory
  libraryUpdated: { categories: Category[]; clips: SoundClip[] }
  settingsUpdated: AppSettings
  hotkeyRecorded: { hotkey: string }
  driverInstallProgress: DriverInstallProgress
  ffmpegInstallProgress: FfmpegInstallProgress
  browserState: BrowserState
  closeRequested: null
  showView: AppView
  updateState: UpdateState
  playlistState: PlaylistState
  activeCategoryChanged: { categoryId: string; name: string; source: string }
  remoteInfo: RemoteInfo
  packImported: PackImportResult
  stateResync: null
}
