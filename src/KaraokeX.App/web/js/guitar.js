// Chord names, guitar shapes, and where the fingers go for the notes of a song. Nothing here touches the screen;
// the chord strip, the lyrics and the guitar players of the 3D band all use it.
export const TUNING = [40, 45, 50, 55, 59, 64], BASS = [28, 33, 38, 43]
const KIND = ['', 'm', '7', 'm7', 'maj7', 'sus4', 'sus2', 'dim', 'aug', 'm7b5']
const SHARP = ['C', 'C#', 'D', 'D#', 'E', 'F', 'F#', 'G', 'G#', 'A', 'A#', 'B'], FLAT = ['C', 'Db', 'D', 'Eb', 'E', 'F', 'Gb', 'G', 'Ab', 'A', 'Bb', 'B']
const mod = (x, n = 12) => ((x % n) + n) % n

/** key: 0-11 major, 12-23 minor. Keys with few signs mix both spellings the way players write them. */
export function noteName(pc, key = 0) {
  const tonic = key % 12, minor = key >= 12
  if ((minor ? [0, 5, 10, 3] : [5, 10, 3, 8, 1]).includes(tonic)) return FLAT[pc]
  if ((minor ? [6, 1, 8] : [9, 4, 11, 6]).includes(tonic)) return SHARP[pc]
  return pc === 3 || pc === 10 || (pc === 8 && !minor) ? FLAT[pc] : SHARP[pc]
}
export const chordName = c => noteName(c.root, c.key) + KIND[c.kind] + (c.bass !== c.root ? '/' + noteName(c.bass, c.key) : '')

// ---------------------------------------------------------------- shapes, low E to high e; -1 = not played
const read = s => [...s].map(x => x === 'x' ? -1 : +x)
const OPEN = Object.fromEntries(Object.entries({
  '0:0': 'x32010', '0:2': 'x32310', '0:4': 'x32000', '0:5': 'x33011', '0:6': 'x30033', '2:0': 'xx0232', '2:1': 'xx0231', '2:2': 'xx0212', '2:3': 'xx0211', '2:4': 'xx0222', '2:5': 'xx0233', '2:6': 'xx0230', '2:7': 'xx0131', '2:9': 'xx0111',
  '4:0': '022100', '4:1': '022000', '4:2': '020100', '4:3': '020000', '4:4': '021100', '4:5': '022200', '4:6': '024400', '5:4': 'xx3210', '7:0': '320003', '7:2': '320001', '7:4': '320002', '7:5': '330013', '7:6': '300033',
  '9:0': 'x02220', '9:1': 'x02210', '9:2': 'x02020', '9:3': 'x02010', '9:4': 'x02120', '9:5': 'x02230', '9:6': 'x02200', '11:2': 'x21202', '11:3': 'x20202', '11:7': 'x2343x', '11:9': 'x2323x',
}).map(([k, v]) => [k, read(v)]))
const ROUND = ['x32110', 'x03221', 'xx0332', '321003'].map(read) // augmented chords repeat every four frets
const X = -99
const E_FORM = { 0: [0, 2, 2, 1, 0, 0], 1: [0, 2, 2, 0, 0, 0], 2: [0, 2, 0, 1, 0, 0], 3: [0, 2, 0, 0, 0, 0], 4: [0, X, 1, 1, 0, X], 5: [0, 2, 2, 2, 0, 0] }
const A_FORM = { 0: [X, 0, 2, 2, 2, 0], 1: [X, 0, 2, 2, 1, 0], 2: [X, 0, 2, 0, 2, 0], 3: [X, 0, 2, 0, 1, 0], 4: [X, 0, 2, 1, 2, 0], 5: [X, 0, 2, 2, 3, 0], 6: [X, 0, 2, 2, 0, 0], 7: [X, 0, 1, 2, 1, X], 9: [X, 0, 1, 0, 1, X] }

/** { f: six frets, barre: fret or 0, hard: how hard it is to hold } */
export function shape(root, kind) {
  if (kind === 8) return { f: ROUND[root % 4], barre: 0, hard: 0.6 }
  const open = OPEN[root + ':' + kind]
  if (open) return { f: open, barre: 0, hard: open === OPEN['11:2'] ? 0.2 : 0 }
  const e = mod(root - 4) || 12, a = mod(root - 9) || 12
  const useE = E_FORM[kind] && e <= a, at = useE ? e : a
  return { f: (useE ? E_FORM : A_FORM)[kind].map(x => x === X ? -1 : x + at), barre: kind === 4 && useE || kind === 7 || kind === 9 ? 0 : at, hard: at > 7 ? 1.3 : 1 }
}

