export type PlayMode = 'Overlap' | 'Restart' | 'Exclusive' | 'Hold'
export type TransitionMode = 'None' | 'FadeIn' | 'FadeOut' | 'FadeInOut'
export type MusicProcessingPreset = 'Off' | 'VoiceChat' | 'Warm' | 'Clarity' | 'Custom'
export type CloseBehavior = 'Ask' | 'MinimizeToTray' | 'Exit'
export type MicInputMode = 'Open' | 'PushToTalk'
export type AudioFlow = 'Render' | 'Capture'
export type ThemeMode = 'dark' | 'light'
export type LanguageCode = 'zh-CN' | 'en-US'
export type ViewMode = 'grid' | 'list'
export type PadDensity = 'compact' | 'comfortable' | 'spacious'
export type SortMode = 'manual' | 'recent' | 'name' | 'plays' | 'duration'

export interface SoundClip {
  id: string
  name: string
  filePath: string
  categoryId: string
  color: string
  icon: string
  gainDb: number
  trimStartSec: number
  trimEndSec: number
  fadeInSec: number
  fadeOutSec: number
  speed: number
  pitchSemitones: number
  playMode: PlayMode
  loop: boolean
  hotkey: string
  favorite: boolean
  durationSec: number
  peakDb: number
  rmsDb: number
  waveformPeaks: number[]
  createdAtUtc: string
  playCount: number
  sortOrder?: number
}

export interface Category {
  id: string
  name: string
  color: string
  /** Name of the category's icon (see lib/categoryIcons); empty means the built-in choice. */
  icon?: string
  order: number
  /** Optional hotkey that jumps to this category. */
  hotkey?: string
}

export interface AppSettings {
  targetVirtualMicId: string | null
  targetVirtualRenderId: string | null
  manualRenderMode: boolean
  physicalMicId: string | null
  micPassthroughEnabled: boolean
  micGainDb: number
  micMuted: boolean
  micInputMode: MicInputMode
  micPushToTalkHotkey: string
  micPushToTalkReleaseMs: number
  micPushToTalkCueEnabled: boolean
  noiseGateEnabled: boolean
  noiseGateThresholdDb: number
  virtualOutputVolume: number
  soundboardMuted: boolean
  monitorDeviceId: string | null
  monitorEnabled: boolean
  monitorVolume: number
  monitorFollowsSendVolume: boolean
  micMonitorEnabled: boolean
  duckingEnabled: boolean
  duckingAmountDb: number
  duckingThresholdDb: number
  normalizeTargetDb: number
  autoNormalizeOnImport: boolean
  musicPreset: MusicProcessingPreset
  musicHighPassHz: number
  musicHighCutEnabled: boolean
  musicBassDb: number
  musicMidDb: number
  musicTrebleDb: number
  musicCompressorEnabled: boolean
  musicCompressorStrength: number
  musicLimiterEnabled: boolean
  musicLimiterCeilingDb: number
  stopAllHotkey: string
  toggleMicMuteHotkey: string
  toggleSoundboardMuteHotkey: string
  playRandomHotkey: string
  randomizeSharedHotkeys: boolean
  hotkeyOverlayEnabled: boolean
  hotkeyCueEnabled: boolean
  theme: ThemeMode
  language: LanguageCode
  /** Text size relative to normal (1); only text grows, not the layout. */
  textScale: number
  minimizeToTray: boolean
  closeBehavior: CloseBehavior
  showPadWaveforms: boolean
  launchOnStartup: boolean
  copyFilesToLibrary: boolean
  viewMode: ViewMode
  padDensity: PadDensity
  onboardingCompleted: boolean
  transitionMode: TransitionMode
  transitionDurationSec: number
  browserMixEnabled: boolean
  browserVolume: number
  browserLastUrl: string
  appAudioEnabled: boolean
  appAudioMode: AppAudioMode
  /** Exe names such as "chrome.exe". */
  appAudioApps: string[]
  appAudioVolume: number
  nextCategoryHotkey: string
  previousCategoryHotkey: string
  scopeHotkeysToCategory: boolean
  /** Current page; changed through categories.setActive, never by settings.update. */
  hotkeyCategoryId: string
  playlistShuffle: boolean
  playlistRepeat: boolean
  remoteEnabled: boolean
  remotePort: number
  remoteToken: string
  remoteDevices: RemoteDevice[]
  remoteBlockNewDevices: boolean
  ttsVoiceId: string
  ttsRate: number
  ttsPitch: number
  ttsVolume: number
  ttsHotkey: string
  ttsBarOpen: boolean
  ttsRecent: string[]
  ttsRoles: TtsRole[]
  ttsActiveRoleId: string
  ttsNeuralKeepAliveMin: number
  ttsGsvUrl: string
  ttsGsvFolder: string
  ttsDownloadMirror: string
}

