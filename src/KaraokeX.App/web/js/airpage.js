// The page on which the user goes live: where to, with which key, what the audience sees.
import { S, h, icon, button, toggle, segments, ask, tell, toast, confirm, time } from './core.js'

const sites = {
  youtube: ['YouTube', 'YT', '#ff0033', ['กด “เปิดหน้าเว็บ” แล้วเข้าบัญชีของช่อง', 'เลือก “สตรีม” แล้วคัดลอก “คีย์สตรีม”', 'วางคีย์ในช่องด้านบน แล้วกดเริ่มถ่ายทอดสดในโปรแกรมนี้'], 'ช่องที่ไม่เคยไลฟ์ต้องขอเปิดใช้ก่อน และอาจต้องรอถึง 24 ชั่วโมง'],
  facebook: ['Facebook', 'f', '#1877f2', ['กด “เปิดหน้าเว็บ” แล้วเลือกโปรไฟล์ เพจ หรือกลุ่ม', 'เลือก “ซอฟต์แวร์สตรีมมิง” แล้วคัดลอก “คีย์สตรีม”', 'วางคีย์ แล้วกดเริ่มถ่ายทอดสดในโปรแกรมนี้', 'รอให้ภาพขึ้นบนหน้า Facebook แล้วกด “ถ่ายทอดสด” ที่นั่นอีกครั้ง'], 'ถ้าไม่กดในข้อสุดท้าย คนดูจะยังไม่เห็น'],
  tiktok: ['TikTok', 'TT', '#111', ['กด “เปิดหน้าเว็บ” แล้วเข้าบัญชี', 'คัดลอก “Server URL” และ “Stream key” มาวางคนละช่อง', 'เลือกภาพแนวตั้งด้านล่าง แล้วกดเริ่มถ่ายทอดสด'], 'TikTok ให้คีย์เฉพาะบางบัญชี ถ้าหน้าเว็บไม่มีคีย์ แปลว่าบัญชีนั้นยังใช้โปรแกรมภายนอกไลฟ์ไม่ได้'],
  other: ['ปลายทางอื่น', 'RTMP', '#6b5bd6', ['คัดลอกที่อยู่เซิร์ฟเวอร์ (rtmp:// หรือ rtmps://) และคีย์จากเว็บที่จะไลฟ์'], ''],
}
const faults = { refused: 'ไม่รับคีย์นี้ คัดลอกคีย์ใหม่จากหน้าเว็บ', certificate: 'ใบรับรองของเซิร์ฟเวอร์ไม่ถูกต้อง', unreachable: 'ติดต่อเซิร์ฟเวอร์ไม่ได้ ตรวจอินเทอร์เน็ต', timeout: 'เซิร์ฟเวอร์ไม่ตอบ', closed: 'การเชื่อมต่อหลุด', picture: 'ไม่มีภาพส่งออกมา' }
const nameOf = p => sites[p.kind][0]
let help = '', busy = false

function stateOf(p) {
  if (!S.air.on || !p.state) return ['muted', p.key ? 'เก็บคีย์ไว้ในเครื่องนี้แล้ว' : 'ยังไม่ได้ใส่คีย์']
  if (p.state === 'live') return ['onair', ['กำลังส่ง', time(p.seconds), p.kbps && `${(p.kbps / 1000).toFixed(1)} Mbps`, p.dropped > 0 && `ภาพข้าม ${p.dropped}`].filter(Boolean).join(' · ')]
  if (p.state === 'failed') return ['warn', faults[p.fault] ?? faults.closed]
  return p.state === 'again' ? ['warn', `${faults[p.fault] ?? faults.closed} กำลังต่อใหม่`] : ['muted', p.fault ? `${faults[p.fault] ?? faults.closed} กำลังลองใหม่` : 'กำลังเชื่อมต่อ']
}
const run = async (cmd, args, again) => { try { await ask(cmd, args) } catch (e) { toast(e.message, 'error'); again() } }

async function start(again) {
  const to = S.air.places.filter(p => p.on)
  if (!to.length) { toast('เปิดสวิตช์ปลายทางอย่างน้อยหนึ่งที่ก่อนนะคะ', 'error'); return }
  const missing = to.find(p => !p.key)
  if (missing) { toast(`ใส่คีย์สตรีมของ ${nameOf(missing)} ก่อนนะคะ`, 'error'); return }
  if (!await confirm('เริ่มถ่ายทอดสดไหม', `ภาพเวที กล้องที่ขึ้นจอ และเสียงไมค์ จะส่งไปที่ ${to.map(nameOf).join(' และ ')} ทันที`, 'เริ่มถ่ายทอดสด')) return
  busy = true
  again()
  await run('air.start', {}, again)
  busy = false
  again()
}

