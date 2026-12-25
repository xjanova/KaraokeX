// Which microphone is in use, what is wrong with it, and a window that shows which input carries the voice.
import { S, h, fill, icon, button, on, ask, tell, toast, dialog, clamp, main } from './core.js'

/** What is wrong with the microphone, in words; empty when it works. */
export function trouble(m = S.state.mic) {
  if (m.state === 'on') return ''
  if (m.state === 'off') return 'ปิดไมค์อยู่ กดปุ่มไมค์เพื่อร้องและรับคะแนน'
  if (m.state === 'denied') return 'Windows ไม่อนุญาตให้ใช้ไมค์'
  if (m.state === 'busy') return 'โปรแกรมอื่นใช้ไมค์อยู่'
  if (m.state !== 'silent') return 'ไม่พบไมค์ เสียบไมค์แล้วจะใช้ได้ทันที'
  return m.fault === 'muted' ? 'ไมค์ถูกปิดเสียงอยู่ใน Windows' : m.fault === 'volume' ? 'ระดับเสียงไมค์ใน Windows เป็น 0' : 'ไมค์เงียบสนิท ตรวจปุ่มปิดเสียงที่ตัวไมค์หรือหูฟัง'
}
/** The microphone is wanted but nothing can be heard. */
export const broken = (m = S.state.mic) => !!m.on && !['on', 'off', undefined].includes(m.state)

/** One line for the settings: the name of the microphone and how it is doing. */
export function status() {
  const text = h('span.grow'), e = h('div.opt.micstate', text, button('หาไมค์ที่มีเสียง', 'search', find))
  e.draw = (m = S.state.mic) => { const bad = trouble(m); fill(text, bad || 'ไมค์ทำงานปกติ มีเสียงเข้า', m.name && h('small.muted', m.name)); e.classList.toggle('bad', broken(m)) }
  e.draw()
  lines.add(new WeakRef(e))
  return e
}
const lines = new Set()

/** How long the voice takes to the speakers, as the sound card reports it. */
export function delay() {
  const e = h('p.muted', { hidden: true })
  const look = async () => {
    const ms = await ask('mic.get').then(m => m.delay, () => 0)
    e.hidden = !(ms > 0)
    e.textContent = `เสียงร้องจากไมค์ถึงลำโพงใช้เวลา ${ms} ms${ms > 60 ? ' ถ้ารู้สึกช้า ให้ปิด “เครื่องช้า: ใช้บัฟเฟอร์ยาวขึ้น” ในหน้าตั้งค่า และเลี่ยงลำโพงบลูทูธ' : ''}`
  }
  look()
  const timer = setInterval(() => e.isConnected ? look() : clearInterval(timer), 3000)
  return e
}

