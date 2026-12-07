/**
 * Text size steps offered in settings, relative to "Normal". Only text grows: every font size in the app is
 * `size × --type-scale`, while spacing and control sizes stay put. Kept modest because pads, rows and buttons have
 * fixed heights.
 */
export const TEXT_SCALES = [0.92, 1, 1.08, 1.16, 1.25] as const

/** "Normal" in the main window is this much larger than the sizes written in the code, which read small. */
export const BASE_TYPE_SCALE = 1.08

export type TextScaleStep = (typeof TEXT_SCALES)[number]

/** The nearest offered step, so a value saved by hand or by an older version still selects one. */
export function nearestTextScale(scale: number): TextScaleStep {
  return TEXT_SCALES.reduce((best, s) => (Math.abs(s - scale) < Math.abs(best - scale) ? s : best), TEXT_SCALES[1])
}

/** One step bigger (+1) or smaller (-1), stopping at the ends. */
export function stepTextScale(scale: number, dir: 1 | -1): TextScaleStep {
  const i = TEXT_SCALES.indexOf(nearestTextScale(scale))
  return TEXT_SCALES[Math.min(TEXT_SCALES.length - 1, Math.max(0, i + dir))]
}

export function applyTextScale(scale: number) {
  document.documentElement.style.setProperty('--type-scale', String(BASE_TYPE_SCALE * nearestTextScale(scale)))
}
