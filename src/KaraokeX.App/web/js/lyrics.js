// The two big lines. Each line is one run of Thai text, so vowels and tone marks always sit where the font
// wants them; the sung part is a second copy that is uncovered from the left.
import { h, ui, clamp, S, ask, tell, sungOut } from './core.js'
import { icon } from './core.js'

const GAP = 6000       // a pause longer than this clears the screen
const EARLY = 5000     // and the next lines come back this long before they start
const filler = /[.\s·•_*~=\-–—…]/

/** Drops dots used as spacing in the old files and works out on which row every line belongs. */
export function prepare(song) {
  const lines = []
  for (const l of song.lines) {
    let a = 0, b = l.s.length
    while (a < b && filler.test(l.s[a])) a++
    while (b > a && filler.test(l.s[b - 1])) b--
    if (a === b || l.n) continue
    const t = l.t.slice(a, b + 1)
    lines.push({ text: l.s.slice(a, b), t, start: t[0], end: Math.max(t[t.length - 1], t[0] + 200), row: 0, pause: 0 })
  }
  lines.sort((x, y) => x.start - y.start)
  lines.forEach((l, i) => {
    const before = lines[i - 1]
    if (before) before.end = Math.min(before.end, Math.max(l.start, before.start + 200))
    l.pause = before ? l.start - before.end : l.start
    l.row = !before || l.pause > GAP ? 0 : 1 - before.row
  })
  return lines
}

const ruler = document.createElement('canvas').getContext('2d')

export class Lyrics {
  constructor(root) {
    this.root = root
    this.rows = [h('div.wordrow'), h('div.wordrow')]
    this.pause = h('div.break.panel', { hidden: true })
    root.append(...this.rows, this.pause)
    this.lines = []
    this.shown = [null, null]
    this.cursor = 0
    this.names = []
  }

  /** Chord names to show above the words. */
  chords(list) { this.names = list; for (const s of this.shown) if (s) this.tag(s) }

  tag(s) {
    s.tags?.remove()
    s.tags = null
    s.marks = []
    if (!this.names.length || !s.x) return
    const { line, x, size } = s
    let i = 0, free = -1e9
    while (i + 1 < this.names.length && this.names[i + 1].t <= line.start + 60) i++
    for (; i < this.names.length && this.names[i].t < line.end - 40; i++) {
      const c = this.names[i], t = Math.max(c.t, line.start)
      if (c.end <= line.start + 60) continue
      let k = 0
      while (k + 1 < line.t.length - 1 && line.t[k + 1] <= t + 60) k++
      if (free - x[k] * size > size * 0.45) continue // no room above its own word: the strip shows it
      const at = Math.max(x[k] * size, free)
      free = at + size * 0.34 * (c.name.length * 0.62 + 0.55)
      s.marks.push({ from: c.t, to: c.end, e: h('span', { style: { left: at.toFixed(1) + 'px' } }, c.name) })
    }
    if (s.marks.length) s.e.append(s.tags = h('div.tags', s.marks.map(m => m.e)))
  }

  load(song) {
    this.lines = song ? prepare(song) : []
    this.beat = song?.bpm ? clamp(60000 / song.bpm, 420, 900) : 600
    this.clear()
  }

  clear() { for (const r of [0, 1]) this.put(r, null); this.pause.hidden = true; this.pauseFor = null; this.cursor = 0 }

  /** Called when the size of the stage, the font or its size changed. */
  refit() { for (const s of this.shown) if (s) this.measure(s) }

  measure(s) {
    const size = parseFloat(getComputedStyle(this.root).getPropertyValue('--ly')) || 60
    const style = getComputedStyle(s.e)
    ruler.font = `${style.fontWeight} 100px ${style.fontFamily}`
    const text = s.line.text, x = new Float32Array(text.length + 1)
    for (let i = 1; i <= text.length; i++) x[i] = Math.max(x[i - 1], ruler.measureText(text.slice(0, i)).width / 100)
    const room = this.root.clientWidth - size * 0.7
    const scale = clamp(room / (x[text.length] * size || 1), 0.42, 1)
    s.e.style.fontSize = scale < 1 ? (size * scale).toFixed(2) + 'px' : ''
    s.x = x
    s.size = size * scale
    s.wide = 0
    s.last = -1
    this.tag(s)
  }

  put(row, line) {
    const old = this.shown[row]
    if (old?.line === line || (!old && !line)) return
    if (old) { old.e.classList.add('out'); setTimeout(() => old.e.remove(), 240) }
    if (!line) { this.shown[row] = null; return }
    const sung = h('div.sung', line.text), clip = h('div.clipper', sung), edge = h('i.edge')
    const e = h('div.ly.in', h('div.base', line.text), clip, edge)
    const s = this.shown[row] = { line, e, sung, clip, edge, dots: null }
    this.rows[row].append(e)
    this.measure(s)
    requestAnimationFrame(() => requestAnimationFrame(() => e.classList.remove('in')))
  }

