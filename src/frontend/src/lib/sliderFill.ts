// Keeps the filled-track portion (--fill) of every `.studio-slider` in sync with its value.
// React mirrors a controlled input's value into the `value` attribute, so one MutationObserver
// covers programmatic updates (store changes) and the `input` listener covers dragging.

function update(el: HTMLInputElement) {
  const min = Number(el.min || 0)
  const max = Number(el.max || 100)
  const v = Number(el.value)
  const pct = max > min ? ((v - min) / (max - min)) * 100 : 0
  el.style.setProperty('--fill', `${Math.max(0, Math.min(100, pct))}%`)
}

function isSlider(node: unknown): node is HTMLInputElement {
  return node instanceof HTMLInputElement && node.classList.contains('studio-slider')
}

export function installSliderFill() {
  document.addEventListener('input', (e) => {
    if (isSlider(e.target)) update(e.target)
  })

  const observer = new MutationObserver((records) => {
    for (const r of records) {
      if (r.type === 'attributes') {
        if (isSlider(r.target)) update(r.target)
        continue
      }
      r.addedNodes.forEach((n) => {
        if (isSlider(n)) update(n)
        else if (n instanceof Element) n.querySelectorAll<HTMLInputElement>('input.studio-slider').forEach(update)
      })
    }
  })
  observer.observe(document.body, { subtree: true, childList: true, attributes: true, attributeFilter: ['value'] })
}
