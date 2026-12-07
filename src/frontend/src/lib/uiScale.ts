/** The interface sizes offered in settings; the host scales text and layout together (WebView2 zoom). */
export const UI_SCALES = [0.9, 1, 1.1, 1.25, 1.4] as const

export type UiScaleStep = (typeof UI_SCALES)[number]

/** The nearest offered size, so a value saved by hand or by an older version still selects a step. */
export function nearestUiScale(scale: number): UiScaleStep {
  return UI_SCALES.reduce((best, s) => (Math.abs(s - scale) < Math.abs(best - scale) ? s : best), UI_SCALES[1])
}

/** One step bigger (+1) or smaller (-1), stopping at the ends. */
export function stepUiScale(scale: number, dir: 1 | -1): UiScaleStep {
  const i = UI_SCALES.indexOf(nearestUiScale(scale))
  return UI_SCALES[Math.min(UI_SCALES.length - 1, Math.max(0, i + dir))]
}