  /** Which line belongs on which row at this moment. */
  wanted(t) {
    const L = this.lines, n = L.length, out = [null, null]
    let i = this.cursor
    if (i >= n || L[i]?.start > t) i = 0
    while (i + 1 < n && L[i + 1].start <= t) i++
    this.cursor = i
    if (!n) return out
    if (L[0].start > t) i = -1
    const show = k => { if (k >= 0 && k < n) out[L[k].row] = L[k] }
    const next = L[i + 1], cur = L[i]
    if (!cur || (t > cur.end && next && next.pause > GAP) || (!next && cur && t > cur.end + 2500)) {
      if (cur && t < cur.end + 900) show(i)
      else if (next && next.start - t < EARLY) { show(i + 1); if (L[i + 2] && L[i + 2].pause <= GAP) show(i + 2) }
      return out
    }
    show(i)
    const share = (t - cur.start) / (cur.end - cur.start)
    if (next && next.pause <= GAP && (share > 0.3 || t - cur.start > 1100)) show(i + 1)
    else if (i > 0 && cur.pause <= GAP) show(i - 1)
    else if (next && next.pause <= GAP) show(i + 1)
    return out
  }

  frame(t) {
    const want = this.wanted(t)
    this.put(0, want[0])
    this.put(1, want[1])
    for (const s of this.shown) if (s) this.wipe(s, t)
    this.intermission(t)
  }

  wipe(s, t) {
    const { line, x, size } = s
    if (!s.wide) { s.wide = s.clip.offsetWidth; if (!s.wide) return; s.pad = size * 0.25 }
    let c = s.at || 0
    if (line.t[c] > t) c = 0
    while (c + 1 < line.t.length - 1 && line.t[c + 1] <= t) c++
    s.at = c
    let px = 0
    if (t >= line.end) px = x[x.length - 1]
    else if (t > line.start) { const a = line.t[c], b = line.t[c + 1]; px = x[c] + (x[c + 1] - x[c]) * clamp((t - a) / Math.max(1, b - a), 0, 1) }
    px = px * size
    if (px !== s.last) {
      s.last = px
      const shift = (px > 0 ? px + s.pad + (t >= line.end ? s.pad : 0) : 0) - s.wide
      s.clip.style.transform = `translateX(${shift}px)`
      s.sung.style.transform = `translateX(${-shift}px)`
      s.edge.style.transform = `translateX(${px}px)`
      s.edge.style.opacity = t > line.start && t < line.end ? 0.5 : 0
    }
    for (const m of s.marks) { const on = t >= m.from && t < m.to; if (on !== m.on) { m.on = on; m.e.classList.toggle('on', on) } }
    s.e.classList.toggle('next', t < line.start - 300)
    this.countIn(s, t)
  }

  /** Three dots go out one by one, a beat apart, before a line that starts after a pause. */
  countIn(s, t) {
    const left = s.line.start - t
    if (s.line.pause < 2600 || left < -200 || left > this.beat * 3 + 1200) { if (s.dots) { s.dots.remove(); s.dots = null } return }
    if (!s.dots) s.e.append(s.dots = h('div.count', h('i'), h('i'), h('i')))
    const on = Math.ceil(left / this.beat)
    for (let i = 0; i < 3; i++) s.dots.children[i].classList.toggle('off', i >= on)
  }

  /** The Enter key does what the button of a pause does. */
  skip = () => { if (!this.pause.hidden) this.pause.querySelector('button')?.click() }

  /** Nobody has to wait for the end of the music to see the score. */
  outro() {
    if (this.pauseFor === 'outro') return
    this.pauseFor = 'outro'
    this.pause.replaceChildren(icon('note'), h('span', 'ร้องจบแล้ว'), h('button.btn.small', { type: 'button', title: 'ดูคะแนน (Enter)', onclick: () => tell('finish') }, icon('trophy'), 'ดูคะแนนเลย'))
    this.pause.hidden = false
  }

  intermission(t) {
    const cur = this.lines[this.cursor], before = cur && cur.start > t
    const next = before ? cur : this.lines[this.cursor + 1]
    const from = before ? 0 : cur ? cur.end + 900 : 0
    const left = next ? next.start - t : 0
    const show = next && next.pause > GAP + 3000 && t > from && left > EARLY
    if (!next && S.role === 'main' && sungOut() && S.song.duration - t > 6000) { this.outro(); return }
    if (!show) { if (!this.pause.hidden) { this.pause.hidden = true; this.pauseFor = null } return }
    if (this.pauseFor !== next) {
      this.pauseFor = next
      this.pauseLeft = h('b.num')
      const skip = S.role === 'main' && h('button.btn.small', { type: 'button', title: 'ข้ามไปท่อนร้อง (Enter)', onclick: () => ask('seek', { t: next.start - 4500 }).catch(() => {}) }, icon('skip'), 'ข้ามไปท่อนร้อง')
      this.pause.replaceChildren(icon('note'), h('span', before ? 'ดนตรีเปิดเพลง' : 'ดนตรีบรรเลง'), this.pauseLeft)
      if (skip) this.pause.append(skip)
      this.pause.hidden = false
    }
    const text = `อีก ${Math.ceil(left / 1000)} วินาที`
    if (this.pauseLeft.textContent !== text) this.pauseLeft.textContent = text
  }
}

export async function loadFont() {
  const f = ui('lyricFont'), w = ui('lyricBold') ? 700 : 500
  const root = document.documentElement.style
  root.setProperty('--ly-font', `'${f}',Mitr,'Leelawadee UI',sans-serif`)
  root.setProperty('--ly-weight', String(w))
  try { await Promise.all([document.fonts.load(`${w} 100px '${f}'`, 'กี้A'), document.fonts.load(`600 100px Mitr`, 'กี้A')]) } catch { /* the system font takes over */ }
}
