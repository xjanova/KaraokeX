// The free key, new versions, and who made what.
import { S, h, fill, icon, button, on, ask, tell, toast, dialog, toggle } from './core.js'
import * as sheet from './sheet.js'

const site = 'xman4289.com/products/karaokex'

// ---------------------------------------------------------------- the key
let box = null, news = null
const input = () => h('input.keyfield', { type: 'text', maxlength: '80', placeholder: 'FREE-XXXX-XXXX-XXXX-XXXX', 'aria-label': 'คีย์ไลเซนส์', spellcheck: 'false', autocomplete: 'off' })

const standard = ['กดแชร์ที่หน้าเว็บ มีบัญชี XMAN แล้วเชื่อมกับโปรแกรมในเครื่องนี้ ก็ได้ไลเซนส์ฟรีทันที', 'มีไลเซนส์แล้วร้องคาราโอเกะแบบวีดีโอของค่าย Metal-X ฟรี และอัปเดตเวอร์ชันฟรีตลอดชีพ', '1 บัญชีใช้ได้ทีละ 1 เครื่อง ย้ายไปเครื่องใหม่ได้', 'ร้องจากไฟล์เพลงของคุณเองได้ครบทุกอย่าง โดยไม่ต้องมีไลเซนส์', 'แพ็กเพลงของค่ายอื่นยังไม่เปิดขาย แสดงให้ดูก่อนเท่านั้น']
/** What a licence gives, in plain words. The text comes from the site; this one is shown until it has arrived. */
export const rules = () => h('ul.rules', (S.xman.rules?.length ? S.xman.rules : standard).map(r => h('li', icon('check'), h('span', r))))

let joined = () => {}
on('join', m => joined(m))
on('license.need', () => register())

