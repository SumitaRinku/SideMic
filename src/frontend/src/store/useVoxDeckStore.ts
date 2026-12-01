import { create } from 'zustand'
import { api, bridge } from '../api/bridge'
import { tFor } from '../i18n/translations'
import type {
  ActiveVoiceState,
  AppSettings,
  Category,
  DeviceInventory,
  DriverInstallProgress,
  MeterSnapshot,
  SoundClip,
  SortMode,
} from '../types/voxdeck'

interface VoxDeckStore {
  initialized: boolean
  settings: AppSettings
  categories: Category[]
  clips: SoundClip[]
  devices: DeviceInventory
  activeVoices: ActiveVoiceState[]
  meters: MeterSnapshot
  ffmpegAvailable: boolean
  dataDirectory: string

  selectedFilter: string
  searchQuery: string
  sortMode: SortMode
  editingClipId: string | null
  showRoutingModal: boolean
  showSettingsModal: boolean
  showOnboardingWizard: boolean
  driverProgress: DriverInstallProgress | null
  toastMessage: string | null

  init: () => Promise<void>
  setSelectedFilter: (filter: string) => void
  setSearchQuery: (q: string) => void
  setSortMode: (mode: SortMode) => void
  setEditingClipId: (id: string | null) => void
  setShowRoutingModal: (open: boolean) => void
  setShowSettingsModal: (open: boolean) => void
  setShowOnboardingWizard: (open: boolean) => void
  showToast: (msg: string) => void
  refreshDevices: () => Promise<void>
  setDevices: (devices: DeviceInventory) => void

  updateSettings: (partial: Partial<AppSettings>, immediate?: boolean) => Promise<void>
  importClipsDialog: () => Promise<void>
  generateDemoClips: () => Promise<void>
  updateClip: (clip: SoundClip) => Promise<void>
  deleteClip: (clipId: string) => Promise<void>
  duplicateClip: (clipId: string) => Promise<void>
  normalizeClip: (clipId: string) => Promise<void>
  createCategory: (name: string, color: string) => Promise<void>
  deleteCategory: (categoryId: string) => Promise<void>
  playClip: (clipId: string, localPreviewOnly?: boolean) => Promise<void>
  releaseHoldClip: (clipId: string) => Promise<void>
  stopClip: (id: string) => Promise<void>
  stopAll: () => Promise<void>
}

const defaultSettings: AppSettings = {
  targetVirtualMicId: null,
  targetVirtualRenderId: null,
  manualRenderMode: false,
  physicalMicId: null,
  micPassthroughEnabled: true,
  micGainDb: 0,
  micMuted: false,
  noiseGateEnabled: true,
  noiseGateThresholdDb: -45,
  virtualOutputVolume: 1.0,
  soundboardMuted: false,
  monitorDeviceId: null,
  monitorEnabled: true,
  monitorVolume: 0.85,
  duckingEnabled: false,
  duckingAmountDb: -12,
  normalizeTargetDb: -14,
  stopAllHotkey: 'Ctrl+Shift+S',
  toggleMicMuteHotkey: '',
  toggleSoundboardMuteHotkey: '',
  theme: 'dark',
  language: 'zh-CN',
  minimizeToTray: true,
  launchOnStartup: false,
  copyFilesToLibrary: false,
  viewMode: 'grid',
  onboardingCompleted: false,
  transitionMode: 'None',
  transitionDurationSec: 1.2,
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
  micGateOpen: false,
  duckingActive: false,
}

let toastTimer: number | undefined
let settingsFlushTimer: number | undefined
let pendingSettingsSnapshot: AppSettings | null = null

function applyThemeToDom(theme: 'dark' | 'light') {
  const root = document.documentElement
  if (theme === 'light') {
    root.classList.remove('dark')
    root.classList.add('light')
  } else {
    root.classList.remove('light')
    root.classList.add('dark')
  }
}

