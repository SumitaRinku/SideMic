import { create } from 'zustand'
import { api, bridge, errorMessage } from '../api/bridge'
import { tFor } from '../i18n/translations'
import { applyTextScale } from '../lib/textScale'
import type {
  ActiveVoiceState,
  AppView,
  AppSettings,
  AudioEngineStatus,
  BrowserState,
  Category,
  DeviceInventory,
  DriverInstallProgress,
  FfmpegInstallProgress,
  LanguageCode,
  MeterSnapshot,
  SoundClip,
  SortMode,
  UpdateState,
  PlaylistState,
  RemoteInfo,
  RemoteDevicesState,
  PackImportResult,
  NeuralPackState,
  CustomTtsState,
} from '../types/sidemic'

export type SettingsPage = 'general' | 'library' | 'hotkeys' | 'audio' | 'tts' | 'remote' | 'about'

interface SideMicStore {
  initialized: boolean
  settings: AppSettings
  categories: Category[]
  clips: SoundClip[]
  devices: DeviceInventory
  audioStatus: AudioEngineStatus
  activeVoices: ActiveVoiceState[]
  meters: MeterSnapshot
  browserState: BrowserState
  updateState: UpdateState
  playlist: PlaylistState
  remoteInfo: RemoteInfo
  ffmpegAvailable: boolean
  dataDirectory: string
  isElevated: boolean
  missingClipIds: string[]

  /** Which page fills the main area. The browser keeps playing while the soundboard is shown. */
  view: AppView
  /** Open popovers (dropdowns, menus). The native browser can't be drawn over, so it hides meanwhile. */
  overlayCount: number
  selectedFilter: string
  searchQuery: string
  sortMode: SortMode
  editingClipId: string | null
  showRoutingModal: boolean
  showSettingsModal: boolean
  settingsPage: SettingsPage
  showMusicModal: boolean
  musicReturnToSettings: boolean
  showCloseModal: boolean
  showOnboardingWizard: boolean
  driverProgress: DriverInstallProgress | null
  ffmpegProgress: FfmpegInstallProgress | null
  toastMessage: string | null
  toastAction: { label: string; onAction: () => void } | null

  init: () => Promise<void>
  setView: (view: AppView) => void
  pushOverlay: () => void
  popOverlay: () => void
  setSelectedFilter: (filter: string) => void
  setSearchQuery: (q: string) => void
  setSortMode: (mode: SortMode) => void
  setEditingClipId: (id: string | null) => void
  setShowRoutingModal: (open: boolean) => void
  setShowSettingsModal: (open: boolean) => void
  setSettingsPage: (page: SettingsPage) => void
  openSettingsAt: (page: SettingsPage) => void
  setShowMusicModal: (open: boolean) => void
  setMusicReturnToSettings: (back: boolean) => void
  setShowCloseModal: (open: boolean) => void
  setShowOnboardingWizard: (open: boolean) => void
  setMissingClipIds: (ids: string[]) => void
  showToast: (msg: string, action?: { label: string; onAction: () => void } | null) => void
  dismissToast: () => void
  refreshDevices: () => Promise<boolean>
  setDevices: (devices: DeviceInventory) => void

  updateSettings: (partial: Partial<AppSettings>, immediate?: boolean) => Promise<void>
  importClipsDialog: () => Promise<void>
  generateDemoClips: () => Promise<void>
  updateClip: (clip: SoundClip) => Promise<void>
  deleteClip: (clipId: string) => Promise<void>
  batchUpdateClips: (
    clipIds: string[],
    patch: { categoryId?: string; playMode?: SoundClip['playMode']; loop?: boolean; favorite?: boolean },
  ) => Promise<number>
  batchDeleteClips: (clipIds: string[]) => Promise<number>
  duplicateClip: (clipId: string) => Promise<void>
  reorderClips: (clipIds: string[]) => Promise<void>
  normalizeClip: (clipId: string) => Promise<void>
  normalizeAllClips: () => Promise<number>
  normalizeSelectedClips: (clipIds: string[]) => Promise<number>
  createCategory: (name: string) => Promise<void>
  deleteCategory: (categoryId: string) => Promise<void>
  renameCategory: (categoryId: string, name: string) => Promise<void>
  playClip: (clipId: string, localPreviewOnly?: boolean) => Promise<void>
  releaseHoldClip: (clipId: string) => Promise<void>
  stopClip: (id: string) => Promise<void>
  stopAll: () => Promise<void>
  openBrowser: (url?: string) => Promise<void>
  closeBrowser: () => Promise<void>