function place(p, again) {
  const [name, short, colour, steps, note] = sites[p.kind], live = S.air.on, own = !p.standard
  const field = (what, label, value, hint, secret) => {
    const e = h('input', { type: secret ? 'password' : 'text', value, placeholder: hint, maxlength: '1000', autocomplete: 'off', spellcheck: 'false', disabled: live, 'aria-label': `${label} ${name}`, onkeydown: k => { if (k.key === 'Enter') e.blur() },
      onchange: () => { const v = e.value.trim(); if (secret && !v) return; if (secret) e.value = ''; run('air.place', { kind: p.kind, [what]: v }, again).then(() => again()) } })
    return h('label.field', h('span', label), e)
  }
  const [cls, text] = stateOf(p)
  return h('section.airplace.card', { class: p.on ? 'pick' : '' },
    h('div.row', h('span.airmark', { style: { '--c': colour } }, short), h('div.grow', h('b', name), h('small', { class: cls, 'data-air': p.kind }, text)), (() => { const sw = toggle(p.on, v => run('air.place', { kind: p.kind, on: v }, again), `ถ่ายทอดไป ${name}`); sw.disabled = live; return sw })()),
    (p.on || help === p.kind) && !live && [
      own && field('server', 'เซิร์ฟเวอร์', p.server, 'rtmp:// หรือ rtmps://'),
      field('key', 'คีย์สตรีม', '', p.key ? '•••••••• เก็บไว้แล้ว วางใหม่เพื่อเปลี่ยน' : 'วางคีย์ที่นี่', true),
      h('div.wraprow', p.kind !== 'other' && button('เปิดหน้าเว็บ', 'screen', () => tell('air.page', { kind: p.kind }), 'small'), button(help === p.kind ? 'ซ่อนวิธีทำ' : 'วิธีเอาคีย์', 'info', () => { help = help === p.kind ? '' : p.kind; again() }, 'small ghost'), p.key && button('ลบคีย์', 'trash', () => run('air.place', { kind: p.kind, key: '' }, again), 'small ghost')),
      help === p.kind && [h('ol.steps', steps.map(s => h('li', h('span', s)))), note && h('p.muted', note)]])
}

export function page(again, choosePicture) {
  const a = S.air
  return [
    h('section.airhead.card', { class: a.on ? 'on' : '' }, h('span.airlight', icon('live')), h('div.grow', h('b', { 'data-airtitle': '' }, headline()), h('small.muted', a.on ? 'คนดูทางบ้านจะเห็นช้ากว่าในห้องหลายวินาที เป็นเรื่องปกติ' : 'ส่งไปหลายที่พร้อมกันได้ ไม่ต้องใช้โปรแกรมอื่น')),
      busy ? h('div.spinner.small') : a.on ? button('หยุดถ่ายทอดสด', 'stop', async () => { if (await confirm('หยุดถ่ายทอดสดไหม', 'ไลฟ์จะจบทุกปลายทางพร้อมกัน', 'หยุด', true)) run('air.stop', {}, again) }) : button('เริ่มถ่ายทอดสด', 'live', () => start(again), 'main')),
    a.places.map(p => place(p, again)),
    h('h3', 'ภาพที่คนดูเห็น'),
    h('div.wraprow', button('เลือกฉาก กล้อง และเนื้อเพลง', 'camera', choosePicture), h('span.muted', 'ตั้งแยกจากจอในห้องได้ และเปลี่ยนได้ระหว่างไลฟ์')),
    !a.on && [h('label.field', h('span', 'แนวภาพ'), segments([[false, 'แนวนอน'], [true, 'แนวตั้ง (TikTok)']], a.upright, v => run('air.look', { upright: v }, again))),
      h('label.field', h('span', 'ความละเอียด'), segments([['sd', '480p'], ['hd', '720p'], ['fhd', '1080p']], a.quality, v => run('air.look', { quality: v }, again))),
      h('p.muted', { sd: 'ต้องการเน็ตขาอัปโหลดประมาณ 2 Mbps ต่อปลายทาง', hd: 'ต้องการเน็ตขาอัปโหลดประมาณ 5 Mbps ต่อปลายทาง เหมาะกับบ้านส่วนใหญ่', fhd: 'ต้องการเน็ตขาอัปโหลดประมาณ 7 Mbps ต่อปลายทาง และเครื่องที่แรงพอ' }[a.quality]),
      h('label.opt', h('span.grow', 'ให้ซีพียูทำวีดีโอแทนการ์ดจอ', h('small.muted', 'เปิดเมื่อภาพไลฟ์เสียหรือค้าง')), toggle(a.processor, v => run('air.look', { processor: v }, again), 'ให้ซีพียูทำวีดีโอแทนการ์ดจอ'))],
    h('p.muted', 'คาราโอเกะแบบวีดีโอของค่าย Metal-X ไม่ออกในไลฟ์ คนดูจะเห็นแค่เวทีและได้ยินเสียงไมค์ ให้ใช้เพลงจากไฟล์แทน'),
    h('p.muted', 'เพลงที่มีลิขสิทธิ์อาจทำให้ไลฟ์ถูกปิดเสียงหรือถูกตัด ขึ้นอยู่กับกฎของแต่ละเว็บ'),
  ]
}
const headline = () => { const a = S.air, n = a.places.filter(p => p.state === 'live').length; return !a.on ? 'ยังไม่ได้ถ่ายทอดสด' : n ? `กำลังถ่ายทอดสด ${n} ที่` : 'กำลังเชื่อมต่อ' }

/** Times and speeds change every second; they do not need a new page. */
export function refresh(body) {
  for (const e of body.querySelectorAll('[data-air]')) { const p = S.air.places.find(x => x.kind === e.dataset.air); if (p) [e.className, e.textContent] = stateOf(p) }
  const t = body.querySelector('[data-airtitle]')
  if (t) t.textContent = headline()
}