// ---------------------------------------------------------------- the chords of a song as they are shown
/** shift: key change in semitones; capo: fret (the names are then those of the shapes that are held); simple: no sevenths, no slash chords. */
export function chordsOf(song, { shift = 0, capo = 0, simple = false } = {}) {
  const a = song?.chords ?? [], out = [], end = song?.duration ?? 0
  for (let i = 0; i < a.length; i += 5) {
    const move = shift - capo, key = mod(a[i + 4] + move) + (a[i + 4] >= 12 ? 12 : 0)
    let kind = a[i + 2], root = mod(a[i + 1] + move), bass = mod(a[i + 3] + move)
    if (simple) {
      if (kind === 5 || kind === 6) { const step = mod(root - key % 12); kind = (key >= 12 ? step === 0 || step === 5 : step === 2 || step === 4 || step === 9) ? 1 : 0 }
      else if (kind === 7) { root = mod(root - 4); kind = 0 } // F#dim is D7 without its root
      else if (kind === 9) { root = mod(root + 3); kind = 1 } // Bm7b5 is Dm6
      else kind = kind === 1 || kind === 3 ? 1 : 0
      bass = root
    }
    const last = out[out.length - 1]
    if (last && last.root === root && last.kind === kind && last.bass === bass) continue
    if (last) last.end = a[i]
    out.push({ t: a[i], end, root, kind, bass, key, name: '' })
  }
  for (const c of out) { c.name = chordName(c); Object.assign(c, shape(c.root, c.kind)) }
  return out
}
/** The capo position with the fewest barre chords. */
export function easiestCapo(song, shift) {
  let best = 0, least = Infinity
  for (let capo = 0; capo <= 7; capo++) {
    let sum = 0, all = 1
    for (const c of chordsOf(song, { shift, capo })) { const d = c.end - c.t; sum += d * c.hard; all += d }
    const cost = sum / all + capo * 0.012
    if (cost < least - 0.02) { least = cost; best = capo }
  }
  return best
}

// ---------------------------------------------------------------- fingers
/** notes: [{t, d, k, v}] in order. Gives every note a string (0 = lowest) and a fret, moving the hand as little as possible.
 *  Notes that cannot be reached are moved by octaves; what one hand cannot hold at all is left out. */
export function fingers(notes, tuning = TUNING, capo = 0, frets = 19) {
  const base = tuning.map(x => x + capo), last = frets - capo, lo = base[0], hi = base[base.length - 1] + last, groups = []
  for (let i = 0; i < notes.length;) {
    const g = []
    let j = i
    while (j < notes.length && notes[j].t - notes[i].t < 28) {
      let k = notes[j].k
      while (k < lo) k += 12
      while (k > hi) k -= 12
      if (!g.some(x => x.k === k)) g.push({ n: notes[j], k })
      j++
    }
    g.sort((a, b) => a.k - b.k)
    while (g.length > base.length) g.splice(1, 1)
    groups.push(g)
    i = j
  }
  let states = [{ cost: 0, at: 3, back: null, hold: null }], before = -1e9
  for (const g of groups) {
    let ways = []
    while (g.length && !(ways = holds(g, base, last)).length) g.splice(g.length > 2 ? 1 : 0, 1) // too wide for a hand
    if (!g.length) continue
    const t = g[0].n.t, haste = Math.min(1, 380 / Math.max(60, t - before))
    before = t
    states = ways.map(w => {
      let top = null, least = Infinity
      for (const s of states) { const at = w.at < 0 ? s.at : w.at, c = s.cost + Math.abs(at - s.at) * (0.25 + haste); if (c < least) { least = c; top = s } }
      return { cost: least + w.cost, at: w.at < 0 ? top.at : w.at, back: top, hold: w.f, g }
    })
  }
  const out = []
  let s = states.reduce((a, b) => b.cost < a.cost ? b : a)
  for (; s?.hold; s = s.back) for (let i = s.g.length - 1; i >= 0; i--) { const { n } = s.g[i], [string, fret] = s.hold[i]; out.push({ t: n.t, d: n.d, v: n.v, k: n.k, string, fret, at: s.at }) }
  return out.reverse()
}
function holds(g, base, last) {
  const out = [], pick = []
  const go = (i, from) => {
    if (i === g.length) {
      let lo = 99, hi = 0, sum = 0
      for (const [, f] of pick) { if (f > 0) { lo = Math.min(lo, f); hi = Math.max(hi, f) } sum += f }
      const span = hi ? hi - lo : 0
      if (span > (lo > 7 ? 5 : 4)) return
      out.push({ f: pick.map(p => p.slice()), at: hi ? lo : -1, cost: span * 0.35 + sum / g.length * 0.06 + (hi > 12 ? (hi - 12) * 0.25 : 0) + (span > 3 ? 0.8 : 0) })
      return
    }
    for (let s = from; s <= base.length - (g.length - i); s++) { const f = g[i].k - base[s]; if (f < 0) break; if (f > last) continue; pick.push([s, f]); go(i + 1, s + 1); pick.pop() }
  }
  go(0, 0)
  return out
}

export const isGuitar = p => p.ch !== 9 && p.program >= 24 && p.program <= 31
export const partNotes = (p, shift = 0) => { const n = [], a = p.n; for (let i = 0; i < a.length; i += 4) n.push({ t: a[i], d: a[i + 1], k: a[i + 2] + shift, v: a[i + 3] }); return n }

/** Broken chords for songs without a guitar: bass string, then the upper three, eight to the bar. */
export function picking(chords, beats) {
  const out = []
  let c = 0, step = 0, held = null
  for (let i = 0; i + 1 < beats.length; i++) {
    const t = Math.abs(beats[i]), next = Math.abs(beats[i + 1])
    if (beats[i] < 0) step = 0
    for (const at of next - t > 330 ? [t, (t + next) / 2] : [t]) {
      while (c + 1 < chords.length && chords[c + 1].t <= at + 5) c++
      const now = chords[c]
      if (!now || now.t > at + 5) continue
      if (now !== held) { held = now; step = 0 }
      const low = now.f.findIndex(f => f >= 0), high = [5, 4, 3, 2].filter(s => now.f[s] >= 0 && s > low).slice(0, 3).reverse()
      const order = [low, high[0], high[1], high[2] ?? high[1], low, high[2] ?? high[1], high[1], high[0]]
      const s = order[step++ % 8]
      out.push({ t: Math.round(at), d: 300, v: 90, string: s, fret: now.f[s], at: 0 })
    }
  }
  return out
}
