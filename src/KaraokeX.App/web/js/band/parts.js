// Who plays what: turns the parts of a song into a band that fits on the stage. No drawing here.
import * as guitar from '../guitar.js'

const span = (a, b, kind) => Array.from({ length: b - a + 1 }, (_, i) => [a + i, kind])
const KIND = Object.fromEntries([
  ...span(0, 7, 'keys'), ...span(8, 15, 'mallet'), ...span(16, 20, 'keys'), ...span(21, 23, 'accordion'), ...span(24, 25, 'acoustic'), ...span(26, 31, 'guitar'), ...span(32, 39, 'bass'),
  ...span(40, 45, 'violin'), [46, 'keys'], ...span(48, 51, 'violin'), ...span(52, 54, 'choir'), ...span(55, 56, 'trumpet'), ...span(57, 58, 'trombone'), ...span(59, 63, 'trumpet'), ...span(64, 67, 'sax'), ...span(68, 71, 'clarinet'), ...span(72, 79, 'flute'),
  ...span(80, 84, 'keys'), [85, 'choir'], ...span(86, 90, 'keys'), [91, 'choir'], ...span(92, 103, 'keys'), ...span(104, 107, 'acoustic'), [108, 'mallet'], [109, 'clarinet'], [110, 'violin'], [111, 'clarinet'], [112, 'mallet'], [114, 'mallet'],
])
export const kindOf = program => KIND[program] ?? null
const NEAR = { guitar: 'acoustic', acoustic: 'guitar', trombone: 'trumpet', trumpet: 'trombone', clarinet: 'flute', flute: 'clarinet', choir: 'violin', mallet: 'keys', accordion: 'keys', sax: 'clarinet' }
const TWICE = new Set(['guitar', 'acoustic', 'violin', 'trumpet', 'keys', 'sax'])

// ---------------------------------------------------------------- drums
const KIT = { 35: 'kick', 36: 'kick', 37: 'snare', 38: 'snare', 39: 'snare', 40: 'snare', 41: 'floor', 42: 'hat', 43: 'floor', 44: 'pedal', 45: 'mid', 46: 'open', 47: 'mid', 48: 'high', 49: 'crash', 50: 'high', 51: 'ride', 52: 'crash2', 53: 'ride', 55: 'splash', 57: 'crash2', 59: 'ride' }
const PERC = { 54: 'tambourine', 56: 'bell', 60: 'bongo', 61: 'bongo2', 62: 'conga', 63: 'conga', 64: 'tumba', 65: 'bongo', 66: 'bongo2', 67: 'bell', 68: 'bell', 69: 'shaker', 70: 'shaker', 73: 'block', 74: 'block', 75: 'block', 76: 'block', 77: 'block', 78: 'conga', 79: 'tumba', 80: 'triangle', 81: 'triangle', 82: 'shaker', 85: 'block', 86: 'tumba', 87: 'tumba' }
const hits = (n, map) => n.filter(x => map[x.k]).map(x => ({ t: x.t, v: x.v, on: map[x.k] }))

/** { singer: notes, players: [{ kind, notes, who }] }; at most `most` players besides the singer. */
export function lineup(song, shift = 0, most = 9) {
  if (!song) return { players: ['drums', 'bass', 'guitar', 'keys', 'violin', 'sax'].map(kind => ({ kind, notes: [], id: kind })) }
  const byKind = new Map()
  let drums = []
  for (const p of song.parts) {
    if (p.ch === 9) { drums = drums.concat(guitar.partNotes(p)); continue }
    if (p.ch === song.guide) continue
    const kind = kindOf(p.program)
    if (!kind) continue
    const id = kind + p.ch, had = byKind.get(id), notes = guitar.partNotes(p, shift)
    if (had) had.notes.push(...notes); else byKind.set(id, { id, kind, notes, program: p.program })
  }
  const sort = a => a.sort((x, y) => x.t - y.t || x.k - y.k)
  const all = [...byKind.values()].filter(p => p.notes.length >= 6).sort((a, b) => b.notes.length - a.notes.length)
  const kit = sort(hits(drums, KIT)), small = sort(hits(drums, PERC)), players = []
  if (kit.length) players.push({ id: 'drums', kind: 'drums', notes: kit })
  if (small.length >= 8) players.push({ id: 'perc', kind: 'perc', notes: small })
  const count = kind => players.filter(p => p.kind === kind).length, left = []
  for (const p of all) if (!count(p.kind) && players.length < most) players.push(p); else left.push(p)
  for (const p of left) {
    if (TWICE.has(p.kind) && count(p.kind) < 2 && players.length < most) { players.push(p); continue }
    const at = players.find(x => x.kind === p.kind) ?? players.find(x => x.kind === NEAR[p.kind])
    if (at) at.notes.push(...p.notes)
  }
  // a section of strings and a choir are more than one person
  for (const p of players.filter(p => p.kind === 'choir' || p.program >= 48 && p.kind === 'violin')) if (count(p.kind) < 2 && players.length < most) players.push({ ...p, id: p.id + 'b' })
  for (const p of players) sort(p.notes)
  return { players }
}

// ---------------------------------------------------------------- looking things up by time
/** Index of the last event that has begun at t, or -1. */
export function before(a, t) {
  let lo = 0, hi = a.length
  while (lo < hi) { const m = (lo + hi) >> 1; if (a[m].t <= t) lo = m + 1; else hi = m }
  return lo - 1
}
/** Notes that start together become one event: { t, d, v, k: lowest, top, all } */
export function together(notes, gap = 28) {
  const out = []
  for (const n of notes) {
    const g = out[out.length - 1]
    if (g && n.t - g.t < gap) { g.all.push(n); g.d = Math.max(g.d, n.d); g.v = Math.max(g.v, n.v); g.k = Math.min(g.k, n.k); g.top = Math.max(g.top, n.k) } else out.push({ t: n.t, d: n.d, v: n.v, k: n.k, top: n.k, all: [n] })
  }
  return out
}
/** Phrases, so that a player lifts the instrument in time and puts it down in a long rest. */
export function phrases(events, rest = 2600) {
  const out = []
  for (const e of events) {
    const p = out[out.length - 1], end = e.t + (e.d ?? 0)
    if (p && e.t - p.end < rest) p.end = Math.max(p.end, end); else out.push({ t: e.t, end })
  }
  return out
}

/** Shares hits between two hands. spots: name => [x, y, z]. Everybody plays uncrossed: the left side belongs to the left hand (+x). */
export function twoHands(events, spots) {
  const hand = { 1: [], '-1': [] }, last = { 1: { t: -1e4, x: 0.25 }, '-1': { t: -1e4, x: -0.25 } }
  const put = (s, e) => { const a = hand[s]; if (e.t - last[s].t < 45) return false; a.push(e); last[s] = { t: e.t, x: spots(e)[0] }; return true }
  for (let i = 0; i < events.length;) {
    const g = []
    let j = i
    while (j < events.length && events[j].t - events[i].t < 18) { if (!g.some(x => x.on === events[j].on && x.k === events[j].k)) g.push(events[j]); j++ }
    i = j
    if (g.length > 1) {
      g.sort((a, b) => spots(b)[0] - spots(a)[0])
      put(1, g[0])
      put(-1, g[g.length - 1])
      continue
    }
    const x = spots(g[0])[0], cost = s => { const wait = Math.max(50, g[0].t - last[s].t); return Math.abs(x - last[s].x) * 260 / wait + 130 / wait + Math.max(0, -s * x) * 2.2 }
    const s = cost(1) < cost(-1) ? 1 : -1
    if (!put(s, g[0])) put(-s, g[0])
  }
  return hand
}
