// Chords and guitar tablature, running on the same time line as the melody lane above.
import { css, clamp, S, ui } from './core.js'
import * as guitar from './guitar.js'

const PAST = 2300, AHEAD = 4700

export class Strip {
  constructor(canvas) { this.c = canvas; this.g = canvas.getContext('2d'); this.song = null; this.chords = []; this.tab = []; this.theme() }

  theme() {
    const v = css
    this.col = { text: v('--strip-text'), soft: v('--strip-soft'), line: v('--strip-line'), box: v('--strip-box'), boxText: v('--strip-box-text'), hot: v('--strip-hot'), hotText: v('--strip-hot-text'), now: v('--lane-now'), num: v('--strip-num'), numText: v('--strip-num-text') }
  }

  load(song) { this.song = song; this.sources = song ? [...song.parts.filter(guitar.isGuitar)].sort((a, b) => b.n.length - a.n.length) : []; this.change() }

  /** The key, the capo or a setting changed: chords and fingers are worked out again. */
  change() {
    const s = this.song, shift = S.state.key || 0, want = ui('capo')
    this.first = this.at = 0
    if (!s) { this.chords = []; this.tab = []; return }
    this.capo = want === 'auto' ? guitar.easiestCapo(s, shift) : clamp(+want || 0, 0, 9)
    this.chords = guitar.chordsOf(s, { shift, capo: this.capo, simple: ui('simpleChords') })
    if (!ui('tab')) { this.tab = []; return }
    const from = ui('tabFrom'), part = from === 'chords' ? null : this.sources.find(p => p.ch === +from) ?? this.sources[0]
    this.tab = part && part.n.length >= 80 ? guitar.fingers(guitar.partNotes(part, shift), guitar.TUNING, this.capo) : guitar.picking(this.chords, s.beats)
  }

  chordAt(t) { let i = this.at; if (this.chords[i]?.t > t) i = 0; while (i + 1 < this.chords.length && this.chords[i + 1].t <= t) i++; this.at = i; return this.chords[i]?.t <= t ? i : -1 }
  jumped() { this.first = this.at = 0 }

  resize() {
    const k = Math.min(devicePixelRatio, 1.5), w = this.c.clientWidth, h = this.c.clientHeight
    if (!w || !h) { this.w = 0; return false }
    Object.assign(this, { w, h, k })
    this.c.width = Math.round(w * k)
    this.c.height = Math.round(h * k)
    return true
  }

  /** Six strings, the nut or the fret number, and the fingers. */
  diagram(c, x, y, w, h, ink, dot) {
    const g = this.g, used = c.f.filter(f => f > 0), top = Math.max(...used, 0), from = top <= 4 ? 1 : Math.min(...used), rows = 4, dx = w / 5, dy = h / rows
    g.strokeStyle = g.fillStyle = ink
    g.lineWidth = Math.max(1, h * 0.022)
    g.beginPath()
    for (let i = 0; i < 6; i++) { g.moveTo(x + i * dx, y); g.lineTo(x + i * dx, y + h) }
    for (let i = 0; i <= rows; i++) { g.moveTo(x, y + i * dy); g.lineTo(x + w, y + i * dy) }
    g.stroke()
    if (from === 1) g.fillRect(x - g.lineWidth / 2, y - h * 0.07, w + g.lineWidth, h * 0.07)
    g.textAlign = 'right'
    g.textBaseline = 'middle'
    if (from > 1) { g.font = `600 ${h * 0.24}px Mitr`; g.fillText(from, x - w * 0.12, y + dy / 2) }
    g.textAlign = 'center'
    const r = Math.min(dx, dy) * 0.42
    c.f.forEach((f, i) => {
      const cx = x + i * dx
      if (f > 0) return
      const cy = y - h * 0.16, m = r * 0.62
      g.lineWidth = Math.max(1, h * 0.02)
      g.beginPath()
      if (f === 0) g.arc(cx, cy, m, 0, 7); else { g.moveTo(cx - m, cy - m); g.lineTo(cx + m, cy + m); g.moveTo(cx + m, cy - m); g.lineTo(cx - m, cy + m) }
      g.stroke()
    })
    g.fillStyle = dot
    if (c.barre) { const a = c.f.findIndex(f => f >= 0); g.beginPath(); g.roundRect(x + a * dx - r, y + (c.barre - from + 0.5) * dy - r, (5 - a) * dx + 2 * r, 2 * r, r); g.fill() }
    c.f.forEach((f, i) => { if (f > 0 && f !== c.barre) { g.beginPath(); g.arc(x + i * dx, y + (f - from + 0.5) * dy, r, 0, 7); g.fill() } })
  }

