import { useState } from 'react'
import {
  Activity,
  AlertTriangle,
  Cable,
  Check,
  CheckCircle2,
  ChevronDown,
  ChevronRight,
  Compass,
  Copy,
  Download,
  ExternalLink,
  FolderArchive,
  RefreshCw,
  ShieldCheck,
  Volume2,
  Wrench,
  X,
} from 'lucide-react'
import { api } from '../api/bridge'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import type { LoopbackTestResult } from '../types/voxdeck'

export function RoutingSetupModal() {
  const show = useVoxDeckStore((s) => s.showRoutingModal)
  const setShow = useVoxDeckStore((s) => s.setShowRoutingModal)
  const setShowOnboardingWizard = useVoxDeckStore((s) => s.setShowOnboardingWizard)
  const settings = useVoxDeckStore((s) => s.settings)
  const devices = useVoxDeckStore((s) => s.devices)
  const driverProgress = useVoxDeckStore((s) => s.driverProgress)
  const updateSettings = useVoxDeckStore((s) => s.updateSettings)
  const refreshDevices = useVoxDeckStore((s) => s.refreshDevices)
  const setDevices = useVoxDeckStore((s) => s.setDevices)
  const showToast = useVoxDeckStore((s) => s.showToast)

  const [testing, setTesting] = useState(false)
  const [testResult, setTestResult] = useState<LoopbackTestResult | null>(null)
  const [showGuide, setShowGuide] = useState(false)
  const [copiedMic, setCopiedMic] = useState(false)
  const [showInstaller, setShowInstaller] = useState(false)

  if (!show) return null

  const activePair = devices.virtualPairs.find(
    (p) => p.captureDevice.id === settings.targetVirtualMicId
  )
  const hasAnyVirtual = devices.virtualPairs.some((p) => p.renderDevice !== null)

  const physicalMicOptions = devices.captureDevices.filter(
    (d) => d.id !== settings.targetVirtualMicId
  )
  const monitorOptions = devices.renderDevices.filter(
    (d) => d.id !== (settings.manualRenderMode ? settings.targetVirtualRenderId : activePair?.renderDevice?.id)
  )

  const handleRunLoopback = async () => {
    setTesting(true)
    setTestResult(null)
    try {
      const renderId = settings.manualRenderMode
        ? settings.targetVirtualRenderId
        : activePair?.renderDevice?.id ?? settings.targetVirtualRenderId
      const res = await api.verifyLoopback(renderId, settings.targetVirtualMicId)
      setTestResult(res)
    } catch (e) {
      setTestResult({
        passed: false,
        peakDb: -120,
        rmsDb: -120,
        message: (e as Error).message,
      })
    } finally {
      setTesting(false)
    }
  }

  const handleFixHealth = async () => {
    if (!activePair) return
    const res1 = await api.fixDeviceHealth(activePair.captureDevice.id)
    setDevices(res1.devices)
    if (activePair.renderDevice) {
      const res2 = await api.fixDeviceHealth(activePair.renderDevice.id)
      setDevices(res2.devices)
    }
    showToast('已尝试自动修复虚拟音频端点音量与静音状态')
  }

  const handleCopyMicName = () => {
    const name = activePair?.captureDevice.friendlyName
    if (!name) return
    void navigator.clipboard.writeText(name)
    setCopiedMic(true)
    window.setTimeout(() => setCopiedMic(false), 1800)
  }

  return (
    <div className="fixed inset-0 z-50 bg-black/65 backdrop-blur-sm flex items-center justify-center p-4">
      <div className="w-full max-w-2xl max-h-[88vh] rounded-2xl bg-surface border border-strong shadow-2xl flex flex-col overflow-hidden">
        <div className="px-6 py-4 border-b border-subtle flex items-center justify-between">
          <div className="flex items-center gap-2.5">
            <div className="w-8 h-8 rounded-xl bg-sky-500/15 border border-sky-500/30 flex items-center justify-center">
              <Cable className="w-4 h-4 text-sky-400" />
            </div>
            <div>
              <h2 className="text-sm font-bold text-primary">虚拟麦克风与音频路由诊断</h2>
              <p className="text-[11px] text-muted">
                配置虚拟声卡驱动、真实麦克风混音与耳机无回声监听
              </p>
            </div>
          </div>

          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={() => {
                setShow(false)
                setShowOnboardingWizard(true)
              }}
              className="px-2.5 py-1 rounded-lg bg-elevated border border-subtle hover-surface text-[11px] text-orange-400 flex items-center gap-1 cursor-pointer"
            >
              <Compass className="w-3.5 h-3.5" />
              <span>打开初次配置向导</span>
            </button>
            <button
              type="button"
              onClick={() => setShow(false)}
              className="p-1.5 rounded-lg text-secondary hover-surface hover:text-primary cursor-pointer"
            >
              <X className="w-4 h-4" />
            </button>
          </div>
        </div>

        <div className="flex-1 overflow-y-auto p-6 space-y-6">
          <section className="space-y-2.5">
            <div className="flex items-center justify-between">
              <h3 className="text-xs font-semibold text-primary">1. 目标虚拟麦克风 (语音软件中选择的输入设备)</h3>
              <button
                type="button"
                onClick={() => void refreshDevices().then(() => showToast('已刷新设备列表'))}
                className="text-[11px] text-orange-400 hover:text-orange-300 flex items-center gap-1 cursor-pointer"
              >
                <RefreshCw className="w-3 h-3" />
                <span>刷新设备</span>
              </button>
            </div>

            {devices.virtualPairs.length > 0 ? (
              <div className="grid grid-cols-1 sm:grid-cols-2 gap-2.5">
                {devices.virtualPairs.map((pair) => {
                  const selected = pair.captureDevice.id === settings.targetVirtualMicId
                  return (
                    <button
                      key={pair.captureDevice.id}
                      type="button"
                      onClick={() =>
                        void updateSettings(
                          {
                            targetVirtualMicId: pair.captureDevice.id,
                            targetVirtualRenderId: pair.renderDevice?.id ?? null,
                            manualRenderMode: false,
                          },
                          true
                        )
                      }
                      className={`p-3 rounded-xl border text-left transition-all cursor-pointer ${
                        selected
                          ? 'bg-orange-500/10 border-orange-500 ring-1 ring-orange-500/35'
                          : 'bg-elevated border-subtle hover:border-strong'
                      }`}
                    >
                      <div className="flex items-center justify-between gap-2">
                        <span className="text-[11px] font-semibold text-orange-400">
                          {pair.family || 'Virtual Mic'}
                        </span>
                        {pair.isHealthy ? (
                          <span className="text-[10px] px-1.5 py-0.5 rounded bg-sky-500/15 text-sky-400">
                            状态正常
                          </span>
                        ) : (
                          <span className="text-[10px] px-1.5 py-0.5 rounded bg-amber-500/15 text-amber-400">
                            需检查
                          </span>
                        )}
                      </div>
                      <div className="text-xs font-semibold text-primary mt-1 truncate">
                        {pair.captureDevice.friendlyName}
                      </div>
                      <div className="text-[11px] text-muted mt-0.5 truncate">
                        渲染通道: {pair.renderDevice?.friendlyName ?? '未自动配对'}
                      </div>
                    </button>
                  )
                })}
              </div>
            ) : (
              <div className="p-4 rounded-xl border border-amber-500/35 bg-amber-500/10 text-xs text-amber-200">
                当前系统未检测到可用的虚拟麦克风驱动。请使用下方的一键安装向导安装 VB-Audio Virtual Cable。
              </div>
            )}

            <div className="pt-1 flex items-center justify-between text-[11px] text-secondary">
              <label className="flex items-center gap-2 cursor-pointer">
                <input
                  type="checkbox"
                  checked={settings.manualRenderMode}
                  onChange={(e) => void updateSettings({ manualRenderMode: e.target.checked }, true)}
                  className="accent-orange-500"
                />
                <span>手动指定虚拟输出渲染设备 (高级)</span>
              </label>
            </div>

            {settings.manualRenderMode && (
              <select
                value={settings.targetVirtualRenderId ?? ''}
                onChange={(e) => void updateSettings({ targetVirtualRenderId: e.target.value || null }, true)}
                className="w-full px-3 py-2 rounded-xl bg-elevated border border-subtle text-xs text-primary outline-none"
              >
                <option value="" className="bg-slate-900">请选择输出设备...</option>
                {devices.renderDevices.map((d) => (
                  <option key={d.id} value={d.id} className="bg-slate-900">
                    {d.friendlyName} ({d.channels} ch)
                  </option>
                ))}
              </select>
            )}
          </section>

          <section className="p-4 rounded-xl bg-elevated border border-subtle space-y-3">
            <div className="flex items-center justify-between">
              <div className="flex items-center gap-2">
                <ShieldCheck className="w-4 h-4 text-sky-400" />
                <span className="text-xs font-semibold text-primary">
                  2. 虚拟驱动一键安装 (VB-Audio Virtual Cable)
                </span>
              </div>
              {hasAnyVirtual && (
                <button
                  type="button"
                  onClick={() => setShowInstaller((v) => !v)}
                  className="text-[11px] text-secondary hover:text-primary cursor-pointer"
                >
                  {showInstaller ? '收起' : '展开安装工具'}
                </button>
              )}
            </div>

            {(!hasAnyVirtual || showInstaller) && (
              <div className="space-y-3">
                <p className="text-[11px] text-secondary leading-relaxed">
                  面向未预装虚拟声卡的电脑：点击后将从 VB-Audio 官网下载最新驱动、校验官方 Authenticode 数字签名并静默安装，完成后自动热插拔绑定。
                </p>

                <div className="flex flex-wrap items-center gap-2">
                  <button
                    type="button"
                    onClick={() => void api.installDriverOnline()}
                    className="px-3.5 py-2 rounded-xl bg-orange-500 hover:bg-orange-400 text-white text-xs font-semibold flex items-center gap-1.5 cursor-pointer"
                  >
                    <Download className="w-3.5 h-3.5" />
                    <span>一键在线安装 VB-Cable</span>
                  </button>

                  <button
                    type="button"
                    onClick={() => void api.installDriverFromZip()}
                    className="px-3 py-2 rounded-xl bg-surface border border-strong hover-surface text-xs font-medium text-primary flex items-center gap-1.5 cursor-pointer"
                  >
                    <FolderArchive className="w-3.5 h-3.5 text-amber-400" />
                    <span>从本地 ZIP 安装</span>
                  </button>

                  <button
                    type="button"
                    onClick={() => void api.openDriverOfficialPage()}
                    className="px-3 py-2 rounded-xl bg-surface border border-subtle hover-surface text-xs text-secondary flex items-center gap-1.5 cursor-pointer"
                  >
                    <ExternalLink className="w-3.5 h-3.5" />
                    <span>官网页面</span>
                  </button>
                </div>

                {driverProgress && (
                  <div className="p-3 rounded-lg bg-app border border-subtle space-y-1.5">
                    <div className="flex items-center justify-between text-[11px]">
                      <span className={driverProgress.completed && !driverProgress.success ? 'text-rose-400' : 'text-primary'}>
                        {driverProgress.message}
                      </span>
                      <span className="font-mono text-muted">{driverProgress.percent}%</span>
                    </div>
                    <div className="h-1.5 rounded-full bg-elevated overflow-hidden">
                      <div
                        className={`h-full transition-all ${
                          driverProgress.completed && !driverProgress.success
                            ? 'bg-rose-500'
                            : driverProgress.success
                              ? 'bg-sky-400'
                              : 'bg-orange-500'
                        }`}
                        style={{ width: `${driverProgress.percent}%` }}
                      />
                    </div>
                  </div>
                )}
              </div>
            )}
          </section>

          <section className="grid grid-cols-1 sm:grid-cols-2 gap-4">
            <div className="space-y-1.5">
              <label className="text-xs font-semibold text-primary block">
                3. 真实物理麦克风 (与音效混音)
              </label>
              <select
                value={settings.physicalMicId ?? ''}
                onChange={(e) => void updateSettings({ physicalMicId: e.target.value || null }, true)}
                className="w-full px-3 py-2 rounded-xl bg-elevated border border-subtle text-xs text-primary outline-none"
              >
                <option value="" className="bg-slate-900">不使用物理麦克风</option>
                {physicalMicOptions.map((d) => (
                  <option key={d.id} value={d.id} className="bg-slate-900">
                    {d.friendlyName} {d.isDefault ? '(系统默认)' : ''}
                  </option>
                ))}
              </select>
            </div>

            <div className="space-y-1.5">
              <label className="text-xs font-semibold text-primary block">
                4. 本地监听耳机 (仅自己听到音效)
              </label>
              <select
                value={settings.monitorDeviceId ?? ''}
                onChange={(e) => void updateSettings({ monitorDeviceId: e.target.value || null }, true)}
                className="w-full px-3 py-2 rounded-xl bg-elevated border border-subtle text-xs text-primary outline-none"
              >
                <option value="" className="bg-slate-900">跟随系统默认输出</option>
                {monitorOptions.map((d) => (
                  <option key={d.id} value={d.id} className="bg-slate-900">
                    {d.friendlyName} {d.isDefault ? '(系统默认)' : ''}
                  </option>
                ))}
              </select>
            </div>
          </section>

          <section className="p-4 rounded-xl bg-elevated border border-subtle space-y-3">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <div className="flex items-center gap-2">
                <Activity className="w-4 h-4 text-sky-400" />
                <span className="text-xs font-semibold text-primary">5. 端点健康检查与一键通路验证</span>
              </div>

              <div className="flex items-center gap-2">
                <button
                  type="button"
                  onClick={() => void api.openSoundSettings()}
                  className="px-2.5 py-1.5 rounded-lg bg-surface border border-subtle hover-surface text-[11px] text-secondary flex items-center gap-1 cursor-pointer"
                >
                  <Volume2 className="w-3 h-3" />
                  <span>Windows 声音面板</span>
                </button>

                {activePair && !activePair.isHealthy && (
                  <button
                    type="button"
                    onClick={() => void handleFixHealth()}
                    className="px-2.5 py-1.5 rounded-lg bg-amber-500/20 border border-amber-500/40 text-amber-300 text-[11px] font-semibold flex items-center gap-1 cursor-pointer"
                  >
                    <Wrench className="w-3 h-3" />
                    <span>一键自动修复音量/静音</span>
                  </button>
                )}
              </div>
            </div>

            {activePair && (
              <div className="grid grid-cols-2 gap-2 text-[11px]">
                <div className="px-3 py-2 rounded-lg bg-app border border-subtle flex items-center justify-between">
                  <span className="text-secondary truncate">渲染端音量</span>
                  <span className={activePair.renderMuted || activePair.renderLowVolume ? 'text-amber-400 font-semibold' : 'text-sky-400 font-mono'}>
                    {activePair.renderDevice
                      ? activePair.renderMuted
                        ? '已静音'
                        : `${Math.round(activePair.renderDevice.volumeScalar * 100)}%`
                      : '未配对'}
                  </span>
                </div>
                <div className="px-3 py-2 rounded-lg bg-app border border-subtle flex items-center justify-between">
                  <span className="text-secondary truncate">虚拟麦采集音量</span>
                  <span className={activePair.captureMuted || activePair.captureLowVolume ? 'text-amber-400 font-semibold' : 'text-sky-400 font-mono'}>
                    {activePair.captureMuted
                      ? '已静音'
                      : `${Math.round(activePair.captureDevice.volumeScalar * 100)}%`}
                  </span>
                </div>
              </div>
            )}

            <div className="flex items-center gap-3">
              <button
                type="button"
                disabled={testing}
                onClick={() => void handleRunLoopback()}
                className="px-4 py-2 rounded-xl bg-sky-500 hover:bg-sky-400 disabled:opacity-50 text-slate-950 text-xs font-semibold flex items-center gap-2 cursor-pointer"
              >
                <Activity className="w-3.5 h-3.5" />
                <span>{testing ? '正在发射测试信号并检测回环...' : '一键测试虚拟麦克风通路'}</span>
              </button>

              {testResult && (
                <div
                  className={`flex-1 px-3 py-2 rounded-xl text-xs flex items-center gap-2 border ${
                    testResult.passed
                      ? 'bg-sky-500/10 border-sky-500/35 text-sky-300'
                      : 'bg-rose-500/10 border-rose-500/35 text-rose-300'
                  }`}
                >
                  {testResult.passed ? (
                    <CheckCircle2 className="w-4 h-4 shrink-0" />
                  ) : (
                    <AlertTriangle className="w-4 h-4 shrink-0" />
                  )}
                  <span className="text-[11px]">{testResult.message}</span>
                </div>
              )}
            </div>
          </section>

          <section className="rounded-xl border border-subtle bg-elevated overflow-hidden">
            <button
              type="button"
              onClick={() => setShowGuide((v) => !v)}
              className="w-full px-4 py-3 flex items-center justify-between text-xs font-semibold text-primary hover-surface cursor-pointer"
            >
              <span>如何在 Discord / QQ / 微信 / 游戏语音中使用？</span>
              {showGuide ? <ChevronDown className="w-4 h-4" /> : <ChevronRight className="w-4 h-4" />}
            </button>

            {showGuide && (
              <div className="px-4 pb-4 pt-1 space-y-2.5 text-xs text-secondary border-t border-subtle">
                <p>1. 保持 VoxDeck 开启并在上方选择好您的虚拟麦克风与真实麦克风。</p>
                <div className="flex items-center justify-between gap-2 p-2.5 rounded-lg bg-app border border-subtle">
                  <span>
                    2. 打开目标语音软件的「语音设置 -&gt; 输入设备 (麦克风)」，选择：
                    <strong className="text-orange-300 ml-1">
                      {activePair?.captureDevice.friendlyName ?? 'CABLE Output (VB-Audio Virtual Cable)'}
                    </strong>
                  </span>
                  {activePair && (
                    <button
                      type="button"
                      onClick={handleCopyMicName}
                      className="px-2 py-1 rounded bg-elevated hover-surface text-[11px] text-primary flex items-center gap-1 shrink-0 cursor-pointer"
                    >
                      {copiedMic ? <Check className="w-3 h-3 text-sky-400" /> : <Copy className="w-3 h-3" />}
                      <span>{copiedMic ? '已复制' : '复制名称'}</span>
                    </button>
                  )}
                </div>
                <p>
                  3. 若需在语音软件内使用游戏内原生语音（如 CS2 / Steam），建议同时将系统默认通讯麦克风或在 Steam 设置中设为上述虚拟麦克风。
                </p>
              </div>
            )}
          </section>
        </div>
      </div>
    </div>
  )
}