  /** Plays the given sounds back to back; categoryId only labels where they came from. */
  startPlaylist: (clipIds: string[], categoryId: string | null, startClipId?: string) => Promise<void>
  playlistNext: () => Promise<void>
  playlistPrevious: () => Promise<void>
  stopPlaylist: () => Promise<void>
  setPlaylistOptions: (shuffle: boolean, repeat: boolean) => Promise<void>
  updateCategory: (category: Category) => Promise<void>
  exportPack: (categoryId: string) => Promise<void>
  importPack: () => Promise<void>
  regenerateRemoteToken: () => Promise<void>
  remoteDevices: RemoteDevicesState
  loadRemoteDevices: () => Promise<void>
  /** Runs one device call and keeps its answer. */
  remoteDeviceAction: (call: () => Promise<RemoteDevicesState>) => Promise<void>
  /** Bumped when the TTS hotkey brings the window up; the text box focuses on change. */
  ttsFocusTick: number
  pttActive: boolean
  neuralPacks: NeuralPackState[]
  loadNeuralPacks: () => Promise<void>
  customTts: CustomTtsState
  loadCustomTts: () => Promise<void>
  setCustomTts: (state: CustomTtsState) => void
}

const idlePlaylist: PlaylistState = { active: false, shuffle: false, repeat: true, index: 0, count: 0 }
const idleRemote: RemoteInfo = { enabled: false, running: false, port: 8790, urls: [] }

const defaultSettings: AppSettings = {
  targetVirtualMicId: null,
  targetVirtualRenderId: null,
  manualRenderMode: false,
  physicalMicId: null,
  micPassthroughEnabled: true,
  micGainDb: 0,
  micMuted: false,
  micInputMode: 'Open',
  micPushToTalkHotkey: '',
  micPushToTalkReleaseMs: 200,
  micPushToTalkCueEnabled: true,
  noiseGateEnabled: true,
  noiseGateThresholdDb: -45,
  virtualOutputVolume: 1.0,
  soundboardMuted: false,
  monitorDeviceId: null,
  monitorEnabled: true,
  monitorVolume: 0.85,
  monitorFollowsSendVolume: false,
  micMonitorEnabled: false,
  duckingEnabled: false,
  duckingAmountDb: -12,
  duckingThresholdDb: -38,
  normalizeTargetDb: -14,
  autoNormalizeOnImport: false,
  musicPreset: 'Off',
  musicHighPassHz: 80,
  musicHighCutEnabled: true,
  musicBassDb: -1.5,
  musicMidDb: 1.0,
  musicTrebleDb: -1.0,
  musicCompressorEnabled: true,
  musicCompressorStrength: 0.45,
  musicLimiterEnabled: true,
  musicLimiterCeilingDb: -1.5,
  stopAllHotkey: 'Ctrl+Shift+S',
  toggleMicMuteHotkey: '',
  toggleSoundboardMuteHotkey: '',
  playRandomHotkey: '',
  randomizeSharedHotkeys: true,
  hotkeyOverlayEnabled: true,
  hotkeyCueEnabled: true,
  theme: 'dark',
  language: 'zh-CN',
  textScale: 1,
  minimizeToTray: true,
  closeBehavior: 'Ask',
  showPadWaveforms: true,
  launchOnStartup: false,
  copyFilesToLibrary: true,
  viewMode: 'grid',
  padDensity: 'comfortable',
  onboardingCompleted: false,
  transitionMode: 'None',
  transitionDurationSec: 1.2,
  browserMixEnabled: true,
  browserVolume: 0.85,
  browserLastUrl: 'https://www.bilibili.com',
  nextCategoryHotkey: '',
  previousCategoryHotkey: '',
  scopeHotkeysToCategory: false,
  hotkeyCategoryId: 'default',
  playlistShuffle: false,
  playlistRepeat: true,
  remoteEnabled: false,
  remotePort: 8790,
  remoteToken: '',
  remoteDevices: [],
  remoteBlockNewDevices: false,
  ttsVoiceId: '',
  ttsRate: 0,
  ttsPitch: 0,
  ttsVolume: 100,
  ttsHotkey: '',
  ttsBarOpen: false,
  ttsRecent: [],
  ttsRoles: [],
  ttsActiveRoleId: '',
  ttsNeuralKeepAliveMin: 5,
  ttsGsvUrl: 'http://127.0.0.1:9880',
  ttsGsvFolder: '',
  ttsDownloadMirror: '',
}

const defaultMeters: MeterSnapshot = {
  soundboardPeak: 0,
  soundboardRms: 0,
  micPeak: 0,
  micRms: 0,
  virtualOutPeak: 0,
  virtualOutRms: 0,
  monitorPeak: 0,
  monitorRms: 0,
  browserPeak: 0,
  browserRms: 0,
  micGateOpen: false,
  duckingActive: false,
}

const defaultBrowserState: BrowserState = {
  isOpen: false,
  isCapturing: false,
  captureSupported: true,
  currentUrl: '',
  title: '',
}

let toastTimer: number | undefined
let settingsFlushTimer: number | undefined
let pendingSettingsSnapshot: AppSettings | null = null
let initStarted = false

