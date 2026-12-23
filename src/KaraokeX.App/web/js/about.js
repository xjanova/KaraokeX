// The free key, new versions, and who made what.
import { S, h, fill, icon, button, on, ask, tell, toast, dialog, toggle } from './core.js'
import * as sheet from './sheet.js'

const site = 'xman4289.com/products/karaokex'

// ---------------------------------------------------------------- the key
let box = null, news = null
const input = () => h('input.keyfield', { type: 'text', maxlength: '80', placeholder: 'FREE-XXXX-XXXX-XXXX-XXXX', 'aria-label': 'คีย์ไลเซนส์', spellcheck: 'false', autocomplete: 'off' })

export function register() {
  if (box?.isConnected) return
  const key = input(), note = h('p.keynote', { role: 'status' }), row = h('div.row.end')
  let busy = false
  const send = async move => {
    if (busy) return
    busy = true
    for (const b of row.children) b.disabled = true
    fill(note, 'กำลังลงทะเบียน…')
    note.classList.remove('warn')
    try {
      const r = await ask('license.set', { key: key.value, move })
      if (r?.other) {
        fill(note, 'คีย์นี้ลงทะเบียนไว้กับเครื่องอื่น ย้ายมาใช้เครื่องนี้ได้เลย เครื่องเดิมจะกลับไปเป็นแบบยังไม่ลงทะเบียน แต่ยังร้องเพลงได้ตามปกติ')
        fill(row, button('ยกเลิก', null, () => box.close()), button('ย้ายมาเครื่องนี้', 'check', () => send(true), 'main'))
      } else { box.close(); toast('ลงทะเบียนแล้ว ขอบคุณที่ช่วยแชร์ KaraokeX') }
    } catch (e) { note.classList.add('warn'); fill(note, e.message) }
    busy = false
    for (const b of row.children) b.disabled = false
  }
  key.addEventListener('keydown', e => { if (e.key === 'Enter') send(false) })
  key.addEventListener('input', () => { if (!busy) usual() })
  const usual = () => { fill(note); fill(row, button('ไว้ทีหลัง', null, () => box.close()), button('ลงทะเบียน', 'check', () => send(false), 'main')) }
  usual()
  box = dialog('รับไลเซนส์ฟรี', [
    h('p', 'KaraokeX ใช้ฟรีทุกความสามารถ ขอแค่ช่วยกดแชร์ให้เพื่อนรู้จัก แล้วรับคีย์ฟรีมาลงทะเบียนเครื่องนี้'),
    h('ol.steps', h('li', h('span.grow', 'เปิดหน้าเว็บ แล้วกดแชร์'), button('รับไลเซนส์ฟรี (กดแชร์)', 'gift', () => tell('license.page'), 'main')), h('li', h('label.grow', 'วางคีย์ที่ได้ตรงนี้', key))),
    note, row,
  ])
}

// a song may be started from a phone while a window is open: the words come first
on('state', m => { if (m.phase !== 'idle') { box?.close(); if (!(S.update.percent >= 0)) news?.close() } })

/** A friendly word when the program starts, never during a song. */
export function remind() {
  setTimeout(() => {
    if (S.license.registered || S.state.phase !== 'idle' || document.getElementById('layer').firstChild || sheet.name()) return
    register()
  }, 2500)
}

// ---------------------------------------------------------------- new versions
const mb = n => n > 0 ? ` (${Math.round(n / 1048576)} MB)` : ''
function updateBody() {
  const u = S.update
  if (u.percent >= 0) return [h('p', `กำลังดาวน์โหลดเวอร์ชัน ${u.version} … ${u.percent}%`), h('div.gauge', h('i', { style: { width: u.percent + '%' } })), h('p.muted', 'เสร็จแล้วโปรแกรมจะปิด ติดตั้ง และเปิดขึ้นมาใหม่เอง เพลงและการตั้งค่าอยู่ครบ'), h('div.row.end', button('ยกเลิก', null, () => tell('update.stop')))]
  return [h('p', `มีเวอร์ชัน ${u.version} แล้ว ตอนนี้ใช้เวอร์ชัน ${S.version}`), u.notes && h('div.notes', u.notes.replace(/^#+\s*/gm, '').replace(/\*\*/g, '')),
    h('div.row.end', button('ไว้ทีหลัง', null, () => news.close()), button(u.installed ? `อัปเดตเลย${mb(u.size)}` : 'เปิดหน้าดาวน์โหลด', 'save', () => tell('update.install'), 'main'))]
}
export function update() {
  if (news?.isConnected || !S.update.version) return
  news = dialog('มีเวอร์ชันใหม่', updateBody())
}
on('update', m => {
  const had = S.update?.version
  S.update = m.update
  if (news?.isConnected) { if (m.update.version) fill(news.querySelector('.body'), updateBody()); else news.close() }
  else if (m.update.version && m.update.version !== had && sheet.name() !== 'settings') toast(`มีเวอร์ชัน ${m.update.version} แล้ว อัปเดตได้ที่ ตั้งค่า › เกี่ยวกับ`)
  redraw()
})
on('license', m => { S.license = m.license; redraw() })

// ---------------------------------------------------------------- the page in the settings
let redraw = () => {}
export const changed = f => { redraw = f }
export function page() {
  const l = S.license, u = S.update
  const look = async () => { try { S.update = await ask('update.check'); if (S.update.version) update(); else toast('ใช้เวอร์ชันล่าสุดอยู่แล้ว') } catch (e) { toast(e.message, 'error') } }
  return [
    h('div.aboutcard.card', h('img', { src: 'img/icon.png', alt: '', width: 72, height: 72 }), h('div.grow', h('b', 'KaraokeX'), h('div.num', `เวอร์ชัน ${S.version} · build ${S.build}`), h('small.muted', 'โดย XMAN Studio')), l.registered && h('span.tag', 'ไลเซนส์ฟรี')),
    h('div.wraprow', button(u.version ? `อัปเดตเป็น ${u.version}` : 'ตรวจหาเวอร์ชันใหม่', u.version ? 'save' : 'repeat', u.version ? update : look, u.version ? 'main' : ''), button('หน้าโปรแกรม', 'home', () => tell('product.page'))),
    h('h3', 'ไลเซนส์'),
    l.registered ? h('p', 'ลงทะเบียนเครื่องนี้แล้ว ', h('span.num.muted', l.key)) : h('p', 'ใช้ได้ครบทุกอย่างอยู่แล้ว ลงทะเบียนเพื่อไม่ให้หน้าต่างเชิญแชร์ขึ้นมาตอนเปิดโปรแกรม'),
    h('div.wraprow', button(l.registered ? 'เปลี่ยนคีย์' : 'รับไลเซนส์ฟรี', 'gift', register, l.registered ? '' : 'main')),
    h('p.muted', 'ตอนลงทะเบียน โปรแกรมส่งคีย์ รหัสเครื่องที่แปลงแล้ว (อ่านกลับไม่ได้) และเลขเวอร์ชันไปที่เว็บ XMAN Studio เท่านั้น ไม่ส่งชื่อ เพลง หรือเสียงร้อง'),
    h('h3', 'ขอบคุณ'),
    h('p.muted', 'เสียงดนตรีที่ให้มา: GeneralUser GS โดย S. Christian Collins · วงดนตรี 3 มิติ: three.js · แบบอักษรจาก Google Fonts (SIL OFL) · เสียงเข้าออก: NAudio · รายละเอียดอยู่ในไฟล์ THIRD-PARTY-NOTICES.txt ข้างโปรแกรม'),
    h('p.muted', site),
  ]
}
