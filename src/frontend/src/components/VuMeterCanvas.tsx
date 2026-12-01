import { useEffect, useRef } from 'react'

interface VuMeterCanvasProps {
  peak: number
  rms: number
  width?: number
  height?: number
  orientation?: 'horizontal' | 'vertical'
}

export function VuMeterCanvas({
  peak,
  rms,
  width = 112,
  height = 10,
  orientation = 'horizontal',
}: VuMeterCanvasProps) {
  const canvasRef = useRef<HTMLCanvasElement | null>(null)
  const peakHoldRef = useRef(0)
  const peakTimeRef = useRef(0)

  useEffect(() => {
    const canvas = canvasRef.current
    if (!canvas) return
    const ctx = canvas.getContext('2d')
    if (!ctx) return

    const dpr = window.devicePixelRatio || 1
    if (canvas.width !== Math.round(width * dpr) || canvas.height !== Math.round(height * dpr)) {
      canvas.width = Math.round(width * dpr)
      canvas.height = Math.round(height * dpr)
    }

    ctx.save()
    ctx.scale(dpr, dpr)
    ctx.clearRect(0, 0, width, height)

    const toNorm = (v: number) => {
      if (v <= 1e-4) return 0
      const db = 20 * Math.log10(v)
      return Math.max(0, Math.min(1, (db + 54) / 54))
    }

    const level = toNorm(Math.max(rms * 1.4, peak * 0.85))
    const peakNorm = toNorm(peak)
    const now = performance.now()
    if (peakNorm >= peakHoldRef.current || now - peakTimeRef.current > 900) {
      peakHoldRef.current = peakNorm
      peakTimeRef.current = now
    }

    const segments = 18
    const gap = 2

    if (orientation === 'horizontal') {
      const segW = (width - gap * (segments - 1)) / segments
      for (let i = 0; i < segments; i++) {
        const thresh = (i + 1) / segments
        const active = level >= thresh - 0.02
        const isHold = Math.abs(peakHoldRef.current - thresh) < 1 / segments && peakHoldRef.current > 0.04
        const x = i * (segW + gap)

        if (active || isHold) {
          if (thresh > 0.86) ctx.fillStyle = '#ef4444'
          else if (thresh > 0.68) ctx.fillStyle = '#f59e0b'
          else ctx.fillStyle = '#38bdf8'
        } else {
          ctx.fillStyle = 'rgba(148, 163, 184, 0.16)'
        }

        ctx.beginPath()
        ctx.roundRect(x, 1, Math.max(1.5, segW), height - 2, 1.5)
        ctx.fill()
      }
    } else {
      const segH = (height - gap * (segments - 1)) / segments
      for (let i = 0; i < segments; i++) {
        const thresh = (i + 1) / segments
        const active = level >= thresh - 0.02
        const y = height - (i + 1) * segH - i * gap
        if (active) {
          if (thresh > 0.86) ctx.fillStyle = '#ef4444'
          else if (thresh > 0.68) ctx.fillStyle = '#f59e0b'
          else ctx.fillStyle = '#38bdf8'
        } else {
          ctx.fillStyle = 'rgba(148, 163, 184, 0.16)'
        }
        ctx.beginPath()
        ctx.roundRect(1, y, width - 2, Math.max(1.5, segH), 1.5)
        ctx.fill()
      }
    }

    ctx.restore()
  }, [peak, rms, width, height, orientation])

  return (
    <canvas
      ref={canvasRef}
      style={{ width: `${width}px`, height: `${height}px` }}
      className="block shrink-0"
    />
  )
}