export function register() {
  if (box?.isConnected) return
  const key = input(), note = h('p.keynote', { role: 'status' }), area = h('div.joinbox')
  let busy = false
  const say = (text, bad) => { note.classList.toggle('warn', !!bad); fill(note, text) }
  const done = () => { box.close(); toast('ได้ไลเซนส์แล้ว ขอบคุณที่ช่วยแชร์ KaraokeX') }
  const run = async (f, text) => {
    if (busy) return
    busy = true
    for (const b of box.querySelectorAll('.body button')) b.disabled = true
    say(text)
    try { await f() } catch (e) { say(e.message, true) }
    busy = false
    for (const b of box.querySelectorAll('.body button')) b.disabled = false
  }
  const start = () => { fill(area, button('แชร์และเชื่อมบัญชี XMAN', 'gift', join, 'main big')) }
  // the key is in use on another PC
  const other = move => {
    say('ไลเซนส์นี้ใช้อยู่กับเครื่องอื่น ย้ายมาเครื่องนี้ได้เลย เครื่องเดิมจะกลับไปเป็นแบบไม่มีไลเซนส์ แต่ยังร้องเพลงจากไฟล์ได้ตามปกติ')
    fill(area, h('div.wraprow', button('ย้ายมาเครื่องนี้', 'check', () => run(async () => { await move(); done() }, 'กำลังย้าย…'), 'main'), button('ยกเลิก', null, () => { say(''); start() })))
  }
  const join = () => run(async () => {
    const r = await ask('join')
    if (!r || !box.isConnected) return
    say('เปิดหน้าเว็บให้แล้ว กดแชร์ เข้าบัญชี XMAN แล้วกดยืนยัน หน้าต่างนี้จะเสร็จเอง')
    fill(area, h('div.joincode', h('small.muted', 'รหัสบนเว็บต้องตรงกับรหัสนี้'), h('b.num', r.code)), h('div.wraprow', button('เปิดหน้าเว็บอีกครั้ง', 'repeat', () => tell('join.page')), button('ยกเลิก', null, () => { tell('join.stop'); say(''); start() })))
  }, 'กำลังติดต่อเว็บ XMAN Studio…')
  joined = m => {
    if (!box.isConnected) return
    if (m.state === 'done') { done(); return }
    if (m.state === 'other') { other(() => ask('join.move')); return }
    start()
    say(m.state === 'expired' ? 'หมดเวลาแล้ว กดเชื่อมบัญชีใหม่อีกครั้งนะคะ' : m.text, true)
  }
  const send = () => run(async () => { const text = key.value, r = await ask('license.set', { key: text, move: false }); if (r?.other) other(() => ask('license.set', { key: text, move: true })); else done() }, 'กำลังตรวจคีย์…')
  key.addEventListener('keydown', e => { if (e.key === 'Enter') send() })
  start()
  box = dialog('ไลเซนส์ฟรี', [rules(), area, note,
    h('details.card', h('summary', 'มีคีย์อยู่แล้ว'), h('div.row', key, button('ใช้คีย์นี้', 'check', send))),
    h('div.row.end', button('ไว้ทีหลัง', null, () => box.close(), 'ghost')),
  ], { onclose: () => { joined = () => {}; tell('join.stop') } })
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
  const quick = u.installed && S.license.registered
  return [h('p', `มีเวอร์ชัน ${u.version} แล้ว ตอนนี้ใช้เวอร์ชัน ${S.version}`), u.notes && h('div.notes', u.notes.replace(/^#+\s*/gm, '').replace(/\*\*/g, '')),
    u.installed && !quick && h('p.muted', 'มีไลเซนส์ฟรีแล้วจะอัปเดตได้ในคลิกเดียวจากในโปรแกรม หรือโหลดตัวติดตั้งเองได้ที่หน้าเว็บ'),
    h('div.row.end', button('ไว้ทีหลัง', null, () => news.close()), u.installed && !quick && button('รับไลเซนส์ฟรี', 'gift', () => { news.close(); register() }), button(quick ? `อัปเดตเลย${mb(u.size)}` : 'เปิดหน้าดาวน์โหลด', 'save', () => tell('update.install'), 'main'))]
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
    l.registered ? h('p', 'ลงทะเบียนเครื่องนี้แล้ว ', h('span.num.muted', l.key)) : h('p', 'ยังไม่มีไลเซนส์ ร้องจากไฟล์ของคุณเองได้ครบทุกอย่างอยู่แล้ว'),
    l.registered && !l.video && h('p.muted', 'กำลังรอเว็บยืนยันสิทธิ์วีดีโอ ต่ออินเทอร์เน็ตไว้สักครู่'),
    rules(),
    h('div.wraprow', button(l.registered ? 'เปลี่ยนบัญชีหรือคีย์' : 'รับไลเซนส์ฟรี', 'gift', register, l.registered ? '' : 'main')),
    h('p.muted', 'ตอนตรวจไลเซนส์และเปิดเพลงจาก XMAN โปรแกรมส่งคีย์ รหัสเครื่องที่แปลงแล้ว (อ่านกลับไม่ได้) และเลขเวอร์ชันไปที่เว็บ XMAN Studio ไม่ส่งรายชื่อเพลงในเครื่องหรือเสียงร้อง วีดีโอบางเพลงเล่นผ่าน YouTube ซึ่งเป็นไปตามนโยบายของ YouTube'),
    h('p.muted', 'ภาพจากกล้องอยู่ในบ้านเท่านั้น กล้อง USB เปิดในเครื่องนี้ มือถือส่งภาพตรงมาที่จอผ่าน Wi‑Fi เดียวกัน การตัดฉากหลังทำในเครื่องนี้ โปรแกรมไม่บันทึกภาพและไม่ส่งภาพออกอินเทอร์เน็ต'),
    h('p.muted', 'ตอนใช้มือถือเป็นกล้อง เว็บ XMAN Studio ช่วยส่งข้อความสั้น ๆ ให้มือถือกับจอหากันเจอ ในนั้นมีชื่อกล้อง ขนาดภาพ และที่อยู่ของเครื่องใน Wi‑Fi บ้าน เว็บลบข้อความพวกนี้ภายในไม่กี่นาที และจำรหัสเครื่องที่แปลงแล้วไว้ขณะ QR ยังใช้ได้ ถ้าไม่อยากให้ผ่านเว็บ เลือก QR แบบไม่ต้องมีเน็ตได้'),
    h('h3', 'ขอบคุณ'),
    h('p.muted', 'เสียงดนตรีที่ให้มา: XMAN Karaoke GM ของ XMAN Studio ทำจากเสียงที่นักดนตรีหลายท่านเปิดให้ใช้ฟรี และ GeneralUser GS โดย S. Christian Collins · เสียงเอฟเฟกต์: สร้างด้วย ElevenLabs (elevenlabs.io) · วงดนตรี 3 มิติ: three.js · ตัดฉากหลังกล้อง: Google MediaPipe · แบบอักษรจาก Google Fonts (SIL OFL) · เสียงเข้าออก: NAudio · รายละเอียดอยู่ในไฟล์ THIRD-PARTY-NOTICES.txt ข้างโปรแกรม'),
    h('p.muted', site),
  ]
}
