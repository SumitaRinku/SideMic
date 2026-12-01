import { useState } from 'react'
import { Compass, Download, FolderUp, HardDrive, Settings, Shield, X } from 'lucide-react'
import { api } from '../api/bridge'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import type { TransitionMode } from '../types/voxdeck'
import { HotkeyInput } from './HotkeyInput'

export function SettingsModal() {
  const show = useVoxDeckStore((s) => s.showSettingsModal)
  const setShow = useVoxDeckStore((s) => s.setShowSettingsModal)
  const setShowOnboardingWizard = useVoxDeckStore((s) => s.setShowOnboardingWizard)
  const settings = useVoxDeckStore((s) => s.settings)
  const ffmpegAvailable = useVoxDeckStore((s) => s.ffmpegAvailable)
  const dataDirectory = useVoxDeckStore((s) => s.dataDirectory)
  const updateSettings = useVoxDeckStore((s) => s.updateSettings)
  const showToast = useVoxDeckStore((s) => s.showToast)

  const [includeAudioInBackup, setIncludeAudioInBackup] = useState(true)

  if (!show) return null

  const handleExport = async () => {
    const res = await api.exportBackupDialog(includeAudioInBackup)
    if (res.exported) {
      showToast('备份已成功导出')
    }
  }

  const handleImport = async () => {
    const res = await api.importBackupDialog()
    if (res.imported) {
      showToast('备份已导入并恢复配置')
    }
  }

  return (
    <div className="fixed inset-0 z-50 bg-black/65 backdrop-blur-sm flex items-center justify-center p-4">
      <div className="w-full max-w-xl max-h-[86vh] rounded-2xl bg-surface border border-strong shadow-2xl flex flex-col overflow-hidden">
        <div className="px-6 py-4 border-b border-subtle flex items-center justify-between">
          <div className="flex items-center gap-2.5">
            <div className="w-8 h-8 rounded-xl bg-orange-500/15 border border-orange-500/30 flex items-center justify-center">
              <Settings className="w-4 h-4 text-orange-400" />
            </div>
            <div>
              <h2 className="text-sm font-bold text-primary">全局设置与备份</h2>
              <p className="text-[11px] text-muted">热键、音频处理、托盘启动与一键迁移</p>
            </div>
          </div>
          <button
            type="button"
            onClick={() => setShow(false)}
            className="p-1.5 rounded-lg text-secondary hover-surface hover:text-primary cursor-pointer"
          >
            <X className="w-4 h-4" />
          </button>
        </div>

        <div className="flex-1 overflow-y-auto p-6 space-y-6">
          <section className="space-y-3">
            <h3 className="text-xs font-semibold text-primary">全局控制热键 (游戏中不吞键)</h3>
            <div className="space-y-2.5">
              <div>
                <label className="text-[11px] text-secondary block mb-1">紧急停止所有音效</label>
                <HotkeyInput
                  value={settings.stopAllHotkey}
                  onChange={(stopAllHotkey) => void updateSettings({ stopAllHotkey }, true)}
                />
              </div>
              <div>
                <label className="text-[11px] text-secondary block mb-1">切换真实麦克风静音</label>
                <HotkeyInput
                  value={settings.toggleMicMuteHotkey}
                  onChange={(toggleMicMuteHotkey) => void updateSettings({ toggleMicMuteHotkey }, true)}
                />
              </div>
              <div>
                <label className="text-[11px] text-secondary block mb-1">切换音效板静音</label>
                <HotkeyInput
                  value={settings.toggleSoundboardMuteHotkey}
                  onChange={(toggleSoundboardMuteHotkey) =>
                    void updateSettings({ toggleSoundboardMuteHotkey }, true)
                  }
                />
              </div>
            </div>
          </section>

          <section className="p-4 rounded-xl bg-elevated border border-subtle space-y-4">
            <h3 className="text-xs font-semibold text-primary">混音与音频处理参数</h3>

            <div>
              <div className="flex justify-between text-[11px] mb-1">
                <span className="text-secondary">物理麦克风噪声门阈值</span>
                <span className="font-mono text-primary">{settings.noiseGateThresholdDb} dBFS</span>
              </div>
              <input
                type="range"
                min={-70}
                max={-20}
                step={1}
                value={settings.noiseGateThresholdDb}
                onChange={(e) => void updateSettings({ noiseGateThresholdDb: Number(e.target.value) })}
                className="w-full studio-slider"
              />
            </div>

            <div className="space-y-2">
              <label className="flex items-center justify-between text-xs text-primary cursor-pointer">
                <span>说话时自动压低音效音量 (Auto-Ducking)</span>
                <input
                  type="checkbox"
                  checked={settings.duckingEnabled}
                  onChange={(e) => void updateSettings({ duckingEnabled: e.target.checked }, true)}
                  className="accent-orange-500"
                />
              </label>

              {settings.duckingEnabled && (
                <div>
                  <div className="flex justify-between text-[11px] mb-1">
                    <span className="text-secondary">闪避衰减幅度</span>
                    <span className="font-mono text-primary">{settings.duckingAmountDb} dB</span>
                  </div>
                  <input
                    type="range"
                    min={-24}
                    max={-3}
                    step={1}
                    value={settings.duckingAmountDb}
                    onChange={(e) => void updateSettings({ duckingAmountDb: Number(e.target.value) })}
                    className="w-full studio-slider"
                  />
                </div>
              )}
            </div>

            <div>
              <div className="flex justify-between text-[11px] mb-1">
                <span className="text-secondary">一键响度标准化目标 (RMS)</span>
                <span className="font-mono text-primary">{settings.normalizeTargetDb} dBFS</span>
              </div>
              <input
                type="range"
                min={-24}
                max={-8}
                step={1}
                value={settings.normalizeTargetDb}
                onChange={(e) => void updateSettings({ normalizeTargetDb: Number(e.target.value) })}
                className="w-full studio-slider"
              />
            </div>

            <div className="pt-2 border-t border-subtle space-y-2.5">
              <div className="text-xs font-medium text-primary">切歌 / 播放音频过渡效果</div>
              <div className="grid grid-cols-4 gap-1.5 p-1 rounded-xl bg-app border border-subtle">
                {(
                  [
                    ['None', '关闭'],
                    ['FadeIn', '渐入'],
                    ['FadeOut', '渐出'],
                    ['FadeInOut', '渐入渐出'],
                  ] as [TransitionMode, string][]
                ).map(([mode, label]) => (
                  <button
                    key={mode}
                    type="button"
                    onClick={() => void updateSettings({ transitionMode: mode }, true)}
                    className={`py-1.5 rounded-lg text-xs font-medium transition-colors cursor-pointer ${
                      settings.transitionMode === mode
                        ? 'bg-orange-500 text-white'
                        : 'text-secondary hover:text-primary'
                    }`}
                  >
                    {label}
                  </button>
                ))}
              </div>

              {settings.transitionMode !== 'None' && (
                <div>
                  <div className="flex justify-between text-[11px] mb-1">
                    <span className="text-secondary">过渡时长</span>
                    <span className="font-mono text-orange-400">
                      {settings.transitionDurationSec.toFixed(1)} 秒
                    </span>
                  </div>
                  <input
                    type="range"
                    min={0.2}
                    max={5.0}
                    step={0.1}
                    value={settings.transitionDurationSec}
                    onChange={(e) => void updateSettings({ transitionDurationSec: Number(e.target.value) })}
                    className="w-full studio-slider"
                  />
                </div>
              )}
            </div>
          </section>

          <section className="p-4 rounded-xl bg-elevated border border-subtle space-y-3">
            <h3 className="text-xs font-semibold text-primary">常规行为</h3>

            <label className="flex items-center justify-between text-xs text-primary cursor-pointer">
              <span>关闭主窗口时最小化到系统托盘</span>
              <input
                type="checkbox"
                checked={settings.minimizeToTray}
                onChange={(e) => void updateSettings({ minimizeToTray: e.target.checked }, true)}
                className="accent-orange-500"
              />
            </label>

            <label className="flex items-center justify-between text-xs text-primary cursor-pointer">
              <span>开机自动启动并最小化驻留托盘</span>
              <input
                type="checkbox"
                checked={settings.launchOnStartup}
                onChange={(e) => void updateSettings({ launchOnStartup: e.target.checked }, true)}
                className="accent-orange-500"
              />
            </label>

            <label className="flex items-center justify-between text-xs text-primary cursor-pointer">
              <span>导入音频时自动复制一份到 VoxDeck 素材目录</span>
              <input
                type="checkbox"
                checked={settings.copyFilesToLibrary}
                onChange={(e) => void updateSettings({ copyFilesToLibrary: e.target.checked }, true)}
                className="accent-orange-500"
              />
            </label>

            <div className="pt-2 border-t border-subtle flex items-center justify-between">
              <span className="text-xs text-secondary">需要重新引导初始化设备？</span>
              <button
                type="button"
                onClick={() => {
                  setShow(false)
                  setShowOnboardingWizard(true)
                }}
                className="px-2.5 py-1 rounded-lg bg-surface border border-strong hover-surface text-xs text-orange-400 flex items-center gap-1.5 cursor-pointer"
              >
                <Compass className="w-3.5 h-3.5" />
                <span>重新打开初次配置向导</span>
              </button>
            </div>

            <div className="pt-2 border-t border-subtle flex items-center justify-between text-[11px] text-secondary">
              <span className="flex items-center gap-1.5">
                <Shield className="w-3.5 h-3.5 text-sky-400" />
                <span>扩展视频/OPUS 解码器 (FFmpeg)</span>
              </span>
              <span className={ffmpegAvailable ? 'text-sky-400 font-medium' : 'text-muted'}>
                {ffmpegAvailable ? '已检测到本机 FFmpeg' : '未安装 (WAV/MP3/OGG/FLAC/M4A 仍原生免依赖支持)'}
              </span>
            </div>

            {dataDirectory && (
              <div className="flex items-center justify-between text-[11px] text-muted">
                <span className="flex items-center gap-1.5">
                  <HardDrive className="w-3.5 h-3.5" />
                  <span>数据目录</span>
                </span>
                <span className="font-mono truncate max-w-[300px]">{dataDirectory}</span>
              </div>
            )}
          </section>

          <section className="p-4 rounded-xl bg-elevated border border-subtle space-y-3">
            <h3 className="text-xs font-semibold text-primary">配置与音效库迁移备份</h3>
            <label className="flex items-center gap-2 text-xs text-secondary cursor-pointer">
              <input
                type="checkbox"
                checked={includeAudioInBackup}
                onChange={(e) => setIncludeAudioInBackup(e.target.checked)}
                className="accent-orange-500"
              />
              <span>导出备份压缩包时同时打包本地音频文件</span>
            </label>

            <div className="flex items-center gap-2.5">
              <button
                type="button"
                onClick={() => void handleExport()}
                className="px-3.5 py-2 rounded-xl bg-orange-500 hover:bg-orange-400 text-white text-xs font-semibold flex items-center gap-1.5 cursor-pointer"
              >
                <Download className="w-3.5 h-3.5" />
                <span>导出完整备份 (.zip)</span>
              </button>
              <button
                type="button"
                onClick={() => void handleImport()}
                className="px-3.5 py-2 rounded-xl bg-surface border border-strong hover-surface text-xs font-medium text-primary flex items-center gap-1.5 cursor-pointer"
              >
                <FolderUp className="w-3.5 h-3.5 text-sky-400" />
                <span>导入恢复备份 (.zip)</span>
              </button>
            </div>
          </section>
        </div>
      </div>
    </div>
  )
}
