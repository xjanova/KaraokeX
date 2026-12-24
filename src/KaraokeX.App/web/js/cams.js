// The cameras on this screen: between the stage picture and the words.
import { S, ui, scene, main, clamp } from './core.js'
import { Shot, open_ } from './cam/shot.js'
import * as video from './video.js'

const layer = document.getElementById('cams')
const shots = new Map()
/** Scenes that have room for a camera. */
export const withCams = ['karaoke', 'singer', 'camera']

/** Nothing of ours may lie on a film, so the cameras stand beside it. */
const how = () => { const c = ui('cam'); return c !== 'off' && video.showing() ? 'side' : c }

/** The cameras that this screen should show now, in their order. */
function wanted() {
  if (how() === 'off' || !withCams.includes(scene()) || main && S.state.phase === 'idle') return []
  const pick = ui('camPick')
  return S.cams.list.filter(c => c.on && c.live && (!pick || c.id === pick)).slice(0, 4)
}

/**
 * Where the cameras stand, in parts of the screen. shape: width by height of the screen; cams: [{ ratio, open }], also
 * width by height; open: only a person, without the room. A picture that would lose most of itself in its place keeps its own shape and melts into the stage.
 * Used by the stage and by the small picture on the control page.
 */
export function places(how, shape, cams, { size = 1, x = null, y = null, top = 0.17 } = {}) {
  const n = cams.length
  if (how === 'full') {
    const across = shape < 1 ? 1 : n < 4 ? n : 2, down = Math.ceil(n / across), w = 1 / across, hh = 1 / down, cell = shape * w / hh
    return cams.map((c, i) => {
      const at = { x: i % across * w, y: Math.floor(i / across) * hh, w, h: hh }, r = c.ratio || 16 / 9
      if (Math.min(cell / r, r / cell) > 0.45) return at
      const k = r < cell ? { w: hh * r / shape, h: hh } : { w, h: w * shape / r }
      return { x: at.x + (w - k.w) / 2, y: at.y + (hh - k.h) * (n > 1 ? 0.5 : 0.3), ...k, melt: true }
    })
  }
  if (how === 'stand') {
    const tall = clamp((shape < 1 ? 0.5 : 0.84) * size, 0.2, 1.3), mid = x ?? 0.5, apart = n > 1 && !cams.every(c => c.open) // rooms may not cover each other
    return cams.map((c, i) => { const own = tall * (c.ratio || 16 / 9) / shape, w = apart ? Math.min(own, 1 / n) : own, step = Math.min(apart ? 1 / n : 0.9 / n, w * (apart ? 1 : 0.75)); return { x: mid + (i - (n - 1) / 2) * step - w / 2, y: 1 - tall, w, h: tall } })
  }
  if (how === 'side') {
    const wide = clamp(0.36 * size, 0.2, 0.6), left = (x ?? 1) < 0.5
    return cams.map((c, i) => shape < 1 ? { x: i / n, y: 1 - wide, w: 1 / n, h: wide } : { x: left ? 0 : 1 - wide, y: i / n, w: wide, h: 1 / n })
  }
  // small frames of equal area, by default in the free column beside the melody, on an upright screen below it
  if (!n) return []
  const upright = shape < 1, wide = clamp((upright ? 0.5 : 0.168) * size, 0.08, 0.7), all = cams.map(c => { const r = clamp(c.ratio || 16 / 9, 0.75, 16 / 9), w = wide * Math.sqrt(r * 9 / 16); return { w, h: w * shape / r } })
  const gap = 0.012 * shape, cx = x ?? (upright ? 0.02 + all[0].w / 2 : 0.985 - all[0].w / 2), cy = y ?? (upright ? 0.245 : top) + all[0].h / 2, up = cy > 0.5 ? -1 : 1
  let next = 0
  return all.map(({ w, h: hh }) => {
    const at = { x: clamp(cx - w / 2, 0, Math.max(0, 1 - w)), y: clamp(cy - all[0].h / 2 + (up > 0 ? next : -next + all[0].h - hh), 0, Math.max(0, 1 - hh)), w, h: hh }
    next += hh + gap
    return at
  })
}
/** Sets the pictures to their places. */
export const put = (list, at) => list.forEach((s, i) => {
  const e = s.root.style, p = at[i]
  for (const [k, v] of [['left', p.x], ['top', p.y], ['width', p.w], ['height', p.h]]) e[k] = v * 100 + '%'
  s.root.classList.toggle('melt', !!p.melt)
})
/** Where the small frames begin: below the score. */
export const below = (theme, score) => score ? theme === 'fair' ? 0.305 : 0.17 : 0.03

