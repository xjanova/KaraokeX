// Drawers: search, gifts, sound and settings open beside or below the stage, which makes room for them.
import { h, S, iconButton, on, emit } from './core.js'
import { report } from './host.js'

const sheets = new Map()
let current = null
export const root = h('div.sheets')
export const name = () => current?.name ?? null

/** side: right | bottom. build() is called once, shown() each time it opens. */
export function define(name, title, side, build, { width = '40rem', height = '52%', wide = false } = {}) { sheets.set(name, { name, title, side, build, width, height, wide }) }

export function open(name) {
  const s = sheets.get(name)
  if (!s || current === s) return
  close(true)
  if (!s.e) {
    try { s.view = s.build() } catch (e) { report('sheet ' + name, e); return }
    s.e = h('section.sheet.panel.crest', { class: `${s.side} s-${name}`, 'aria-label': s.title }, h('header', h('h2', s.title), s.view.head, iconButton('close', 'ปิด (Esc)', () => close(), 'ghost')), h('div.body', s.view.body))
    root.append(s.e)
  }
  current = s
  s.e.hidden = false
  place()
  s.view.shown?.()
  emit('sheet', { name })
}
export function close(swap) {
  if (!current) return
  current.view.hidden?.()
  current.e.hidden = true
  current = null
  if (!swap) { place(); emit('sheet', { name: null }) }
}
export const toggle = name => current?.name === name ? close() : open(name)

export function place() {
  const app = document.getElementById('app').style, upright = innerHeight > innerWidth
  let right = 0, bottom = 0
  if (current) {
    const below = current.side === 'bottom' || upright
    current.e.classList.toggle('below', below)
    current.e.style.width = below ? '' : `min(${current.width},${current.wide ? 62 : 47}vw)`
    current.e.style.height = below ? (upright ? '56%' : current.height) : ''
    // offsets, not the rectangle on screen: the drawer is still sliding in at this moment
    if (below) bottom = innerHeight - current.e.offsetTop; else right = innerWidth - current.e.offsetLeft
  }
  app.setProperty('--in-right', right + 'px')
  app.setProperty('--in-bottom', bottom + 'px')
  setTimeout(() => emit('resized'), 300)
}
on('escape', () => close())