let box = null, rows = new Map()
export function find() {
  if (box?.isConnected || !main) return
  const list = h('div.inputs', h('div.spinner'))
  box = dialog('หาไมค์', [h('p', 'พูดหรือร้องใส่ไมค์ แล้วดูว่าช่องไหนขยับ กด “ใช้ตัวนี้” ที่ช่องนั้น'), list,
    h('p.muted', 'ไม่มีช่องไหนขยับเลย? ดูปุ่มปิดเสียงที่ตัวไมค์หรือหูฟัง บางรุ่นพับก้านไมค์ขึ้นคือปิดเสียง ถ้าเสียบไมค์กับการ์ดเสียง ให้เลือกช่องนั้นเป็น “ไมค์” ในโปรแกรมของการ์ดด้วย เช่น การ์ด Creative ที่ใช้รูไมค์ร่วมกับ Line-In'),
    h('div.row.end', S.state.mic.on && button('ปิดไมค์', 'micoff', () => { tell('mic', { on: false }); box.close() }), button('เสร็จแล้ว', 'check', () => box.close(), 'main', { autofocus: true }))],
  { wide: true, onclose: () => { rows = new Map(); box = null; tell('mic.find', { on: false }) } })
  box.list = list
  listen()
}
/** The same list inside another page. Returns what ends the listening. */
export function inline(list) {
  const here = box = { list, get isConnected() { return list.isConnected }, close: () => fill(list, h('div.empty', icon('micoff'), h('p', 'หยุดฟังแล้ว'), button('ฟังอีกครั้ง', 'repeat', listen))) }
  fill(list, h('div.spinner'))
  listen()
  return () => { if (box !== here) return; rows = new Map(); box = null; tell('mic.find', { on: false }) }
}
async function listen() {
  const here = box
  let all
  try { all = await ask('mic.find', { on: true }) } catch (e) { if (box === here) fill(here.list, h('p', e.message)); return }
  if (box !== here) { if (!box) tell('mic.find', { on: false }); return }
  rows = new Map(all.map(d => [d.id, row(d)]))
  fill(here.list, all.length ? [...rows.values()].map(r => r.e) : h('div.empty', icon('micoff'), h('p', 'ไม่พบไมค์ในเครื่องนี้ เสียบแล้วจะขึ้นเองที่นี่')))
}
function row(d) {
  const r = { since: performance.now(), seen: 0, top: 0 }
  r.bar = h('i')
  r.text = h('small.muted', 'กำลังฟัง…')
  const act = async (cmd, done) => { try { await ask(cmd, { id: d.id }); toast(done); if (cmd === 'mic.use') S.options.micDevice = d.id } catch (e) { toast(e.message, 'error') } listen() }
  r.e = h('div.input.card', { class: d.used ? 'pick' : '' }, icon('mic'), h('div.grow', h('div.clip', d.name, d.standard && h('small.muted', ' (ค่าหลักของ Windows)')), h('div.gauge.live', r.bar), r.text),
    (d.muted || d.zero) && button('เปิดเสียงใน Windows', 'sound', () => act('mic.open', 'เปิดเสียงช่องนี้ให้แล้ว ลองพูดดูนะ')),
    d.used ? h('b.using', icon('check'), 'ใช้อยู่') : button('ใช้ตัวนี้', 'check', () => act('mic.use', 'เปลี่ยนไมค์ให้แล้ว')))
  r.closed = d.muted ? 'ถูกปิดเสียงอยู่ใน Windows' : d.zero ? 'ระดับเสียงใน Windows เป็น 0' : ''
  return r
}
on('inputs', m => {
  if (!box) return
  if (m.over) { box.close(); return }
  const now = performance.now()
  for (const x of m.list) {
    const r = rows.get(x.id)
    if (!r) continue
    r.top = Math.max(clamp((x.db + 62) / 56, 0, 1), r.top - 0.06)
    r.bar.style.transform = `scaleX(${r.top})`
    if (x.db > -100) r.seen = now
    const text = x.state === 'opening' ? 'กำลังฟัง…' : x.state === 'busy' ? 'โปรแกรมอื่นใช้อยู่' : x.state === 'denied' ? 'Windows ไม่อนุญาตให้ใช้ไมค์' : x.state !== 'on' ? 'เปิดช่องนี้ไม่ได้' :
      r.closed || (r.seen && now - r.seen < 1500 ? 'มีสัญญาณเข้า' : now - r.since > 1500 ? 'เงียบสนิท ไม่มีสัญญาณเลย' : 'กำลังฟัง…')
    if (r.text.textContent !== text) r.text.textContent = text
  }
})
on('devices', () => { if (box) listen() })

let told = ''
export function check(m = S.state) {
  for (const x of lines) { const e = x.deref(); e ? e.draw(m.mic) : lines.delete(x) }
  if (m.mic?.state === 'on') told = ''
  if (!main || m.mic?.state !== 'silent' || told === m.mic.name || document.querySelector('.setup')) return // the set-up shows it on its own page
  told = m.mic.name
  if (!box) toast(`${trouble(m.mic)} กดปุ่มไมค์ด้านล่างเพื่อหาไมค์ที่มีเสียง`, 'error')
}
on('state', check)