  draw(t) {
    if (!this.w && !this.resize()) return
    const { g, w, h, k, col } = this, chords = ui('chords'), tab = ui('tab'), now = w * 0.3, px = now / PAST, X = time => now + (time - t) * (time < t ? px : (w - now) / AHEAD)
    g.setTransform(k, 0, 0, k, 0, 0)
    g.clearRect(0, 0, w, h)
    const i = this.chordAt(t), cur = this.chords[i], left = Math.min(w * 0.215, h * 2.3), pad = h * 0.08

    // what to hold now
    if (cur) {
      const stacked = left < h * 1.45, letters = Math.max(1.6, cur.name.length * 0.62), dh = h * (stacked ? this.capo ? 0.4 : 0.5 : 0.6), dw = Math.min(dh * (stacked ? 1.05 : 0.82), left - pad * 3)
      const size = stacked ? Math.min(h * 0.22, (left - pad * 1.5) / letters) : Math.min(h * 0.4, (left - dw - pad * 4) / letters), x = stacked ? (left + pad * 0.4) / 2 : pad * 1.5
      this.diagram(cur, stacked ? x - dw / 2 : left - dw - pad * 1.4, h * (stacked ? 0.39 : 0.27), dw, dh, col.text, col.hot)
      g.fillStyle = col.hot
      g.textAlign = stacked ? 'center' : 'left'
      g.textBaseline = 'middle'
      g.font = `700 ${size}px Mitr`
      g.fillText(cur.name, x, h * (stacked ? 0.16 : this.capo ? 0.43 : 0.52))
      if (this.capo) { g.fillStyle = col.soft; g.font = `500 ${h * (stacked ? 0.1 : 0.13)}px Mitr`; g.fillText(`คาโป้ ${this.capo}`, x, h * (stacked ? 0.9 : 0.78)) }
    }

    g.save()
    g.beginPath()
    g.rect(left + pad, 0, w - left - pad, h)
    g.clip()
    const top = tab && chords ? h * 0.27 : tab ? h * 0.12 : h * 0.12, bottom = h * 0.9
    if (tab) {
      const dy = (bottom - top) / 5
      g.strokeStyle = col.line
      g.lineWidth = 1.2
      g.beginPath()
      for (let s = 0; s < 6; s++) { const y = Math.round(top + s * dy) + 0.5; g.moveTo(left + pad, y); g.lineTo(w, y) }
      const beats = this.song.beats
      for (let b = this.near(beats, t - 700); b < beats.length; b++) { const at = Math.abs(beats[b]); if (at > t + AHEAD) break; if (beats[b] < 0) { const x = Math.round(X(at)) + 0.5; g.moveTo(x, top); g.lineTo(x, bottom) } }
      g.stroke()
      const size = clamp(dy * 1.12, 10, 30)
      g.font = `600 ${size}px Mitr`
      g.textAlign = 'center'
      g.textBaseline = 'middle'
      const last = Array(6).fill(-1e9), fret = Array(6).fill(-1)
      let n = this.first
      if (this.tab[n]?.t > t - 900) n = 0
      while (n < this.tab.length && this.tab[n].t < t - 900) n++
      this.first = n
      for (; n < this.tab.length && this.tab[n].t < t + AHEAD; n++) {
        const a = this.tab[n], x = X(a.t), y = top + (5 - a.string) * dy, on = a.t <= t && t < a.t + Math.max(130, a.d), text = String(a.fret), half = (text.length > 1 ? 0.68 : 0.44) * size
        if (a.d > 330) { g.fillStyle = on ? col.hot : col.num; g.globalAlpha = 0.5; g.fillRect(x, y - 1.5, X(a.t + a.d) - x - 3, 3); g.globalAlpha = 1 }
        if (a.fret === fret[a.string] && x - last[a.string] < half * 2) { g.fillStyle = on ? col.hot : col.numText; g.beginPath(); g.arc(x, y, on ? 3.4 : 2.2, 0, 7); g.fill(); continue } // the same note again, too close for a number
        last[a.string] = x
        fret[a.string] = a.fret
        g.fillStyle = on ? col.hot : col.num
        g.beginPath()
        g.roundRect(x - half, y - size * 0.5, half * 2, size, size * 0.34)
        g.fill()
        g.fillStyle = on ? col.hotText : col.numText
        g.fillText(text, x, y + size * 0.06)
      }
    }
    if (chords) {
      let free = -1e9
      for (let j = Math.max(0, i); j < this.chords.length; j++) {
        const c = this.chords[j]
        if (c.t > t + AHEAD) break
        const x = Math.max(X(c.t), j === i ? left + pad : -1e9), on = j === i
        if (tab) {
          const size = h * 0.15, wide = g.measureText.call((g.font = `700 ${size}px Mitr`, g), c.name).width + size * 0.9
          if (x < free) continue
          free = x + wide + 3
          g.fillStyle = on ? col.hot : col.box
          g.beginPath()
          g.roundRect(x, h * 0.03, wide, h * 0.18, h * 0.06)
          g.fill()
          g.fillStyle = on ? col.hotText : col.boxText
          g.textAlign = 'center'
          g.textBaseline = 'middle'
          g.fillText(c.name, x + wide / 2, h * 0.13)
        } else {
          const end = X(c.end) - 4, wide = Math.max(8, end - x), size = Math.min(h * 0.36, wide / Math.max(1.2, c.name.length * 0.62 + 0.3))
          g.globalAlpha = on ? 1 : 0.94
          g.fillStyle = on ? col.hot : col.box
          g.beginPath()
          g.roundRect(x, h * 0.1, wide, h * 0.8, h * 0.13)
          g.fill()
          g.globalAlpha = 1
          g.fillStyle = on ? col.hotText : col.boxText
          const dh = h * 0.44, dw = dh * 0.82, both = !on && wide > dw + size * c.name.length * 0.62 + pad * 6
          g.textAlign = 'left'
          g.textBaseline = 'middle'
          g.font = `700 ${size}px Mitr`
          if (wide > 14) g.fillText(c.name, x + Math.min(pad * 1.6, wide * 0.14), h * 0.53)
          if (both) this.diagram(c, x + g.measureText(c.name).width + pad * 4.4, h * 0.34, dw, dh, col.boxText, col.boxText)
        }
      }
    }
    g.strokeStyle = col.now
    g.lineWidth = 2
    g.beginPath()
    g.moveTo(now, 0)
    g.lineTo(now, h)
    g.stroke()
    g.restore()
  }

  near(beats, t) { let i = this.beat || 0; if (i >= beats.length || Math.abs(beats[i]) > t) i = 0; while (i < beats.length && Math.abs(beats[i]) < t) i++; return this.beat = i }
}