export interface PlaylistState {
  active: boolean
  categoryId?: string | null
  shuffle: boolean
  repeat: boolean
  index: number
  count: number
  currentClipId?: string | null
  currentName?: string | null
  nextName?: string | null
}

export interface RemoteDevice {
  id: string
  name: string
  blocked: boolean
  lastSeenUtc?: string | null
  lastIp: string
}

export interface RemoteDeviceView {
  id: string
  name: string
  blocked: boolean
  online: boolean
  lastIp: string
  lastSeenUtc?: string | null
}

export interface RemotePending {
  id: string
  name: string
  ip: string
}

export interface RemoteDevicesState {
  devices: RemoteDeviceView[]
  pending: RemotePending[]
  blockNew: boolean
  online: number
}

export interface RemoteInfo {
  enabled: boolean
  running: boolean
  port: number
  urls: string[]
  error?: string | null
}

export interface PackImportResult {
  imported: boolean
  category?: Category
  count?: number
  skipped?: number
  error?: string
}

export interface AudioDeviceInfo {
  id: string
  friendlyName: string
  deviceInterfaceName: string
  dataFlow: AudioFlow
  isDefault: boolean
  isVirtual: boolean
  virtualFamily: string
  volumeScalar: number
  isMuted: boolean
  sampleRate: number
  channels: number
  hasAudioEnhancements?: boolean
}

export interface VirtualMicPair {
  captureDevice: AudioDeviceInfo
  renderDevice: AudioDeviceInfo | null
  family: string
  isHealthy: boolean
  renderMuted: boolean
  renderLowVolume: boolean
  captureMuted: boolean
  captureLowVolume: boolean
  hasEnhancementsWarning?: boolean
}

export interface DeviceInventory {
  renderDevices: AudioDeviceInfo[]
  captureDevices: AudioDeviceInfo[]
  virtualPairs: VirtualMicPair[]
}

export interface AudioEngineStatus {
  virtualOutActive: boolean
  virtualOutError?: string | null
  monitorActive: boolean
  monitorError?: string | null
  micActive: boolean
  micError?: string | null
  appAudioActive?: boolean
  appAudioError?: string | null
}

export interface ActiveVoiceState {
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
  isLocalPreviewOnly: boolean
  isFadingOut?: boolean
}

export interface MeterSnapshot {
  soundboardPeak: number
  soundboardRms: number
  micPeak: number
  micRms: number
  virtualOutPeak: number
  virtualOutRms: number
  monitorPeak: number
  monitorRms: number
  browserPeak: number
  browserRms: number
  appAudioPeak: number
  appAudioRms: number
  micGateOpen: boolean
  duckingActive: boolean
}

/** Apps: only the chosen programs. System: everything the PC plays except SideMic. */
export type AppAudioMode = 'Apps' | 'System'

export interface AppAudioProgram {
  exe: string
  name: string
  icon?: string | null
  running: boolean
  playing: boolean
  capturing: boolean
}

export interface BrowserState {
  isOpen: boolean
  isCapturing: boolean
  captureSupported: boolean
  currentUrl: string
  title: string
  captureError?: string | null
  canGoBack?: boolean
  canGoForward?: boolean
  isLoading?: boolean
  isMuted?: boolean
  isFullscreen?: boolean
}

