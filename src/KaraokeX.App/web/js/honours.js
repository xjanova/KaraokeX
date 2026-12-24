// Ranks, levels and trophies: everybody of this party, and for each what comes next.
import { S, h, fill, icon, button, choose, face, avatar, count, on, ask, tell, toast, dialog, confirm, main } from './core.js'
import * as sheet from './sheet.js'
import * as coins from './coins.js'
import * as gold from './gold.js'
import { qr } from './gifts.js'
import { edit } from './songs.js'
import { cup } from './cheer.js'

let tab = 'people', who = '', word = '', turn = 0, drawn = ''
const body = h('div.pane')
const wishes = h('span.badge.inline', { hidden: true })
const tabs = h('div.tabs', { role: 'tablist' }, [['people', 'แรงก์ของทุกคน', 'trophy'], ['coins', 'เหรียญเงิน', 'coin'], ['gold', 'เหรียญทอง', 'star']].map(([v, text, ic]) => h('button', { type: 'button', role: 'tab', 'data-v': v, onclick: () => go(v) }, icon(ic), text, v === 'coins' && wishes)))

/** Opens the page about a person, or the list of everybody. */
export function show(id = '') { tab = 'people'; who = id; sheet.name() === 'honours' ? draw(true) : sheet.open('honours') }
export function go(v) { tab = v; who = ''; draw(true) }

async function draw(top) {
  if (tab === 'gold' && !S.gold.offered) tab = 'people'
  for (const t of tabs.children) { t.classList.toggle('on', t.dataset.v === tab); t.setAttribute('aria-selected', String(t.dataset.v === tab)); t.hidden = t.dataset.v === 'gold' && !S.gold.offered }
  const mine = ++turn, at = top ? 0 : body.scrollTop
  if (tab !== 'people') { drawn = ''; fill(body, tab === 'gold' ? gold.page() : coins.page()); body.scrollTop = at; return }
  let about
  try { about = await ask(who ? 'person' : 'people', who ? { person: who } : {}) } catch (e) { if (mine !== turn) return; if (who) { toast(e.message, 'error'); show() } else fill(body, h('p', e.message)); return }
  if (mine !== turn) return
  const now = JSON.stringify([who, about, S.phone.on, S.gold.url])
  if (now === drawn) return
  drawn = now
  fill(body, who ? person(about) : everybody(about))
  body.scrollTop = at
}
let soon = 0
/** Something has changed: draw again, but only once for a row of changes, and never while nobody looks. */
function later() { clearTimeout(soon); soon = setTimeout(() => { if (sheet.name() === 'honours' && tab === 'people' && !body.contains(document.activeElement?.closest('input'))) draw() }, 250) }

const bar = (have, from, to) => h('div.gauge', h('i', { style: { width: (to > from ? Math.max(2, Math.min(100, (have - from) / (to - from) * 100)) : 100) + '%' } }))

// ---------------------------------------------------------------- everybody

function everybody(list) {
  const rows = h('div.people'), fits = p => p.name.toLowerCase().includes(word.trim().toLowerCase())
  const lines = () => fill(rows, list.filter(fits).map((p, i) => h('button.item.card.can', { type: 'button', onclick: () => show(p.id) }, face(p.id, p.name, p.avatar), h('div.names', h('div.t.clip', p.name, p.here && h('i.here', { title: 'เปิดหน้ามือถืออยู่' })), h('div.a.clip', `${p.title} · เลเวล ${p.level}`)),
    h('span.fact.num', { title: 'โทรฟี่' }, icon('trophy'), p.trophies), h('span.fact.num', { title: 'แต้มของขวัญที่ได้รับ' }, icon('gift'), count(p.points)))))
  lines()
  return [list.length ? null : h('div.empty', icon('trophy'), h('p', 'ยังไม่มีใครในรายชื่อ'), h('small', 'เพิ่มชื่อผู้ร้องที่คิวเพลง หรือให้แขกสแกน QR แล้วใส่ชื่อ ทุกคนจะมีเลเวล แรงก์ และโทรฟี่เป็นของตัวเอง')),
    list.length > 8 && h('input', { type: 'search', placeholder: 'หาชื่อ', 'aria-label': 'หาชื่อ', value: word, oninput: e => { word = e.target.value; lines() } }), rows,
    h('details.card', { open: list.length < 4 }, h('summary', 'แรงก์ทั้ง 10 ระดับ'), h('p.muted', 'ร้องเพลงได้คะแนนเท่าไร เลเวลก็ขึ้นตามนั้น ส่วนแรงก์ขึ้นตามของขวัญที่ได้รับ 1 เหรียญเท่ากับ 1 แต้ม'),
      h('div.ladder', S.ranks.map(r => h('div', h('span.face.framed', avatar('', r.rank > 8 ? r.rank - 8 : r.rank), h('img.frame', { src: `img/ranks/${r.rank}.webp`, alt: '' })), h('b', r.name), h('small.muted.num', r.points ? `${count(r.points)} แต้ม` : 'เริ่มที่นี่')))))]
}

