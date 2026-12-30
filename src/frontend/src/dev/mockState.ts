import type { AppAudioProgram, Category, SoundClip } from '../types/sidemic'

// Browser-only preview data (vite dev without the WebView2 host). Never used in the native app.

function peaks(seed: number): number[] {
  const out: number[] = []
  let x = seed
  for (let i = 0; i < 240; i++) {
    x = (x * 9301 + 49297) % 233280
    const env = Math.sin((i / 240) * Math.PI) ** 0.6
    out.push(Math.min(1, env * (0.35 + (x / 233280) * 0.65)))
  }
  return out
}

export const mockCategories: Category[] = [
  { id: 'default', name: '默认', color: '#8E9AAF', order: 0 },
  { id: 'memes', name: '梗 / 整活', color: '#8E9AAF', icon: 'laugh', order: 1 },
  { id: 'music', name: '背景音乐', color: '#8E9AAF', icon: 'music', order: 2 },
  // Deliberately empty so the empty-category state is reachable in dev.
  { id: 'empty', name: '游戏语音', color: '#8E9AAF', icon: 'gamepad', order: 3 },
]

// Sounds use the default color (empty); one has its own, to show both cases.
const names: Array<[string, string, string, number, SoundClip['playMode'], string]> = [
  ['空气炮', 'default', '', 1.4, 'Overlap', 'F1'],
  ['掌声雷动', 'default', '', 4.2, 'Restart', 'F2'],
  ['欢呼', 'memes', '', 2.8, 'Overlap', 'Ctrl+1'],
  ['悬疑 BGM', 'music', '', 92, 'Exclusive', 'Ctrl+2'],
  ['失败号角', 'memes', '', 3.1, 'Restart', ''],
  ['Rimshot', 'memes', '#D45DB0', 1.1, 'Overlap', 'MouseX1'],
  ['Lo-fi Loop', 'music', '', 48, 'Hold', ''],
  ['计时器提示', 'default', '', 0.6, 'Overlap', 'Ctrl+Shift+T'],
]

export const mockClips: SoundClip[] = names.map(([name, categoryId, color, dur, playMode, hotkey], i) => ({
  id: `mock_${i}`,
  name,
  filePath: '',
  categoryId,
  color,
  icon: '',
  gainDb: 0,
  trimStartSec: 0,
  trimEndSec: dur,
  fadeInSec: 0,
  fadeOutSec: 0,
  speed: 1,
  pitchSemitones: 0,
  playMode,
  loop: i === 6,
  hotkey,
  favorite: i % 3 === 0,
  durationSec: dur,
  peakDb: -1,
  rmsDb: -14,
  waveformPeaks: peaks(i + 7),
  createdAtUtc: new Date(Date.now() - i * 3600_000).toISOString(),
  playCount: 20 - i * 2,
}))

export const mockPrograms: AppAudioProgram[] = [
  { exe: 'chrome.exe', name: 'Google Chrome', running: true, playing: true, capturing: true },
  { exe: 'cloudmusic.exe', name: '网易云音乐', running: true, playing: false, capturing: false },
  { exe: 'Game-Win64-Shipping.exe', name: 'Game-Win64-Shipping', running: true, playing: false, capturing: false },
  { exe: 'vlc.exe', name: 'VLC media player', running: false, playing: false, capturing: false },
]