/** The box (CSS px, relative to the page) the browser view reserves for the native web view. */
export interface BrowserViewport {
  x: number
  y: number
  width: number
  height: number
  visible: boolean
}

export type AppView = 'soundboard' | 'browser'

export type UpdateStatus = 'notInstalled' | 'idle' | 'checking' | 'upToDate' | 'downloading' | 'ready' | 'error'

export interface UpdateState {
  status: UpdateStatus
  currentVersion: string
  newVersion?: string | null
  progress: number
  error?: string | null
  /** While downloading: bytes received, size of the download (0 if unknown) and current speed. */
  downloadedBytes?: number
  totalBytes?: number
  bytesPerSecond?: number
  /** All bytes are in; the package is being verified or assembled. */
  finishing?: boolean
}

export interface DriverInstallProgress {
  stage: string
  percent: number
  message: string
  completed: boolean
  success: boolean
  defaultPlaybackHijacked?: boolean
}

export interface FfmpegInstallProgress {
  stage: string
  percent: number
  receivedBytes: number
  totalBytes: number
  message: string
  completed: boolean
  success: boolean
  available: boolean
}

export interface LoopbackTestResult {
  passed: boolean
  peakDb: number
  rmsDb: number
  message: string
}

export interface LibraryInfo {
  directory: string
  defaultDirectory: string
  isDefault: boolean
  locationError?: string | null
  clipCount: number
  missingCount: number
  externalCount: number
  libraryBytes: number
  unusedCount: number
  unusedBytes: number
  missingClipIds?: string[]
}

export interface InitialAppState {
  settings: AppSettings
  categories: Category[]
  clips: SoundClip[]
  devices: DeviceInventory
  audioStatus?: AudioEngineStatus
  activeVoices: ActiveVoiceState[]
  ffmpegAvailable: boolean
  dataDirectory: string
  libraryDirectory?: string
  /** The chosen library folder when it could not be reached at startup. */
  libraryLocationError?: string | null
  /** Sounds whose audio file is gone, counted at startup. */
  missingClipCount?: number
  missingClipIds?: string[]
  appVersion: string
  isElevated?: boolean
  browser?: BrowserState
  update?: UpdateState
  playlist?: PlaylistState
  remote?: RemoteInfo
}

export interface TtsVoice {
  id: string
  name: string
  /** Culture name such as zh-CN; empty when the voice doesn't say. */
  language: string
  gender: string
  /** windows, or the neural model: kokoro, aishell3, custom */
  engine: string
  /** Imported models: the model's name. */
  model?: string
}

export interface CustomModelInfo {
  id: string
  name: string
  kind: 'vits' | 'kokoro' | 'gpt-sovits' | string
  speakers: number
  sizeBytes: number
  refText?: string | null
  refLang?: string | null
}

export interface GsvStatus {
  reachable: boolean
  starting: boolean
  launched: boolean
  canLaunch: boolean
  error?: string | null
}

export interface GsvImportRequest {
  name: string
  gptPath: string
  sovitsPath: string
  refAudioPath: string
  refText: string
  refLang: string
}

export interface GsvGuess {
  gptPath?: string | null
  sovitsPath?: string | null
  refAudioPath?: string | null
  refText?: string | null
  name?: string | null
}

export interface CustomImportState {
  busy: boolean
  stage: '' | 'runtime' | 'copying' | 'checking' | 'starting'
  error?: string | null
  imported?: string | null
  warning?: string | null
}

export interface CustomTtsState {
  models: CustomModelInfo[]
  import: CustomImportState
}

export interface TtsRole {
  id: string
  name: string
  voiceId: string
  rate: number
  pitch: number
  volume: number
}

export interface NeuralPackState {
  id: 'kokoro' | 'aishell3' | string
  installed: boolean
  downloadBytes: number
  busy: boolean
  stage: '' | 'downloading' | 'verifying' | 'extracting'
  receivedBytes: number
  totalBytes: number
  error?: string | null
}