export const useVoxDeckStore = create<VoxDeckStore>((set, get) => ({
  initialized: false,
  settings: defaultSettings,
  categories: [],
  clips: [],
  devices: { renderDevices: [], captureDevices: [], virtualPairs: [] },
  activeVoices: [],
  meters: defaultMeters,
  ffmpegAvailable: false,
  dataDirectory: '',

  selectedFilter: 'all',
  searchQuery: '',
  sortMode: 'recent',
  editingClipId: null,
  showRoutingModal: false,
  showSettingsModal: false,
  showOnboardingWizard: false,
  driverProgress: null,
  toastMessage: null,

  init: async () => {
    bridge.on<MeterSnapshot>('meters', (meters) => set({ meters }))
    bridge.on<ActiveVoiceState[]>('playbackState', (activeVoices) => set({ activeVoices }))
    bridge.on<DeviceInventory>('devicesChanged', (devices) => set({ devices }))
    bridge.on<{ categories: Category[]; clips: SoundClip[] }>('libraryUpdated', (lib) =>
      set({ categories: lib.categories, clips: lib.clips })
    )
    bridge.on<AppSettings>('settingsUpdated', (settings) => {
      applyThemeToDom(settings.theme)
      set({ settings })
    })
    bridge.on<DriverInstallProgress>('driverInstallProgress', (driverProgress) => set({ driverProgress }))

    if (!bridge.isNativeHost) {
      if (import.meta.env.MODE !== 'production') {
        const { mockCategories, mockClips } = await import('../dev/mockState')
        const q = new URLSearchParams(window.location.search)
        const onboarding = q.has('onboarding')
        const theme = q.get('theme') === 'light' ? 'light' : 'dark'
        applyThemeToDom(theme)
        set({
          initialized: true,
          settings: {
            ...defaultSettings,
            theme,
            language: q.get('lang') === 'en' ? 'en-US' : 'zh-CN',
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
              color: mockClips[3].color,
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

    const state = await api.getInitialState()
    applyThemeToDom(state.settings.theme)
    set({
      initialized: true,
      settings: state.settings,
      categories: state.categories,
      clips: state.clips,
      devices: state.devices,
      activeVoices: state.activeVoices,
      ffmpegAvailable: state.ffmpegAvailable,
      dataDirectory: state.dataDirectory,
      showOnboardingWizard: !state.settings.onboardingCompleted,
    })
  },

  setSelectedFilter: (selectedFilter) => set({ selectedFilter }),
  setSearchQuery: (searchQuery) => set({ searchQuery }),
  setSortMode: (sortMode) => set({ sortMode }),
  setEditingClipId: (editingClipId) => set({ editingClipId }),
  setShowRoutingModal: (showRoutingModal) => set({ showRoutingModal }),
  setShowSettingsModal: (showSettingsModal) => set({ showSettingsModal }),
  setShowOnboardingWizard: (showOnboardingWizard) => set({ showOnboardingWizard }),

  showToast: (toastMessage) => {
    window.clearTimeout(toastTimer)
    set({ toastMessage })
    toastTimer = window.setTimeout(() => set({ toastMessage: null }), 3000)
  },

  refreshDevices: async () => {
    if (!bridge.isNativeHost) return
    const devices = await api.listDevices()
    set({ devices })
  },

  setDevices: (devices) => set({ devices }),

  updateSettings: async (partial, immediate = false) => {
    const next = { ...get().settings, ...partial }
    applyThemeToDom(next.theme)
    set({ settings: next })

    if (!bridge.isNativeHost) return

    pendingSettingsSnapshot = next
    if (immediate) {
      window.clearTimeout(settingsFlushTimer)
      settingsFlushTimer = undefined
      const snap = pendingSettingsSnapshot
      pendingSettingsSnapshot = null
      if (snap) await api.updateSettings(snap)
      return
    }

    if (settingsFlushTimer === undefined) {
      settingsFlushTimer = window.setTimeout(() => {
        settingsFlushTimer = undefined
        const snap = pendingSettingsSnapshot
        pendingSettingsSnapshot = null
        if (snap) void api.updateSettings(snap)
      }, 45)
    }
  },

  importClipsDialog: async () => {
    const f = get().selectedFilter
    const catId = f !== 'all' && f !== 'favorites' ? f : 'default'
    const added = await api.importClipsDialog(catId)
    if (added.length > 0) {
      set((s) => ({ clips: [...s.clips, ...added] }))
      get().showToast(tFor(get().settings.language).imported(added.length))
    }
  },

  generateDemoClips: async () => {
    const added = await api.generateDemoClips()
    if (added.length > 0) {
      set((s) => ({ clips: [...s.clips, ...added] }))
      get().showToast(tFor(get().settings.language).demosAdded(added.length))
    } else {
      get().showToast(tFor(get().settings.language).demosExist)
    }
  },

  updateClip: async (clip) => {
    set((s) => ({
      clips: s.clips.map((c) => (c.id === clip.id ? clip : c)),
    }))
    if (bridge.isNativeHost) {
      const saved = await api.updateClip(clip)
      set((s) => ({
        clips: s.clips.map((c) => (c.id === saved.id ? saved : c)),
      }))
    }
  },

  deleteClip: async (clipId) => {
    await api.deleteClip(clipId)
    set((s) => ({
      clips: s.clips.filter((c) => c.id !== clipId),
      editingClipId: s.editingClipId === clipId ? null : s.editingClipId,
    }))
  },

  duplicateClip: async (clipId) => {
    const copy = await api.duplicateClip(clipId)
    set((s) => ({ clips: [...s.clips, copy] }))
  },

  normalizeClip: async (clipId) => {
    const updated = await api.normalizeClip(clipId)
    set((s) => ({
      clips: s.clips.map((c) => (c.id === updated.id ? updated : c)),
    }))
    get().showToast(tFor(get().settings.language).normalized(`${updated.gainDb >= 0 ? '+' : ''}${updated.gainDb.toFixed(1)}`))
  },

  createCategory: async (name, color) => {
    const cat = await api.createCategory(name, color)
    set((s) => ({ categories: [...s.categories, cat] }))
  },

  deleteCategory: async (categoryId) => {
    await api.deleteCategory(categoryId)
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
      get().showToast((e as Error).message)
    }
  },

  releaseHoldClip: async (clipId) => {
    await api.releaseHoldClip(clipId)
  },

  stopClip: async (id) => {
    await api.stopClip(id)
  },

  stopAll: async () => {
    await api.stopAll()
  },
}))
