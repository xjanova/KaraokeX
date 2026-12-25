// The control bar at the bottom.
import { S, h, fill, icon, iconButton, slider, on, tell, clamp, time, ui, setUi, leave } from './core.js'
import { tellSoon } from './host.js'
import * as clock from './clock.js'
import * as sheet from './sheet.js'
import * as mic from './mic.js'

const tip = h('div.tip.num', { hidden: true }), done = h('i')
const seek = h('div.seekline', { title: 'กดเพื่อเลื่อนเพลง' }, h('div', done), tip)
const share = e => { const r = seek.getBoundingClientRect(); return clamp((e.clientX - r.left) / r.width, 0, 1) }
let held = null
seek.addEventListener('pointerdown', e => { if (!S.state.length) return; held = share(e); seek.setPointerCapture(e.pointerId) })
seek.addEventListener('pointermove', e => { const k = share(e); if (held !== null) held = k; tip.hidden = false; tip.style.left = k * 100 + '%'; tip.textContent = time(k * S.state.length / 1000) })
seek.addEventListener('pointerleave', () => { if (held === null) tip.hidden = true })
seek.addEventListener('pointerup', () => { if (held !== null) tell('seek', { t: held * S.state.length }); held = null; tip.hidden = true })
seek.addEventListener('pointercancel', () => { held = null; tip.hidden = true })

const play = h('button.btn.main.play', { type: 'button', onclick: () => tell(S.state.phase === 'idle' || S.state.phase === 'result' ? 'start' : 'pause') })
const next = iconButton('next', 'เพลงต่อไป', () => leave('next'), 'next')
const stop = iconButton('stop', 'หยุดและกลับหน้าเลือกเพลง', () => leave('stop'), 'next')
const stepper = (label, cmd, down, up) => { const out = h('output'); const e = h('div.stack', h('div.label', label), h('div.step', h('button.btn', { type: 'button', 'aria-label': `ลด${label}`, onclick: () => tell(cmd, { d: down }) }, icon('minus')), out, h('button.btn', { type: 'button', 'aria-label': `เพิ่ม${label}`, onclick: () => tell(cmd, { d: up }) }, icon('plus')))); e.out = out; e.title = `ดับเบิลคลิกตัวเลขเพื่อกลับค่าเดิม`; out.addEventListener('dblclick', () => tell(cmd, { v: { key: 0, tempo: 1, guide: 0.45 }[cmd] })); return e }
const key = stepper('คีย์', 'key', -1, 1), tempo = stepper('จังหวะ', 'tempo', -0.05, 0.05), guide = stepper('เสียงไกด์', 'guide', -0.1, 0.1)
const guideTitle = 'ความดังทำนองนำ (ไกด์ร้อง) ดับเบิลคลิกตัวเลขเพื่อกลับค่าเดิม'
const music = slider({ max: 1.2, value: 1, label: 'เสียงดนตรี', oninput: v => tellSoon('music', 'volume', { music: v }) })
const micVol = slider({ max: 1.6, value: 0.8, label: 'เสียงไมค์', oninput: v => tellSoon('micv', 'volume', { mic: v }) })
const micBtn = h('button.btn.tool', { type: 'button', onclick: () => mic.broken() ? mic.find() : tell('mic', { on: !S.state.mic.on }) })
const meter = h('i')
const tool = (ic, text, name, title) => h('button.btn.tool', { type: 'button', title, onclick: () => sheet.toggle(name) }, icon(ic), h('span', text))
const badge = h('span.badge', { hidden: true })
const songs = tool('search', 'เพลง · คิว', 'songs', 'ค้นหาเพลงและดูคิว (/)')
songs.style.position = 'relative'
songs.append(badge)
const honours = tool('trophy', 'แรงก์', 'honours', 'เลเวล แรงก์ โทรฟี่ และเหรียญของทุกคน (R)'), wishes = h('span.badge', { hidden: true, title: 'มีคนขอเหรียญ' })
honours.style.position = 'relative'
honours.append(wishes)
on('coins', m => { wishes.hidden = !m.coins.wishes.length; wishes.textContent = m.coins.wishes.length })
const tools = { songs, gifts: tool('gift', 'ของขวัญ', 'gifts', 'ส่งของขวัญ (G)'), honours, live: tool('live', 'กล้อง · จอ · ไลฟ์', 'live', 'กล้อง สิ่งที่แต่ละจอแสดง และถ่ายทอดสด (L)'), sound: tool('sliders', 'เสียง', 'sound', 'SoundFont แมพเสียง มิกเซอร์ จูนเสียง ไมค์'), settings: tool('gear', 'ตั้งค่า', 'settings', 'ธีมและการตั้งค่า') }
const look = (ic, text, name, title) => h('button.btn.tool', { type: 'button', title, 'aria-pressed': 'false', onclick: () => setUi({ [name]: !ui(name) }) }, icon(ic), h('span', text))
const looks = { chords: look('chord', 'คอร์ด', 'chords', 'แสดงคอร์ดเพลง (C)'), tab: look('tab', 'แท็บ', 'tab', 'แสดงแท็บกีตาร์ (T)') }
const full = iconButton('full', 'เต็มจอ (F11)', () => tell('fullscreen'), 'ghost')
const nextName = h('b.clip'), upnext = h('button.btn.upnext', { type: 'button', title: 'ข้ามไปร้องเพลงต่อไป', onclick: () => S.queue.length ? leave('next') : sheet.open('songs') }, icon('queue'), h('span.grow', h('small', 'เพลงต่อไป'), nextName))
const songOnly = [seek, play, next, stop, h('i.sep'), key, tempo, guide, h('i.sep')]

