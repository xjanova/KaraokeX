// The gift counter: choose, send, sound buttons, and the QR code for the guests' phones.
import { S, h, fill, icon, button, iconButton, choose, giftImage, count, on, ask, tell, toast, toggle } from './core.js'
import { qrcode } from '../vendor/qrcode.mjs'
import * as sheet from './sheet.js'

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

let chosen = 'garland', many = 1, from = ''
const tiles = h('div.gifts'), amount = h('output.num'), coins = h('b.num'), send = button('ส่งเลย', 'gift', give, 'main big'), phoneBox = h('div.phonebox'), pads = h('div.pads'), sender = h('span')

function build() {
  const step = d => { many = Math.max(1, Math.min(99, many + d)); draw() }
  draw()
  phone()
  padRow()
  return {
    head: h('div.coins.chip', h('b', icon('coin')), coins, button('เติม', 'plus', () => { tell('coins'); toast('เติม 1,000 เหรียญแล้ว (เหรียญเล่นในเครื่อง ไม่ใช่เงินจริง)') }, 'small ghost')),
    body: [h('div.giftgrid', h('div.giftmain', tiles, h('div.padline', h('span.muted', 'เสียงประกอบ'), pads, iconButton('stop', 'หยุดเสียงประกอบ', () => tell('pad.stop'), 'small ghost'))),
      h('div.giftside', h('label.row', h('span.muted', 'จาก'), sender), h('div.step.wide', iconButton('minus', 'ลดจำนวน', () => step(-1), 'main'), amount, iconButton('plus', 'เพิ่มจำนวน', () => step(1), 'main'), button('10', null, () => { many = many < 10 ? 10 : Math.min(99, many + 10); draw() }, 'small')), send, phoneBox))],
    shown: draw,
  }
}
function draw() {
  fill(tiles, S.gifts.map(g => h('button.gift.card.can', { type: 'button', class: g.id === chosen ? 'pick' : '', 'aria-pressed': String(g.id === chosen), onclick: () => { chosen = g.id; draw() }, ondblclick: give }, giftImage(g.id), h('span.name', g.name), h('span.price.num', icon('coin'), g.price))))
  const g = S.gifts.find(x => x.id === chosen)
  amount.textContent = `×${many}`
  coins.textContent = count(S.state.coins)
  send.querySelector('span').textContent = g ? `ส่ง ${count(g.price * many)} เหรียญ` : 'ส่งเลย'
  send.disabled = !g || S.state.coins < g.price * many
  fill(sender, choose([['', 'ผู้ชม'], ...S.singers.list.map(s => [s.id, s.name])], from, v => { from = v }, 'ผู้ส่งของขวัญ'))
}
async function give() {
  const p = S.singers.list.find(s => s.id === from)
  try { await ask('gift', { gift: chosen, count: many, from: p?.name ?? 'ผู้ชม', avatar: p?.avatar ?? 0 }) } catch (e) { toast(e.message, 'error') }
}
function padRow() { fill(pads, S.pads.map((p, i) => h('button.btn.small', { type: 'button', title: i < 8 ? `ปุ่ม ${i + 1}` : '', onclick: () => tell('pad', { id: p.id }) }, p.name))) }

/** On, off, and what to do when the phone cannot reach this PC. */
export function phonePanel(big) {
  const p = S.phone
  const sw = toggle(p.on, on => { sw.disabled = true; ask('phone', { on }).catch(e => toast(e.message, 'error')).finally(() => { sw.disabled = false }) }, 'ให้มือถือส่งของขวัญและจองเพลง')
  return [h('div.row', icon('phone'), h('span.grow', 'ส่งจากมือถือ'), sw),
    p.on && p.url ? h('div.qrrow', qr(p.url, 'สแกนเพื่อส่งของขวัญหรือจองเพลง'), h('div', h('p', 'สแกนด้วยมือถือที่ต่อ Wi‑Fi บ้านเดียวกัน'), big && h('p.muted.url', p.url), big && button('เปลี่ยน QR ใหม่', 'repeat', () => tell('phone', { on: true, renew: true }), 'small'), big && h('p.muted', 'ถ้ามือถือเปิดไม่ได้ ให้กด “อนุญาต” ในหน้าต่าง Windows Firewall แล้วสแกนใหม่'))) : p.problem ? h('p.muted', p.problem) : h('p.muted', 'เปิดแล้วแขกจะสแกน QR เพื่อส่งของขวัญและจองเพลงได้')]
}
function phone() { fill(phoneBox, phonePanel(false)) }

on('state', () => { if (sheet.name() === 'gifts') { coins.textContent = count(S.state.coins); const g = S.gifts.find(x => x.id === chosen); send.disabled = !g || S.state.coins < g.price * many } })
on('phone', () => phone())
on('pads', () => padRow())
sheet.define('gifts', 'ส่งของขวัญ', 'bottom', build, { height: 'min(54%,30rem)' })