// ---------------------------------------------------------------- one person

function person(p) {
  const c = p.card, lv = p.level, rk = p.rank
  const facts = [['ร้องจบ', p.songs, 'เพลง'], ['มาร้อง', p.nights, 'คืน'], ['คะแนนดีที่สุด', p.best, ''], ['ห้าดาว', p.stars, 'เพลง'], ['แชมป์', p.champion, 'คืน'], ['ได้ของขวัญ', p.got, 'ชิ้น'], ['ส่งของขวัญ', p.gave, 'ชิ้น'], ['คนส่งให้', p.fans, 'คน']]
  return [
    h('div.row', button('ทุกคน', 'back', () => show(), 'small ghost'), h('span.grow'), button('QR รับของขวัญ', 'gift', () => gate(c), 'small'), button('ผูกมือถือ', 'phone', () => pair(c), 'small')),
    h('section.person.card', face(c.id, c.name, c.avatar, 'huge'), h('div.grow',
      h('h2.clip', c.name), h('div.row.line', h('b.grow.clip', `แรงก์ ${rk.rank} ${rk.title}`), h('span.muted.num', `${count(rk.points)} แต้ม`)), bar(rk.points, rk.from, rk.next), h('small.muted.num', rk.next ? `อีก ${count(rk.next - rk.points)} แต้มของขวัญ ถึง “${rk.coming}”` : 'แรงก์สูงสุดแล้ว'),
      h('div.row.line', h('b.grow', `เลเวล ${lv.level}`), h('span.muted.num', `${count(lv.xp)} EXP`)), bar(lv.xp, lv.from, lv.next), h('small.muted.num', `อีก ${count(lv.next - lv.xp)} EXP ถึงเลเวล ${lv.level + 1}`))),
    h('div.card.purse', coins.silver(c.silver, 'large'), h('div.grow', h('b', 'เหรียญเงิน'), h('small.muted', c.phone ? 'ใช้ส่งของขวัญจากมือถือของตัวเองได้' : 'ผูกมือถือแล้วใช้ส่งของขวัญเองได้')), button('เติมเหรียญ', 'plus', () => coins.topUp(c.id), 'small')), gold.line(c),
    p.same.length > 0 && h('div.card.same', icon('user'), h('div.grow', h('b', `มีชื่อ “${c.name}” อีก ${p.same.length} รายการ`), h('small.muted', 'ถ้าเป็นคนเดียวกัน รวมกันได้ เลเวล แรงก์ และเหรียญจะบวกเข้าด้วยกัน')), button('รวมชื่อ', null, () => merge(c, p.same.map(x => [x.id, label(x)])), 'small')),
    h('div.numbers', facts.map(([text, n, unit]) => h('div', h('small.muted', text), h('b.num', count(n)), h('small.muted', unit)))),
    p.missions.map(g => { const won = g.list.filter(t => t.won).length; return [h('h3.row', h('span.grow', g.name), h('span.muted.num', `${won}/${g.list.length}`)), h('div.missions', g.list.map(mission))] }),
    h('h3', 'จัดการชื่อนี้'), h('div.wraprow', button(c.listed ? 'แก้ชื่อและรูป' : 'เก็บไว้ในรายชื่อผู้ร้อง', c.listed ? 'user' : 'plus', () => edit(c), 'small'), S.people.size > 1 && button('รวมกับอีกชื่อ', null, () => merge(c, others(c).map(x => [x.id, label(x)])), 'small'), button('ลบคนนี้', 'trash', () => remove(c), 'small danger'))]
}
const mission = t => h('div.mission.card', { class: t.won ? 'won' : '' }, cup(t), h('div.grow', h('b', t.name), h('small.muted', t.text), t.won ? h('small.num', 'ได้เมื่อ ' + t.won.split('-').reverse().join('/')) : t.goal > 1 ? h('div.row.line', bar(t.have, 0, t.goal), h('small.muted.num', `${count(t.have)}/${count(t.goal)}`)) : null))

const others = c => [...S.people.values()].filter(p => p.id !== c.id).sort((a, b) => a.name.localeCompare(b.name, 'th'))
const label = p => `${p.name} · เลเวล ${p.level}${p.listed ? '' : p.phone ? ' · มือถือ' : ''}`

