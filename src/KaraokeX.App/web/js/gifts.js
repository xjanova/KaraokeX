// The gift counter: choose, send, sound buttons, and the QR code for the guests' phones.
import { S, h, fill, icon, button, iconButton, choose, giftImage, count, on, ask, tell, toast, toggle } from './core.js'
import { qrcode } from '../vendor/qrcode.mjs'
import * as sheet from './sheet.js'
import { silver, topUp } from './coins.js'

export function qr(text, title = 'QR') {
  const q = qrcode(0, 'M')
  q.addData(text)
  q.make()
  const n = q.getModuleCount()
  let d = ''
  for (let r = 0; r < n; r++) for (let c = 0; c < n; c++) if (q.isDark(r, c)) d += `M${c + 3},${r + 3}h1v1h-1z`
  const ns = 'http://www.w3.org/2000/svg', svg = document.createElementNS(ns, 'svg'), back = document.createElementNS(ns, 'rect'), p = document.createElementNS(ns, 'path')
  svg.setAttribute('viewBox', `0 0 ${n + 6} ${n + 6}`)
  svg.setAttribute('class', 'qr')
  svg.setAttribute('role', 'img')
  svg.setAttribute('aria-label', title)
  back.setAttribute('width', n + 6)
  back.setAttribute('height', n + 6)
  back.setAttribute('fill', '#fff')
  p.setAttribute('d', d)
  p.setAttribute('fill', '#111')
  p.setAttribute('shape-rendering', 'crispEdges')
  svg.append(back, p)
  return svg
}

let chosen = 'garland', many = 1, from = '', to = ''
const tiles = h('div.gifts'), amount = h('output.num'), purse = h('div.pursechip'), send = button('ส่งเลย', 'gift', give, 'main big'), phoneBox = h('div.phonebox'), pads = h('div.pads'), sender = h('span.grow'), receiver = h('span.grow')
/** Coins of whoever sends: a person, or the house for the guests without a name. */
const have = () => from ? S.people.get(from)?.silver ?? 0 : S.state.coins
/** For a list to choose from: the singers of the house first, then the guests with their phones. */
const names = () => [...S.people.values()].sort((a, b) => b.listed - a.listed || a.name.localeCompare(b.name, 'th')).map(p => [p.id, p.listed ? p.name : `${p.name} (มือถือ)`])

function build() {
  const step = d => { many = Math.max(1, Math.min(99, many + d)); draw() }
  draw()
  phone()
  padRow()
  return {
    head: purse,
    body: [h('div.giftgrid', h('div.giftmain', tiles, h('div.padline', h('span.muted', 'เสียงประกอบ'), pads, iconButton('stop', 'หยุดเสียงประกอบ', () => tell('pad.stop'), 'small ghost'))),
      h('div.giftside', h('label.row.whom', h('span.muted', 'จาก'), sender), h('label.row.whom', h('span.muted', 'ให้'), receiver), h('div.step.wide', iconButton('minus', 'ลดจำนวน', () => step(-1), 'main'), amount, iconButton('plus', 'เพิ่มจำนวน', () => step(1), 'main'), button('10', null, () => { many = many < 10 ? 10 : Math.min(99, many + 10); draw() }, 'small')), send, phoneBox))],
    shown: draw,
  }
}
function draw() {
  fill(tiles, S.gifts.map(g => h('button.gift.card.can', { type: 'button', class: g.id === chosen ? 'pick' : '', 'aria-pressed': String(g.id === chosen), onclick: () => { chosen = g.id; draw() }, ondblclick: give }, giftImage(g.id), h('span.name', g.name), h('span.price.num', icon('coin'), g.price))))
  amount.textContent = `×${many}`
  people()
  money()
}
/** Who sends and who gets it. */
function people() {
  if (!S.people.has(from)) from = ''
  if (!S.people.has(to) || to === from) to = ''
  const all = names(), star = S.state.phase !== 'idle' && S.state.now?.singer
  fill(sender, choose([['', 'ผู้ชม (กระเป๋าของบ้าน)'], ...all], from, v => { from = v; people(); money() }, 'ผู้ส่งของขวัญ'))
  fill(receiver, choose([['', star ? `${star} (บนเวที)` : 'คนที่อยู่บนเวที'], ...all.filter(p => p[0] !== from)], to, v => { to = v }, 'ผู้รับของขวัญ'))
}
function money() {
  const g = S.gifts.find(x => x.id === chosen)
  fill(purse, h('span.muted', from ? S.people.get(from).name : 'กระเป๋าของบ้าน'), silver(have()), button('เติม', 'plus', () => topUp(from), 'small ghost'))
  send.querySelector('span').textContent = g ? `ส่ง ${count(g.price * many)} เหรียญ` : 'ส่งเลย'
  send.disabled = !g || have() < g.price * many
}
async function give() { try { await ask('gift', { gift: chosen, count: many, person: from, to }) } catch (e) { toast(e.message, 'error') } }
function padRow() { fill(pads, S.pads.map((p, i) => h('button.btn.small', { type: 'button', title: i < 8 ? `ปุ่ม ${i + 1}` : '', onclick: () => tell('pad', { id: p.id }) }, p.name))) }

/** On, off, and what to do when the phone cannot reach this PC. */
export function phonePanel(big) {
  const p = S.phone
  const sw = toggle(p.on, on => { sw.disabled = true; ask('phone', { on }).catch(e => toast(e.message, 'error')).finally(() => { sw.disabled = false }) }, 'ให้มือถือส่งของขวัญและจองเพลง')
  return [h('div.row', icon('phone'), h('span.grow', 'ส่งจากมือถือ'), sw),
    p.on && p.url ? h('div.qrrow', qr(p.url, 'สแกนเพื่อส่งของขวัญหรือจองเพลง'), h('div', h('p', 'สแกนด้วยมือถือที่ต่อ Wi‑Fi บ้านเดียวกัน'), big && h('p.muted.url', p.url), big && button('เปลี่ยน QR ใหม่', 'repeat', () => tell('phone', { on: true, renew: true }), 'small'), big && h('p.muted', 'ถ้ามือถือเปิดไม่ได้ ให้กด “อนุญาต” ในหน้าต่าง Windows Firewall แล้วสแกนใหม่'))) : p.problem ? h('p.muted', p.problem) : h('p.muted', 'เปิดแล้วแขกจะสแกน QR เพื่อส่งของขวัญและจองเพลงได้')]
}
function phone() { fill(phoneBox, phonePanel(false)) }

for (const what of ['state', 'people', 'person']) on(what, () => { if (sheet.name() !== 'gifts') return; if (!document.activeElement?.closest('.whom')) people(); money() }) // a list that is open stays open
on('phone', () => phone())
on('pads', () => padRow())
sheet.define('gifts', 'ส่งของขวัญ', 'bottom', build, { height: 'min(54%,30rem)' })
