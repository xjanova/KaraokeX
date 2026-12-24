// Somebody has climbed a level or a rank or won a trophy: a card beside the song, or a big one while nobody sings.
import { S, h, fill, face, on, ui } from './core.js'
import * as stage from './stage.js'
import * as fx from './fx.js'

/** The picture of a trophy; a better grade shines more. */
export const cup = (t, cls = '') => h('img.cup', { class: cls, src: `img/trophies/${t.grade}.webp`, alt: '' })
/** Trophies in a row, the hardest first, with how many more there are. */
export const cups = (list, most) => [[...list].sort((a, b) => b.grade - a.grade).slice(0, most).map(t => h('div.won.card', cup(t), h('div', h('b', t.name), h('small.muted', t.text)))), list.length > most && h('span.muted', `และอีก ${list.length - most} ถ้วย`)]

export const root = h('div.cheer', { hidden: true })
const waiting = []
let timer = 0

const lines = m => [m.rank > 0 && `เลื่อนเป็นแรงก์ ${m.rank} ${m.title}`, m.level > 0 && `ขึ้นเลเวล ${m.level}`, m.trophies.length > 0 && `ได้โทรฟี่ ${m.trophies.map(t => t.name).slice(0, 2).join(', ')}${m.trophies.length > 2 ? ` และอีก ${m.trophies.length - 2}` : ''}`].filter(Boolean)

function next() {
  clearTimeout(timer)
  const m = waiting.shift()
  root.hidden = !m
  if (!m) { timer = 0; root.replaceChildren(); return }
  fill(root, h('section.panel.crest', face(m.person, m.name, m.avatar, 'huge'), h('h2', m.name), m.rank > 0 ? h('p.up', 'เลื่อนเป็นแรงก์ ', h('b', m.title)) : m.level > 0 && h('p.up', 'ขึ้น', h('b', `เลเวล ${m.level}`)), m.rank > 0 && m.level > 0 && h('p', `และขึ้นเลเวล ${m.level}`), m.trophies.length > 0 && h('div.cups', cups(m.trophies, 3))))
  fx.confetti(m.rank > 0 ? 160 : 70)
  if (m.rank > 0) for (let i = 0; i < 2 + m.rank / 2; i++) fx.firework(undefined, undefined, 1, i * 0.3)
  timer = setTimeout(next, 5000)
}

on('honour', m => {
  if (!stage.root.hidden) { stage.beside(h('div.feedcard.panel', face(m.person, m.name, m.avatar), h('div.grow', h('div.who', h('span.clip', m.name)), lines(m).map(t => h('div.what', t))), m.trophies[0] && cup(m.trophies[0]))); return }
  if (!ui('gifts')) return // a screen with a picture or nothing at all stays as it is
  waiting.push(m)
  if (waiting.length > 4) waiting.shift()
  if (!timer) timer = setTimeout(next, S.state.phase === 'result' ? 5000 : 100) // first the score, then this
})
on('song', () => { waiting.length = 0; next() })
