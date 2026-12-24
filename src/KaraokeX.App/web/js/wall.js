// What a screen for the audience shows beside the song: the wall of gifts, a picture of the house, and the line below the words.
import { S, h, fill, on, ui, scene, main, face, rankName, giftImage, icon, count } from './core.js'
import { userFile } from './host.js'
import { qr } from './gifts.js'
import * as video from './video.js'

const recent = []
let points = 0

const rank = (g, i) => h('div.rank.card', h('span.medalno', { class: 'm' + (i + 1) }, i + 1), face(g.person, g.name, g.avatar), h('div.grow.clip', g.name), h('b.num.row', icon('coin'), count(g.points)))
const givers = () => h('section.panel.crest', h('h2', 'สายเปย์คืนนี้'), S.givers.length ? S.givers.slice(0, 5).map(rank) : h('p.muted', 'ยังไม่มีใครส่งของขวัญ มาเป็นคนแรกกันค่ะ'))
/** Whoever is known for the highest rank here, from the second one on: with nothing but beginners there is nothing to show. */
const famous = () => { const best = [...S.people.values()].filter(p => p.rank > 1).sort((a, b) => b.rank - a.rank || b.level - a.level).slice(0, 3); return best.length ? h('section.panel.crest', h('h2', 'แรงก์สูงสุด'), best.map(p => h('div.rank.card', face(p.id, p.name, p.avatar), h('div.grow', h('div.clip', p.name), h('small.muted', rankName(p.rank)))))) : null }
const code = () => S.phone.on && S.phone.url ? h('section.panel.crest.scan', h('h2', 'ส่งของขวัญ'), qr(S.phone.url, 'สแกนเพื่อส่งของขวัญ'), h('p', 'สแกนด้วยมือถือ', h('br'), 'ต่อ Wi‑Fi เดียวกัน')) : null
const card = (m, i) => h('div.giftcard.panel', { class: (i ? '' : 'big') + (m.gold ? ' gold' : '') }, giftImage(m.gift), h('div.grow', h('div.row', face(m.person, m.from, m.avatar), h('b.clip', m.from)), h('div', `ส่ง${m.name}`, m.count > 1 && h('b.many', ` ×${m.count}`), !m.stage && m.receiver && ` ให้ ${m.receiver}`)))

export const root = h('div.wall', { hidden: true })
function wall() {
  if (root.hidden) return
  const now = S.state.phase !== 'idle' && S.state.now
  fill(root, h('header', h('h1', now ? ['ส่งกำลังใจให้ ', h('b', now.singer || now.title)] : 'ส่งของขวัญเข้าปาร์ตี้'), points > 0 && h('span.points.panel', icon('coin'), h('b.num', count(points)))),
    h('div.wallcols', code(), h('div.lastgifts', recent.length ? recent.slice(0, 5).map(card) : h('div.empty.panel', icon('gift'), h('p', 'รอของขวัญชิ้นแรกของคืนนี้'))), h('div.best', givers(), famous())))
}

/** A picture or sign of the house. */
export const sign = h('img.sign', { hidden: true, alt: '' })

/** Below the words: who sings next, and how to join in. Not on a film, on which nothing of ours may lie. */
export const foot = h('div.foot', { hidden: true })
let drawn = ''
function line() {
  const alone = ['camera', 'band'].includes(scene())
  const want = ui('foot') && !video.showing() && (alone || ['karaoke', 'singer'].includes(scene()) && ['singing', 'loading'].includes(S.state.phase))
  const url = want && S.phone.on ? S.phone.url : '', next = want ? S.queue.slice(0, 2) : []
  foot.hidden = !url && !next.length
  document.documentElement.toggleAttribute('data-foot', !foot.hidden)
  const key = JSON.stringify([url, next.map(q => q.uid)])
  if (foot.hidden || drawn === key) return
  drawn = key
  fill(foot, next.length > 0 && h('div.nextup.panel', icon('queue'), h('div.grow', h('small.muted', 'ต่อไป'), next.map(q => h('div.clip', h('b', q.title), (q.singer || q.artist) && ` · ${q.singer || q.artist}`)))), url && h('div.scanme.panel', qr(url, 'สแกนเพื่อส่งของขวัญ'), h('div', h('b', 'ส่งของขวัญ'), h('br'), 'และจองเพลง')))
}

export function draw() {
  if (main) return
  root.hidden = scene() !== 'gifts'
  const file = scene() === 'picture' && ui('picture') ? userFile(ui('picture')) : ''
  sign.hidden = !file
  if (file && sign.getAttribute('src') !== file) sign.src = file
  sign.style.objectFit = ui('pictureFit')
  wall()
  line()
}
on('gift', m => { recent.unshift(m); recent.length = Math.min(recent.length, 8); points = m.points; S.givers = m.givers ?? S.givers; wall() })
on('song', () => { points = 0 })
on('people', wall)
on('honour', wall)