let before = '', whole = false, changed = () => {}
/** The stage has to make room, or somebody stands on it now. */
export const onchanged = f => { changed = f }

function lay() {
  const kind = how(), list = [...shots.values()], shape = innerWidth / innerHeight
  const at = places(kind, shape, list.map(s => ({ ratio: s.width ? s.width / s.height : 0, open: open_(s.look) })), { size: ui('camSize'), x: ui('camX'), y: ui('camY'), top: below(ui('theme'), ui('score') && scene() !== 'camera') })
  layer.className = 'how-' + kind
  layer.style.opacity = ui('camFade')
  put(list, at)
  whole = kind === 'full' && list.length === 1 && !at[0].melt && ui('camFade') >= 1
  const d = document.documentElement.style, first = at[0]
  // the gifts come in below a small picture that stands in their column
  const over = kind === 'corner' && shape > 1 ? at.filter(p => p.x + p.w > 0.84 && p.y < 0.5) : []
  d.setProperty('--feed-top', over.length ? (Math.max(...over.map(p => p.y + p.h)) + 0.015) * 100 + 'cqh' : '')
  const side = kind !== 'side' || !first ? ['0px', '0px', '0px'] : shape < 1 ? ['0px', '0px', first.h * 100 + 'vh'] : first.x > 0 ? ['0px', first.w * 100 + 'vw', '0px'] : [first.w * 100 + 'vw', '0px', '0px']
  // an upright screen has room for the words above the heads; elsewhere they go below the faces
  const top = kind === 'stand' && shape < 1 && list.length ? Math.min(...at.map(p => p.y)) : 0, above = top > 0.44
  S.face = list.length > 0 && !above && ['full', 'stand'].includes(kind) && ui('camFade') > 0.35
  const now = [side, S.face, above && top].join()
  if (now === before) return
  before = now
  ;['--side-left', '--side-right', '--side-below'].forEach((v, i) => d.setProperty(v, side[i]))
  d.setProperty('--heads', top * 100 + 'vh')
  document.documentElement.toggleAttribute('data-above', above)
  document.documentElement.toggleAttribute('data-face', S.face)
  changed()
}

/** After any change: of the cameras, of this screen, of the song. */
export function draw() {
  const list = wanted()
  if (!list.length && !shots.size) return
  for (const [id, s] of shots) if (!list.some(c => c.id === id)) { s.close(); shots.delete(id) }
  const order = list.map(c => {
    const limit = how() === 'corner' ? 640 : c.look.size === 1080 ? 1920 : 1280, s = shots.get(c.id)
    if (!s) return new Shot(c, { limit, changed: lay })
    s.update(c, limit)
    return s
  })
  // moving an element would stop its film for a moment, so only when the order is really another
  order.forEach((s, i) => { if (layer.children[i] !== s.root) layer.insertBefore(s.root, layer.children[i] ?? null) })
  shots.clear()
  list.forEach((c, i) => shots.set(c.id, order[i]))
  layer.hidden = !list.length
  lay()
}
export const resize = () => { if (shots.size) lay() }

/** One camera covers everything behind the words: nobody would see the stage or the band. */
export const covers = () => {
  if (!whole || shots.size !== 1) return false
  const [s] = shots.values()
  return !!s.source && s.width > 0 && !open_(s.look)
}
export const list = shots
