import { ExternalLink, RefreshCw } from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { callSafe } from '../lib/bridgeCall'
import { useSideMicStore } from '../store/useSideMicStore'
import { DriverInstaller, InputDeviceHint, RouteTest, VirtualMicPicker, useActivePair } from './DevicePieces'
import { Modal, Row, Section, Select, StatusNote, Toggle } from './ui'

export function RoutingSetupModal() {
  const show = useSideMicStore((s) => s.showRoutingModal)
  const setShow = useSideMicStore((s) => s.setShowRoutingModal)
  const settings = useSideMicStore((s) => s.settings)
  const devices = useSideMicStore((s) => s.devices)
  const audioStatus = useSideMicStore((s) => s.audioStatus)
  const updateSettings = useSideMicStore((s) => s.updateSettings)
  const refreshDevices = useSideMicStore((s) => s.refreshDevices)
  const setDevices = useSideMicStore((s) => s.setDevices)
  const showToast = useSideMicStore((s) => s.showToast)
  const activePair = useActivePair()
  const t = useT(settings.language)

  const hasAnyVirtual = devices.virtualPairs.some((p) => p.renderDevice !== null)
  const physicalMicOptions = devices.captureDevices.filter((d) => d.id !== settings.targetVirtualMicId)
  const monitorOptions = devices.renderDevices.filter(
    (d) => d.id !== (settings.manualRenderMode ? settings.targetVirtualRenderId : activePair?.renderDevice?.id)
  )

  const handleFixHealth = async () => {
    if (!activePair) return
    const res1 = await callSafe(api.fixDeviceHealth(activePair.captureDevice.id))
    if (!res1) return
    setDevices(res1.devices)
    if (activePair.renderDevice) {
      const res2 = await callSafe(api.fixDeviceHealth(activePair.renderDevice.id))
      if (res2) setDevices(res2.devices)
    }
    showToast(t.fixed)
  }

  const volumeText = (muted: boolean, scalar: number | undefined) =>
    muted ? t.muted : scalar === undefined ? '—' : `${Math.round(scalar * 100)}%`

  return (
    <Modal
      open={show}
      title={t.audioDevices}
      onClose={() => setShow(false)}
      width={580}
      footer={
        <>
          <button type="button" onClick={() => void callSafe(api.openSoundSettings())} className="btn btn-ghost !px-2 -ml-2">
            <ExternalLink className="w-3.5 h-3.5" />
            <span>{t.soundSettings}</span>
          </button>
          <button type="button" onClick={() => setShow(false)} className="btn btn-primary">
            {t.finish}
          </button>
        </>
      }
    >
      <Section
        title={t.virtualMic}
        action={
          <button
            type="button"
            onClick={() => void refreshDevices().then((ok) => ok && showToast(t.devicesRefreshed))}
            className="btn btn-ghost h-6 !px-1.5 text-(length:--fs-12)"
          >
            <RefreshCw className="w-3 h-3" />
            <span>{t.refresh}</span>
          </button>
        }
      >
        {devices.virtualPairs.length > 0 ? (
          <div className="space-y-3">
            <VirtualMicPicker />
            <InputDeviceHint />
          </div>
        ) : null}

        {!hasAnyVirtual && (
          <div className="space-y-3">
            <StatusNote tone="warn">{t.noVirtualDevice}</StatusNote>
            <DriverInstaller />
          </div>
        )}

        {activePair && !activePair.isHealthy && (
          <div className="pt-2">
            <Row
              label={t.needsAttention}
              hint={`${t.outputVolume} ${volumeText(activePair.renderMuted, activePair.renderDevice?.volumeScalar)} · ${t.inputVolume} ${volumeText(activePair.captureMuted, activePair.captureDevice.volumeScalar)}`}
            >
              <button type="button" onClick={() => void handleFixHealth()} className="btn btn-outline h-7">
                {t.fix}
              </button>
            </Row>
          </div>
        )}

        {activePair?.hasEnhancementsWarning && (
          <div className="pt-2">
            <StatusNote tone="warn">{t.enhancementsWarning}</StatusNote>
          </div>
        )}

        {(hasAnyVirtual || (settings.manualRenderMode && settings.targetVirtualRenderId)) && (
          <div className="pt-2">
            <RouteTest />
          </div>
        )}

        {(audioStatus.virtualOutError || audioStatus.monitorError || audioStatus.micError) && (
          <div className="pt-2 space-y-2">
            {audioStatus.virtualOutError && (
              <StatusNote tone="error">{t.audioVirtualOutFailed(audioStatus.virtualOutError)}</StatusNote>
            )}
            {audioStatus.micError && (
              <StatusNote tone="error">{t.audioMicFailed(audioStatus.micError)}</StatusNote>
            )}
            {audioStatus.monitorError && (
              <StatusNote tone="error">{t.audioMonitorFailed(audioStatus.monitorError)}</StatusNote>
            )}
            <div>
              <button type="button" onClick={() => void refreshDevices()} className="btn btn-outline h-7">
                <RefreshCw className="w-3 h-3" />
                <span>{t.retry}</span>
              </button>
            </div>
          </div>
        )}
      </Section>

      <Section title={t.inputOutput}>
        <Row label={t.physicalMic}>
          <Select
            value={settings.physicalMicId ?? ''}
            onChange={(v) => void updateSettings({ physicalMicId: v || null }, true)}
            className="w-[260px]"
          >
            <option value="">{t.noMic}</option>
            {physicalMicOptions.map((d) => (
              <option key={d.id} value={d.id}>
                {d.friendlyName}
                {d.isDefault ? t.defaultSuffix : ''}
              </option>
            ))}
          </Select>
        </Row>
        <Row label={t.monitorDevice}>
          <Select
            value={settings.monitorDeviceId ?? ''}
            onChange={(v) => void updateSettings({ monitorDeviceId: v || null }, true)}
            className="w-[260px]"
          >
            <option value="">{t.systemDefault}</option>
            {monitorOptions.map((d) => (
              <option key={d.id} value={d.id}>
                {d.friendlyName}
                {d.isDefault ? t.defaultSuffix : ''}
              </option>
            ))}
          </Select>
        </Row>
        <Row label={t.manualRender}>
          <Toggle
            checked={settings.manualRenderMode}
            onChange={(manualRenderMode) => void updateSettings({ manualRenderMode }, true)}
          />
        </Row>
        {settings.manualRenderMode && (
          <Row label={t.micOutChannel}>
            <Select
              value={settings.targetVirtualRenderId ?? ''}
              onChange={(v) => void updateSettings({ targetVirtualRenderId: v || null }, true)}
              className="w-[260px]"
            >
              <option value="">{t.selectDevice}</option>
              {devices.renderDevices.map((d) => (
                <option key={d.id} value={d.id}>
                  {d.friendlyName} ({t.channelsCount(d.channels)})
                </option>
              ))}
            </Select>
          </Row>
        )}
      </Section>
    </Modal>
  )
}