/** The code others scan to give this person something. */
function gate(c) {
  const box = h('div.scanbox'), look = () => fill(box, S.phone.on && S.phone.url ? [qr(`${S.phone.url}?to=${c.id}`, `สแกนเพื่อส่งของขวัญให้ ${c.name}`), h('p', 'สแกนด้วยมือถือที่ต่อ Wi‑Fi เดียวกัน แล้วเลือกของขวัญได้เลย')]
    : [h('p', 'ต้องเปิดหน้าสำหรับมือถือก่อน'), button('เปิดหน้ามือถือ', 'phone', () => tell('phone', { on: true }), 'main')])
  look()
  const off = on('phone', look), d = dialog(`ส่งของขวัญให้ ${c.name}`, [face(c.id, c.name, c.avatar, 'huge'), box], { onclose: off })
  d.classList.add('scan')
}

/** The code that makes the phone which scans it the phone of this person. */
async function pair(c) {
  if (!S.phone.on) { if (!await confirm('เปิดหน้าสำหรับมือถือไหม', 'ต้องเปิดก่อนถึงจะผูกมือถือได้ มือถือกับเครื่องนี้ต้องต่อ Wi‑Fi เดียวกัน', 'เปิด')) return; try { await ask('phone', { on: true }) } catch (e) { toast(e.message, 'error'); return } }
  const code = await coins.asHost('person.pair', { person: c.id })
  if (!code) return
  const d = dialog(`ผูกมือถือกับ ${c.name}`, h('div.scanbox', qr(code.url, 'สแกนเพื่อผูกมือถือ'), h('p', `ให้ ${c.name} สแกนด้วยมือถือของตัวเอง`), h('p.muted', 'มือถือเครื่องนั้นจะใช้เลเวล แรงก์ โทรฟี่ และเหรียญของชื่อนี้ ใช้ได้เครื่องเดียว ภายใน 10 นาที')), { onclose: () => { off(); clearTimeout(end) } })
  const off = on('paired', m => { if (m.person === c.id) { d.close(); toast(`ผูกมือถือกับ ${c.name} แล้ว`) } }), end = setTimeout(() => d.close(), code.seconds * 1000)
  d.classList.add('scan')
}

function merge(c, list) {
  let from = list[0][0]
  const d = dialog('รวมสองชื่อเป็นคนเดียว', [h('p', 'เลเวล แรงก์ โทรฟี่ และเหรียญของชื่อที่เลือก จะย้ายมารวมกับ ', h('b', c.name), ' แล้วชื่อนั้นจะหายไป รวมแล้วแยกกลับไม่ได้'), choose(list, from, v => { from = v }, 'ชื่อที่จะรวมเข้ามา'),
    h('div.row.end', button('ยกเลิก', null, () => d.close()), button('รวมเลย', 'check', async () => { d.close(); if (await coins.asHost('person.merge', { from, into: c.id })) toast('รวมชื่อแล้ว') }, 'main'))])
}

async function remove(c) {
  if (!await confirm(`ลบ ${c.name} ไหม`, `เลเวล ${c.level} โทรฟี่ ${c.trophies} ถ้วย และเหรียญ ${count(c.silver)} เหรียญจะหายไป เอากลับคืนไม่ได้`, 'ลบถาวร', true)) return
  if (await coins.asHost('person.delete', { person: c.id })) { toast('ลบแล้ว'); show() }
}

// ---------------------------------------------------------------- staying up to date

const badge = () => { wishes.hidden = !S.coins.wishes.length; wishes.textContent = S.coins.wishes.length }
const paid = () => { if (sheet.name() === 'honours' && tab === 'gold') gold.draw() }
on('people', () => { later(); paid() })
on('phone', later)
on('person', m => { if (!who || m.person.id === who) later(); paid() })
on('gold', () => { if (sheet.name() !== 'honours') return; if (tab === 'gold' && S.gold.offered) gold.draw(); else draw() })
on('coins', () => { badge(); if (sheet.name() === 'honours' && tab === 'coins') coins.draw() })
on('state', () => { if (sheet.name() === 'honours' && tab === 'coins') coins.draw() })
if (main) document.addEventListener('click', e => { const f = e.target.closest?.('.face.framed'); if (f?.person && !f.closest('button,.shade')) show(f.person) })
sheet.define('honours', 'แรงก์และโทรฟี่', 'right', () => ({ body: [tabs, body], shown: () => { badge(); if (!who && S.coins.wishes.length) tab = 'coins'; draw(true); ask('gold').catch(() => { }) } }), { width: '46rem', wide: true })