function applyAppearanceToDom(theme: 'dark' | 'light', language?: LanguageCode, textScale = 1) {
  applyTextScale(textScale)
  const root = document.documentElement
  if (theme === 'light') {
    root.classList.remove('dark')
    root.classList.add('light')
  } else {
    root.classList.remove('light')
    root.classList.add('dark')
  }
  if (language) root.lang = language
}

/** Skips the call outside the native host and turns failures into a toast. */
// The sort order is remembered between launches, so it doesn't snap back to "recent" every time.
const SORT_MODE_KEY = 'sidemic.sortMode'
const SORT_MODES: SortMode[] = ['manual', 'recent', 'name', 'plays', 'duration']
function loadSortMode(): SortMode {
  try {
    const v = localStorage.getItem(SORT_MODE_KEY) as SortMode | null
    return v && SORT_MODES.includes(v) ? v : 'recent'
  } catch {
    return 'recent'
  }
}

async function guard<T>(get: () => SideMicStore, fn: () => Promise<T>, fallback: T): Promise<T> {
  if (!bridge.isNativeHost) return fallback
  try {
    return await fn()
  } catch (e) {
    get().showToast(errorMessage(e))
    return fallback
  }
}

export const useSideMicStore = create<SideMicStore>((set, get) => ({
  initialized: false,
  settings: defaultSettings,
  categories: [],
  clips: [],
  devices: { renderDevices: [], captureDevices: [], virtualPairs: [] },
  audioStatus: { virtualOutActive: true, monitorActive: true, micActive: true },
  activeVoices: [],
  meters: defaultMeters,
  browserState: defaultBrowserState,
  updateState: { status: 'notInstalled', currentVersion: '', progress: 0 },
  playlist: idlePlaylist,
  remoteInfo: idleRemote,
  ffmpegAvailable: false,
  dataDirectory: '',
  isElevated: false,
  missingClipIds: [],

  view: 'soundboard',
  overlayCount: 0,
  selectedFilter: 'all',
  searchQuery: '',
  sortMode: loadSortMode(),
  editingClipId: null,
  showRoutingModal: false,
  showSettingsModal: false,
  settingsPage: 'general',
  showMusicModal: false,
  musicReturnToSettings: false,
  showCloseModal: false,
  showOnboardingWizard: false,
  driverProgress: null,
  ffmpegProgress: null,
  toastMessage: null,
  toastAction: null,
  pttActive: false,

  init: async () => {
    // Guarded so React StrictMode's double effect invocation (and any remount) cannot register
    // the bridge listeners twice or fire a second getInitialState().
    if (initStarted) return
    initStarted = true

    bridge.on<MeterSnapshot>('meters', (meters) => set({ meters }))
    bridge.on<ActiveVoiceState[]>('playbackState', (activeVoices) => set({ activeVoices }))
    bridge.on<DeviceInventory>('devicesChanged', (devices) => set({ devices }))
    bridge.on<AudioEngineStatus>('audioStatus', (audioStatus) => set({ audioStatus }))
    bridge.on<{ categories: Category[]; clips: SoundClip[] }>('libraryUpdated', (lib) =>
      set((s) => {
        const catIds = new Set(lib.categories.map((c) => c.id))
        const clipIds = new Set(lib.clips.map((c) => c.id))
        const nextFilter =
          s.selectedFilter !== 'all' && s.selectedFilter !== 'favorites' && !catIds.has(s.selectedFilter)
            ? 'all'
            : s.selectedFilter
        return {
          categories: lib.categories,
          clips: lib.clips,
          selectedFilter: nextFilter,
          editingClipId: s.editingClipId && !clipIds.has(s.editingClipId) ? null : s.editingClipId,
          missingClipIds: s.missingClipIds.filter((id) => clipIds.has(id)),
        }
      })
    )
    bridge.on<AppSettings>('settingsUpdated', (incoming) => {
      const settings = { ...defaultSettings, ...incoming }
      applyAppearanceToDom(settings.theme, settings.language, settings.textScale)
      set({ settings })
    })
    bridge.on<DriverInstallProgress>('driverInstallProgress', (driverProgress) => set({ driverProgress }))
    bridge.on<FfmpegInstallProgress>('ffmpegInstallProgress', (ffmpegProgress) =>
      set((s) => ({
        ffmpegProgress,
        ffmpegAvailable: ffmpegProgress.available || (ffmpegProgress.completed && ffmpegProgress.success) ? true : s.ffmpegAvailable,
      }))
    )
    bridge.on<BrowserState>('browserState', (browserState) => set({ browserState }))
    bridge.on('closeRequested', () => set({ showCloseModal: true }))
    bridge.on<AppView>('showView', (view) => set({ view }))
    bridge.on<PlaylistState>('playlistState', (playlist) => set({ playlist }))
    bridge.on<RemoteInfo>('remoteInfo', (remoteInfo) => set({ remoteInfo }))
    bridge.on<RemoteDevicesState>('remoteDevices', (remoteDevices) => set({ remoteDevices }))
    bridge.on<NeuralPackState[]>('neuralTtsState', (neuralPacks) => set({ neuralPacks }))
    bridge.on<CustomTtsState>('customTtsState', (state) => get().setCustomTts(state))
    bridge.on<{ name: string }>('elevatedForeground', (e) => {
      // Fired while an elevated game is in front, where this window is out of sight; show the offer once the user is back.
      const offer = () => {
        const t = tFor(get().settings.language)
        get().showToast(t.elevatedGameToast(e.name), {
          label: t.restartAsAdmin,
          onAction: () => void guard(get, () => api.restartAsAdmin(), false),
        })
      }
      if (document.hasFocus()) offer()
      else window.addEventListener('focus', offer, { once: true })
    })
    bridge.on<{ active: boolean }>('pttState', (payload) => set({ pttActive: Boolean(payload?.active) }))
    bridge.on('ttsFocus', () => {
      set((s) => ({ ttsFocusTick: s.ttsFocusTick + 1 }))
      if (!get().settings.ttsBarOpen) void get().updateSettings({ ttsBarOpen: true }, true)
    })
    bridge.on<{ categoryId: string; name: string; source: string }>('activeCategoryChanged', (e) => {
      // The page follows hotkey and phone page flips; a click in the sidebar already moved it.
      if (e.source === 'ui') return
      set((s) => ({ selectedFilter: e.categoryId, view: s.view }))
      get().showToast(tFor(get().settings.language).pageSwitched(e.name))
    })
    bridge.on<PackImportResult>('packImported', (r) => {
      const t = tFor(get().settings.language)
      if (r.imported && r.category) {
        set({ selectedFilter: r.category.id, view: 'soundboard' })
        get().showToast(t.packImported(r.category.name, r.count ?? 0, r.skipped ?? 0))
      } else if (r.error) {
        get().showToast(r.error)
      }
    })
    bridge.on<{ importedCount: number; failedCount: number; skippedCount: number; firstError?: string | null }>(
      'filesDroppedResult',
      (r) => {
        const t = tFor(get().settings.language)
        if (r.importedCount > 0 && r.failedCount === 0) {
          get().showToast(t.imported(r.importedCount))
        } else if (r.importedCount > 0 && r.failedCount > 0) {
          get().showToast(t.importedPartial(r.importedCount, r.failedCount))
        } else if (r.failedCount > 0) {
          get().showToast(r.firstError || t.importFailed)
        } else if (r.skippedCount > 0) {
          get().showToast(t.importNoSupportedFiles)
        }
      },
    )
    bridge.on<UpdateState>('updateState', (updateState) => {
      const was = get().updateState.status
      set({ updateState })
      if (updateState.status === 'ready' && was !== 'ready' && updateState.newVersion) {
        get().showToast(tFor(get().settings.language).updateReadyToast(updateState.newVersion))
      }
    })
    bridge.on('stateResync', () => {
      if (!bridge.isNativeHost) return
      void api
        .getInitialState()
        .then((state) => {
          const mergedSettings = { ...defaultSettings, ...state.settings }
          applyAppearanceToDom(mergedSettings.theme, mergedSettings.language, mergedSettings.textScale)
          set({
            settings: mergedSettings,
            categories: state.categories,
            clips: state.clips,
            devices: state.devices,
            audioStatus: state.audioStatus ?? { virtualOutActive: true, monitorActive: true, micActive: true },
            activeVoices: state.activeVoices,
            browserState: state.browser ?? defaultBrowserState,
            updateState: state.update ?? get().updateState,
            playlist: state.playlist ?? idlePlaylist,
            remoteInfo: state.remote ?? idleRemote,
            ffmpegAvailable: state.ffmpegAvailable,
            missingClipIds: state.missingClipIds ?? [],
          })
          if (state.remote?.enabled) {
            void get().loadRemoteDevices()
          }
        })
        .catch(() => {})
    })

    if (!bridge.isNativeHost) {
      if (import.meta.env.MODE !== 'production') {
        const { mockCategories, mockClips } = await import('../dev/mockState')
        const q = new URLSearchParams(window.location.search)
        const onboarding = q.has('onboarding')
        const theme = q.get('theme') === 'light' ? 'light' : 'dark'
        const language = q.get('lang') === 'en' ? 'en-US' : 'zh-CN'
        applyAppearanceToDom(theme, language)
        set({
          initialized: true,
          settings: {
            ...defaultSettings,
            theme,
            language,
            viewMode: q.get('view') === 'list' ? 'list' : 'grid',
            onboardingCompleted: !onboarding,
          },
          showSettingsModal: q.has('settings'),
          showRoutingModal: q.has('routing'),
          editingClipId: q.has('editor') ? mockClips[3].id : null,
          categories: mockCategories,
          clips: mockClips,
          showOnboardingWizard: onboarding,
          activeVoices: [
            {
              voiceId: 'mock_voice',
              clipId: mockClips[3].id,
              name: mockClips[3].name,
              color: '#9BBF3A',
              positionSec: 31.5,
              trimStartSec: 0,
              trimEndSec: mockClips[3].durationSec,
              durationSec: mockClips[3].durationSec,
              isPaused: false,
              isLooping: false,
              isLocalPreviewOnly: false,
              isFadingOut: false,
            },
          ],
          meters: { ...defaultMeters, soundboardPeak: 0.62, soundboardRms: 0.3, micPeak: 0.18, micRms: 0.08 },
        })
      } else {
        set({ initialized: true, showOnboardingWizard: true })
      }
      return
    }

    try {
      const state = await api.getInitialState()
      const mergedSettings = { ...defaultSettings, ...state.settings }
      applyAppearanceToDom(mergedSettings.theme, mergedSettings.language, mergedSettings.textScale)
      set({
        initialized: true,
        settings: mergedSettings,
        categories: state.categories,
        clips: state.clips,
        devices: state.devices,
        audioStatus: state.audioStatus ?? { virtualOutActive: true, monitorActive: true, micActive: true },
        activeVoices: state.activeVoices,
        browserState: state.browser ?? defaultBrowserState,
        updateState: state.update ?? get().updateState,
        playlist: state.playlist ?? idlePlaylist,
        remoteInfo: state.remote ?? idleRemote,
        selectedFilter: state.categories.some((c) => c.id === mergedSettings.hotkeyCategoryId) && mergedSettings.scopeHotkeysToCategory
          ? mergedSettings.hotkeyCategoryId
          : 'all',
        ffmpegAvailable: state.ffmpegAvailable,
        dataDirectory: state.dataDirectory,
        isElevated: Boolean(state.isElevated),
        missingClipIds: state.missingClipIds ?? [],
        showOnboardingWizard: !mergedSettings.onboardingCompleted,
      })
      // A library on an unplugged drive, or sounds whose files went away, should not fail silently on first play.
      const tt = tFor(mergedSettings.language)
      const openLibrary = { label: tt.libraryReview, onAction: () => get().openSettingsAt('library') }
      if (state.libraryLocationError) {
        get().showToast(tt.libraryUnreachableToast, openLibrary)
      } else if ((state.missingClipCount ?? 0) > 0) {
        get().showToast(tt.libraryMissingToast(state.missingClipCount ?? 0), openLibrary)
      }
    } catch (e) {
      // Without initial state the app would stay blank with no explanation.
      set({ initialized: true })
      get().showToast(errorMessage(e))
    }
  },

  setView: (view) => set({ view }),
  pushOverlay: () => set((s) => ({ overlayCount: s.overlayCount + 1 })),
  popOverlay: () => set((s) => ({ overlayCount: Math.max(0, s.overlayCount - 1) })),
  setSelectedFilter: (selectedFilter) => {
    set({ selectedFilter, view: 'soundboard' })
    // Picking a category also turns to that page for hotkeys and the phone remote.
    if (get().categories.some((c) => c.id === selectedFilter) && selectedFilter !== get().settings.hotkeyCategoryId) {
      set((s) => ({ settings: { ...s.settings, hotkeyCategoryId: selectedFilter } }))
      void guard(get, () => api.setActiveCategory(selectedFilter), false)
    }
  },
  setSearchQuery: (searchQuery) => set({ searchQuery }),
  setSortMode: (sortMode) => {
    set({ sortMode })
    try {
      localStorage.setItem(SORT_MODE_KEY, sortMode)
    } catch {
      /* storage unavailable: the choice just lasts for this session */
    }
  },
  setEditingClipId: (editingClipId) => set({ editingClipId }),
  setShowRoutingModal: (showRoutingModal) => set({ showRoutingModal }),
  setShowSettingsModal: (showSettingsModal) => set({ showSettingsModal }),
  setSettingsPage: (settingsPage) => set({ settingsPage }),
  openSettingsAt: (settingsPage) => set({ settingsPage, showSettingsModal: true }),
  setShowMusicModal: (showMusicModal) => set({ showMusicModal }),
  setMusicReturnToSettings: (musicReturnToSettings) => set({ musicReturnToSettings }),
  setShowCloseModal: (showCloseModal) => set({ showCloseModal }),
  setShowOnboardingWizard: (showOnboardingWizard) => set({ showOnboardingWizard }),
  setMissingClipIds: (missingClipIds) => set({ missingClipIds }),

  showToast: (toastMessage, toastAction = null) => {
    window.clearTimeout(toastTimer)
    set({ toastMessage, toastAction })
    toastTimer = window.setTimeout(() => set({ toastMessage: null, toastAction: null }), toastAction ? 5000 : 3000)
  },

  dismissToast: () => {
    window.clearTimeout(toastTimer)
    set({ toastMessage: null, toastAction: null })
  },

  refreshDevices: async () => {
    return guard(
      get,
      async () => {
        const [devices, audioStatus] = await Promise.all([api.listDevices(), api.reconfigureAudio()])
        set({ devices, audioStatus })
        return true
      },
      false
    )
  },

  setDevices: (devices) => set({ devices }),

  updateSettings: async (partial, immediate = false) => {
    const next = { ...get().settings, ...partial }
    if (partial.theme || partial.language || partial.textScale !== undefined) {
      applyAppearanceToDom(next.theme, next.language, next.textScale)
    }
    set({ settings: next })

    if (!bridge.isNativeHost) return

    pendingSettingsSnapshot = next
    if (immediate) {
      window.clearTimeout(settingsFlushTimer)
      settingsFlushTimer = undefined
      const snap = pendingSettingsSnapshot
      pendingSettingsSnapshot = null
      if (snap) {
        try {
          await api.updateSettings(snap)
        } catch (e) {
          get().showToast(errorMessage(e))
        }
      }
      return
    }

    if (settingsFlushTimer === undefined) {
      settingsFlushTimer = window.setTimeout(() => {
        settingsFlushTimer = undefined
        const snap = pendingSettingsSnapshot
        pendingSettingsSnapshot = null
        if (snap) void api.updateSettings(snap).catch((e: unknown) => get().showToast(errorMessage(e)))
      }, 45)
    }
  },

  importClipsDialog: async () => {
    const f = get().selectedFilter
    const categories = get().categories
    const catId =
      f !== 'all' && f !== 'favorites'
        ? f
        : (categories.find((c) => c.id === 'default')?.id ?? categories[0]?.id ?? 'default')
    const added = await guard(get, () => api.importClipsDialog(catId), [])
    if (added.length > 0) {
      set((s) => ({ clips: [...s.clips, ...added] }))
      get().showToast(tFor(get().settings.language).imported(added.length))
    }
  },

  generateDemoClips: async () => {
    // The host emits `libraryUpdated` before returning, so the library already holds these clips;
    // appending locally would duplicate every generated one.
    const added = await guard(get, () => api.generateDemoClips(), [])
    if (added.length > 0) {
      get().showToast(tFor(get().settings.language).demosAdded(added.length))
    } else {
      get().showToast(tFor(get().settings.language).demosExist)
    }
  },

  updateClip: async (clip) => {
    set((s) => ({
      clips: s.clips.map((c) => (c.id === clip.id ? clip : c)),
    }))
    const saved = await guard(get, () => api.updateClip(clip), null)
    if (saved) {
      set((s) => ({
        clips: s.clips.map((c) => (c.id === saved.id ? saved : c)),
      }))
    }
  },

  deleteClip: async (clipId) => {
    const snapshot = get().clips.find((c) => c.id === clipId)
    const ok = await guard(get, () => api.deleteClip(clipId), false)
    if (!ok) return
    set((s) => ({
      clips: s.clips.filter((c) => c.id !== clipId),
      editingClipId: s.editingClipId === clipId ? null : s.editingClipId,
    }))
    if (snapshot) {
      const t = tFor(get().settings.language)
      get().showToast(t.deletedClip(snapshot.name), {
        label: t.undo,
        onAction: () => {
          void guard(get, () => api.restoreClip(snapshot), null).then((restored) => {
            if (!restored) return
            set((s) => ({
              clips: s.clips.some((c) => c.id === restored.id) ? s.clips : [...s.clips, restored],
            }))
          })
        },
      })
    }
  },

  batchUpdateClips: async (clipIds, patch) => {
    if (clipIds.length === 0) return 0
    const res = await guard(get, () => api.batchUpdateClips(clipIds, patch), null)
    if (!res) return 0
    set({ clips: res.clips })
    get().showToast(tFor(get().settings.language).batchUpdated(res.count))
    return res.count
  },

  batchDeleteClips: async (clipIds) => {
    if (clipIds.length === 0) return 0
    const idSet = new Set(clipIds)
    const snapshots = get().clips.filter((c) => idSet.has(c.id))
    const res = await guard(get, () => api.batchDeleteClips(clipIds), null)
    if (!res || res.count === 0) return 0
    set((s) => ({
      clips: s.clips.filter((c) => !idSet.has(c.id)),
      editingClipId: s.editingClipId && idSet.has(s.editingClipId) ? null : s.editingClipId,
    }))
    if (snapshots.length > 0) {
      const t = tFor(get().settings.language)
      get().showToast(t.deletedClipsBatch(res.count), {
        label: t.undo,
        onAction: () => {
          void guard(get, () => api.batchRestoreClips(snapshots), null).then((restored) => {
            if (restored) set({ clips: restored.clips })
          })
        },
      })
    }
    return res.count
  },

  duplicateClip: async (clipId) => {
    const copy = await guard(get, () => api.duplicateClip(clipId), null)
    if (copy) set((s) => ({ clips: [...s.clips, copy] }))
  },

  reorderClips: async (clipIds) => {
    const prev = get().clips
    const byId = new Map(prev.map((c) => [c.id, c]))
    const next: SoundClip[] = []
    const seen = new Set<string>()
    for (const id of clipIds) {
      const c = byId.get(id)
      if (c && !seen.has(id)) {
        seen.add(id)
        next.push({ ...c, sortOrder: next.length })
      }
    }
    for (const c of prev) {
      if (!seen.has(c.id)) {
        seen.add(c.id)
        next.push({ ...c, sortOrder: next.length })
      }
    }
    set({ clips: next })
    if (!bridge.isNativeHost) return
    const saved = await guard(get, () => api.reorderClips(next.map((c) => c.id)), null)
    if (saved) set({ clips: saved })
  },

  normalizeClip: async (clipId) => {
    const updated = await guard(get, () => api.normalizeClip(clipId), null)
    if (!updated) return
    set((s) => ({
      clips: s.clips.map((c) => (c.id === updated.id ? updated : c)),
    }))
    get().showToast(tFor(get().settings.language).normalized(`${updated.gainDb >= 0 ? '+' : ''}${updated.gainDb.toFixed(1)}`))
  },

  normalizeAllClips: async () => {
    const res = await guard(get, () => api.normalizeAllClips(), null)
    if (!res) return 0
    set({ clips: res.clips })
    get().showToast(tFor(get().settings.language).normalizedAll(res.count))
    return res.count
  },

  normalizeSelectedClips: async (clipIds) => {
    if (clipIds.length === 0) return 0
    const res = await guard(get, () => api.normalizeSelectedClips(clipIds), null)
    if (!res) return 0
    set({ clips: res.clips })
    get().showToast(tFor(get().settings.language).normalizedAll(res.count))
    return res.count
  },

  createCategory: async (name) => {
    const cat = await guard(get, () => api.createCategory(name), null)
    if (cat) set((s) => ({ categories: [...s.categories, cat] }))
  },

  renameCategory: async (categoryId, name) => {
    const trimmed = name.trim()
    const current = get().categories.find((c) => c.id === categoryId)
    if (!current || !trimmed || trimmed === current.name) return
    set((s) => ({ categories: s.categories.map((c) => (c.id === categoryId ? { ...c, name: trimmed } : c)) }))
    const saved = await guard(get, () => api.updateCategory({ ...current, name: trimmed }), null)
    if (!saved && bridge.isNativeHost) {
      // Roll back the optimistic rename if the host rejected it.
      set((s) => ({ categories: s.categories.map((c) => (c.id === categoryId ? current : c)) }))
    }
  },

  deleteCategory: async (categoryId) => {
    const ok = await guard(get, () => api.deleteCategory(categoryId), false)
    if (!ok) return
    set((s) => ({
      categories: s.categories.filter((c) => c.id !== categoryId),
      clips: s.clips.map((clip) => (clip.categoryId === categoryId ? { ...clip, categoryId: 'default' } : clip)),
      selectedFilter: s.selectedFilter === categoryId ? 'all' : s.selectedFilter,
    }))
  },

  playClip: async (clipId, localPreviewOnly = false) => {
    try {
      await api.playClip(clipId, localPreviewOnly)
      if (!localPreviewOnly) {
        set((s) => ({
          clips: s.clips.map((c) => (c.id === clipId ? { ...c, playCount: c.playCount + 1 } : c)),
        }))
      }
    } catch (e) {
      get().showToast(errorMessage(e))
    }
  },

  releaseHoldClip: async (clipId) => {
    await guard(get, () => api.releaseHoldClip(clipId), false)
  },

  stopClip: async (id) => {
    await guard(get, () => api.stopClip(id), false)
  },

  stopAll: async () => {
    await guard(get, () => api.stopAll(), false)
  },

  openBrowser: async (url) => {
    set({ view: 'browser' })
    await guard(get, () => api.openBrowser(url), false)
  },

  closeBrowser: async () => {
    set({ view: 'soundboard' })
    await guard(get, () => api.closeBrowser(), false)
  },

  startPlaylist: async (clipIds, categoryId, startClipId) => {
    if (clipIds.length === 0) return
    const state = await guard(get, () => api.startPlaylist({ clipIds, categoryId, startClipId }), null)
    if (state) set({ playlist: state })
  },
  playlistNext: async () => {
    const state = await guard(get, () => api.playlistNext(), null)
    if (state) set({ playlist: state })
  },
  playlistPrevious: async () => {
    const state = await guard(get, () => api.playlistPrevious(), null)
    if (state) set({ playlist: state })
  },
  stopPlaylist: async () => {
    const state = await guard(get, () => api.stopPlaylist(), null)
    set({ playlist: state ?? { ...get().playlist, active: false } })
  },
  setPlaylistOptions: async (shuffle, repeat) => {
    set((s) => ({
      playlist: { ...s.playlist, shuffle, repeat },
      settings: { ...s.settings, playlistShuffle: shuffle, playlistRepeat: repeat },
    }))
    const state = await guard(get, () => api.setPlaylistOptions(shuffle, repeat), null)
    if (state) set({ playlist: state })
  },

  updateCategory: async (category) => {
    const previous = get().categories.find((c) => c.id === category.id)
    set((s) => ({ categories: s.categories.map((c) => (c.id === category.id ? category : c)) }))
    const saved = await guard(get, () => api.updateCategory(category), null)
    if (!saved && previous && bridge.isNativeHost) {
      set((s) => ({ categories: s.categories.map((c) => (c.id === category.id ? previous : c)) }))
    }
  },

  exportPack: async (categoryId) => {
    const r = await guard(get, () => api.exportPackDialog(categoryId), null)
    if (r?.exported) get().showToast(tFor(get().settings.language).packExported(r.count ?? 0, r.skipped ?? 0))
  },

  importPack: async () => {
    // The result also arrives as a libraryUpdated event; the toast comes from here.
    const r = await guard(get, () => api.importPackDialog(), null)
    if (r?.imported && r.category) {
      set({ selectedFilter: r.category.id, view: 'soundboard' })
      get().showToast(tFor(get().settings.language).packImported(r.category.name, r.count ?? 0, r.skipped ?? 0))
    }
  },

  ttsFocusTick: 0,
  customTts: { models: [], import: { busy: false, stage: '' } },
  loadCustomTts: async () => {
    if (!bridge.isNativeHost) {
      set({
        customTts: {
          models: [{ id: 'dev1', name: 'zh_CN-xiao_ya-medium-int8', kind: 'vits', speakers: 1, sizeBytes: 20_000_000 }],
          import: { busy: false, stage: '' },
        },
      })
      return
    }
    const state = await guard(get, () => api.customTtsList(), null)
    if (state) set({ customTts: state })
  },
  setCustomTts: (state) => {
    // An import that just finished: say so once.
    const before = get().customTts.import
    if (before.busy && !state.import.busy) {
      const t = tFor(get().settings.language)
      if (state.import.imported) get().showToast(t.ttsImported(state.import.imported))
    }
    set({ customTts: state })
  },
  neuralPacks: [],
  loadNeuralPacks: async () => {
    if (!bridge.isNativeHost) {
      set({
        neuralPacks: [
          { id: 'kokoro', installed: true, downloadBytes: 364855331, busy: false, stage: '', receivedBytes: 0, totalBytes: 0 },
          { id: 'aishell3', installed: false, downloadBytes: 31559701 + 27162680, busy: true, stage: 'downloading', receivedBytes: 12_000_000, totalBytes: 58_722_381 },
        ],
      })
      return
    }
    const packs = await guard(get, () => api.neuralTtsState(), null)
    if (packs) set({ neuralPacks: packs })
  },
  remoteDevices: { devices: [], pending: [], blockNew: false, online: 0 },
  loadRemoteDevices: async () => {
    if (!bridge.isNativeHost) {
      set({
        remoteDevices: {
          devices: [
            { id: 'd1', name: 'iPhone · Safari', blocked: false, online: true, lastIp: '192.168.1.23', lastSeenUtc: new Date().toISOString() },
            { id: 'd2', name: 'Android · Chrome', blocked: false, online: false, lastIp: '192.168.1.31', lastSeenUtc: new Date(Date.now() - 3 * 3600e3).toISOString() },
            { id: 'd3', name: 'iPad · Safari', blocked: true, online: false, lastIp: '192.168.1.40', lastSeenUtc: null },
          ],
          pending: [{ id: 'p1', name: 'Android · Edge', ip: '192.168.1.52' }],
          blockNew: false,
          online: 1,
        },
      })
      return
    }
    const state = await guard(get, () => api.remoteDevices(), null)
    if (state) set({ remoteDevices: state })
  },
  remoteDeviceAction: async (call) => {
    const state = await guard(get, call, null)
    if (state) set({ remoteDevices: state })
  },
  regenerateRemoteToken: async () => {
    const info = await guard(get, () => api.regenerateRemoteToken(), null)
    if (info) set({ remoteInfo: info })
  },
}))