export const root = h('div.bar.panel', { role: 'toolbar', 'aria-label': 'แถบควบคุม' }, songOnly,
  h('label.vol', { title: 'เสียงดนตรี' }, icon('sound'), music), h('div.vol', micBtn, h('div.micmeter', meter), micVol), h('i.sep'), Object.values(looks), Object.values(tools), full, upnext)

// while a drawer is open the bar stays, and the words have to end above it
new ResizeObserver(() => document.documentElement.style.setProperty('--bar-h', innerHeight - root.offsetTop + 'px')).observe(root)

/** Draws a button only when it changes: a redraw under a finger loses the press. */
const redraw = (e, key, ...kids) => { if (e.drawn !== key) { e.drawn = key; fill(e, ...kids) } }

export function state() {
  const s = S.state, active = s.phase === 'singing' || s.phase === 'loading' || s.phase === 'listening', notes = active && s.phase !== 'listening' && !(s.now?.video > 0)
  for (const e of songOnly) e.hidden = !active
  for (const k in looks) looks[k].hidden = !notes
  upnext.hidden = !active && !S.queue.length
  redraw(play, s.playing, icon(s.playing ? 'pause' : 'play'))
  play.setAttribute('aria-label', s.playing ? 'พัก' : 'เล่นต่อ')
  play.title = s.playing ? 'พัก (Space)' : 'เล่นต่อ (Space)'
  key.hidden = tempo.hidden = guide.hidden = !notes
  key.out.textContent = s.key > 0 ? `+${s.key}` : s.key
  tempo.out.textContent = S.song?.bpm ? Math.round(S.song.bpm * s.tempo) : `${Math.round(s.tempo * 100)}%`
  const led = (S.song?.guide ?? -1) >= 0
  guide.out.textContent = !led ? '–' : s.guide < 0.005 ? 'ปิด' : `${Math.round(s.guide * 100)}%`
  for (const b of guide.querySelectorAll('button')) b.disabled = !led
  guide.title = led ? guideTitle : 'เพลงนี้ไม่มีทำนองนำในไฟล์'
  music.set(s.music)
  micVol.set(s.mic.volume)
  const bad = mic.broken(s.mic)
  redraw(micBtn, `${bad} ${s.mic.on}`, icon(s.mic.on && !bad ? 'mic' : 'micoff'), h('span', bad ? 'ไม่มีเสียง' : s.mic.on ? 'ไมค์' : 'ปิดอยู่'))
  micBtn.classList.toggle('on', !!s.mic.on && !bad)
  micBtn.classList.toggle('bad', bad)
  micBtn.title = bad ? `${mic.trouble(s.mic)} กดเพื่อหาไมค์` : (s.mic.on ? 'ปิดไมค์' : 'เปิดไมค์') + ' (M)'
  tools.live.classList.toggle('onair', S.air.on)
  tools.live.lastChild.textContent = S.air.on ? 'กำลังไลฟ์' : 'กล้อง · จอ · ไลฟ์'
  redraw(full, !!s.full, icon(s.full ? 'unfull' : 'full'))
}
export function queue() {
  badge.hidden = !S.queue.length
  badge.textContent = S.queue.length
  const n = S.queue[0]
  nextName.textContent = n ? n.title : 'ยังไม่มี กดเพื่อเลือก'
  state()
}
export function shown() { for (const k in looks) { looks[k].classList.toggle('on', !!ui(k)); looks[k].setAttribute('aria-pressed', String(!!ui(k))) } }
export function opened(name) { for (const k in tools) tools[k].classList.toggle('on', k === name) }

let level = 0
on('voice', m => { level = clamp((m.db + 62) / 56, 0, 1) })
let drawn = -1
export function frame(t, dt) {
  if (held !== null) done.style.transform = `scaleX(${held})`
  else if (S.state.length) done.style.transform = `scaleX(${clamp(clock.position() / S.state.length, 0, 1)})`
  if (Math.abs(level - drawn) > 0.01) { drawn = drawn < level ? level : Math.max(level, drawn - dt * 1.6); meter.style.transform = `scaleY(${drawn})` }
}
