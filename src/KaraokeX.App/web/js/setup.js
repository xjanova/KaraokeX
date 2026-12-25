// The first start: look, songs, speakers, sounds, microphone and guests, one page each. Everything is saved as it is chosen.
import { S, main, h, fill, icon, button, iconButton, choose, dial, segments, face, on, emit, ask, tell, toast, confirm, count, ui, setUi } from './core.js'
import * as sheet from './sheet.js'
import * as songs from './songs.js'
import * as library from './library.js'
import * as mic from './mic.js'
import * as about from './about.js'
import * as fx from './fx.js'
import * as large from './large.js'
import { phonePanel } from './gifts.js'

let root = null, at = 0, page = null, fonts = null, seen = new Set(), waiting = -1
const body = h('div.setbody'), rail = h('ol.setrail'), foot = h('div.setfoot')
const themes = { neon: ['นีออน', 'คอนเสิร์ตกลางคืน'], fair: ['งานวัด', 'เวทีลูกทุ่ง'], sea: ['ทะเล', 'สว่าง อ่านง่าย'], band: ['วงดนตรีสด', 'นักดนตรี 3 มิติเล่นตามโน้ต'] }
const again = () => { if (root) draw() }
const options = a => ask('options', a).then(o => { S.options = o }).catch(e => toast(e.message, 'error'))
const speakerName = () => (S.devices.speakers.find(d => d.id === S.options.speaker) ?? S.devices.speakers.find(d => d.default))?.name ?? ''

/** Each page: body() draws it, live names the messages after which it is drawn again, leave() ends what it started. */
const pages = [
  { name: 'ยินดีต้อนรับ', icon: 'star', title: 'มาเตรียมเวทีกัน', text: 'ตั้งค่าสำคัญให้พร้อมก่อนร้องเพลงแรก ข้ามขั้นไหนก็ได้ และกลับมาแก้ได้ตลอดที่ปุ่มตั้งค่า',
    body: () => h('div.setcards', pages.slice(1, -1).map((p, i) => h('button.setcard.card.can', { type: 'button', style: { '--i': i }, onclick: () => go(i + 1) }, icon(p.icon), h('b', p.name), h('small.muted', p.short)))) },
  { name: 'หน้าตา', short: 'ธีมและขนาดเนื้อเพลง', icon: 'palette', title: 'ชอบเวทีแบบไหน', text: 'กดแล้วฉากหลังเปลี่ยนให้เห็นทันที',
    body: () => [
      h('div.themes', Object.entries(themes).map(([v, [n, s]]) => h('button.themecard.card.can', { type: 'button', class: v + (ui('theme') === v ? ' pick' : ''), 'aria-pressed': String(ui('theme') === v), onclick: () => { setUi({ theme: v }); draw() } }, h('i.preview'), h('b', n), h('small.muted', s)))),
      h('label.field', h('span', 'ขนาดเนื้อเพลง'), segments([[0.8, 'เล็ก'], [1, 'ปกติ'], [1.2, 'ใหญ่'], [1.4, 'ใหญ่มาก']], ui('lyricSize'), v => setUi({ lyricSize: v }))),
      h('label.field', h('span', 'ขนาดเมนู'), segments([[0.9, 'เล็ก'], [1, 'ปกติ'], [1.15, 'ใหญ่'], [1.3, 'ใหญ่มาก']], ui('scale'), v => setUi({ scale: v }))),
    ] },
  { name: 'เพลง', short: 'นำเข้าเพลงคาราโอเกะที่มีอยู่', icon: 'folder', title: 'เพลงของคุณอยู่ที่ไหน', text: 'เลือกโฟลเดอร์ที่เก็บไฟล์คาราโอเกะ เพลงจะพร้อมค้นหาทันที', live: ['library'], body: library.sources },
  { name: 'ลำโพง', short: 'เลือกลำโพงและลองเสียง', icon: 'sound', title: 'เสียงออกที่ไหน', text: 'กดลองเสียง ถ้าได้ยินแปลว่าถูกตัวแล้ว', live: ['devices'],
    body: () => {
      const delay = v => { clearTimeout(delay.t); delay.t = setTimeout(() => options({ speakerDelay: v }), 200) }
      return [
        h('label.field', h('span', 'ลำโพง'), choose([['', `ตามที่ตั้งใน Windows${S.devices.speakers.find(d => d.default) ? ` (${S.devices.speakers.find(d => d.default).name})` : ''}`], ...S.devices.speakers.map(d => [d.id, d.name])], S.options.speaker ?? '', v => options({ speaker: v }), 'ลำโพง')),
        h('div.wraprow', button('ลองเสียง', 'play', () => tell('pad', { id: 'fanfare' }), 'main big'), button('เสียงเฮ', 'fire', () => tell('pad', { id: 'cheer' }), 'big')),
        h('p.muted', 'ไม่ได้ยิน? ดูปุ่มเสียงของ Windows และตัวลำโพง แล้วลองเลือกลำโพงตัวอื่นในรายการ'),
        h('h3', 'ต่อทีวีหรือลำโพงบลูทูธ'), dial({ label: 'ชดเชยเสียงที่ช้า', max: 0.6, step: 0.01, value: S.options.speakerDelay ?? 0, show: v => `${Math.round(v * 1000)} ms`, oninput: delay }), h('p.muted', 'ถ้าตอนร้องเนื้อเพลงวิ่งนำเสียง ให้กลับมาเพิ่มค่านี้จนตรงกัน ลำโพงต่อสายปกติไม่ต้องปรับ'),
      ]
    } },
  { name: 'เสียงดนตรี', short: 'ฟังเทียบ SoundFont', icon: 'note', title: 'เลือกเสียงวงดนตรี', text: 'SoundFont คือชุดเสียงเครื่องดนตรีที่ใช้เล่นเพลง กดฟังเทียบกันก่อนได้', live: ['bank'], body: fontPage },
  { name: 'ไมค์', short: 'หาไมค์และเลือกเอคโค่', icon: 'mic', title: 'ลองพูดใส่ไมค์', text: 'ช่องที่แถบขยับคือไมค์ของคุณ กด “ใช้ตัวนี้” ที่ช่องนั้น', body: micPage, leave: () => { stopMic?.(); stopMic = null } },
  { name: 'คนร้องและแขก', short: 'ชื่อผู้ร้อง และจองเพลงจากมือถือ', icon: 'phone', title: 'คืนนี้มีใครบ้าง', text: 'ใส่ชื่อไว้เพื่อเก็บเลเวล แรงก์ และโทรฟี่ของแต่ละคน', live: ['singers', 'phone'],
    body: () => [
      h('div.setpeople', S.singers.list.map(s => h('button.btn', { type: 'button', title: 'แก้ชื่อ', onclick: () => songs.edit(s) }, face(s.id, s.name, s.avatar), h('span', s.name))), button('เพิ่มชื่อผู้ร้อง', 'plus', () => songs.edit(null), S.singers.list.length ? '' : 'main')),
      h('h3', 'ให้แขกจองเพลงและส่งของขวัญ'), phonePanel(true),
    ] },
  { name: 'พร้อมร้อง', icon: 'check', title: 'พร้อมแล้ว!', text: 'ดูอีกครั้งว่าครบไหม กดที่รายการเพื่อกลับไปแก้', live: ['library', 'devices'], body: summary },
]

// ---------------------------------------------------------------- sounds
const tries = [['เปียโน', 0], ['กีตาร์', 25], ['แซ็กโซโฟน', 66], ['เครื่องสาย', 48], ['เบส', 33], ['กลอง', -1]]
let sample = 0
/** One font alone when it has every instrument; a small one keeps the others behind it for what it lacks. */
const lead = f => fonts.map(x => ({ path: x.path, on: x === f || x.on && !(f.presets >= 128 && f.drums) })).sort((a, b) => (b.path === f.path) - (a.path === f.path))
async function fontPage() {
  const all = await ask('sound')
  fonts = all.fonts
  const first = fonts.find(f => f.on && !f.problem)
  const hear = f => { const drum = sample < 0; tell('sound.preview', { kind: drum ? 'drum' : 'instrument', number: drum ? 38 : sample, entry: { font: f.path, bank: drum ? 128 : 0, program: drum ? 0 : sample } }) }
  const act = async (cmd, args, done) => { try { if (await ask(cmd, args) && done) toast(done) } catch (e) { toast(e.message, 'error') } if (page?.name === 'เสียงดนตรี') draw() }
  const near = h('div.near'), search = button('ค้นหา SoundFont ในเครื่องนี้', 'search', async () => {
    search.disabled = true
    fill(near, h('div.setline', h('div.spinner'), h('p', 'กำลังหาทุกไดรฟ์ ใช้เวลาไม่เกินครึ่งนาที')))
    try { const found = await ask('sound.findFonts'); fill(near, found.length ? found.map(f => h('div.font.card', h('div.names', h('div.t.clip', f.name), h('div.a.clip', `${f.mb} MB · ${f.path}`)), button('ใช้ไฟล์นี้', 'plus', () => act('sound.useFont', { path: f.path }, `ใช้ “${f.name}” แล้ว`), 'small'))) : h('p.muted', 'ไม่พบ SoundFont ไฟล์อื่นในเครื่องนี้')) } catch (e) { fill(near, h('p', e.message)) }
    search.disabled = false
  })
  const chips = h('div.wraprow', h('span.muted', 'ฟังเสียง'), tries.map(([n, v]) => h('button.btn.small', { type: 'button', class: v === sample ? 'on' : '', onclick: e => { sample = v; for (const b of chips.querySelectorAll('button')) b.classList.toggle('on', b === e.currentTarget); if (first) hear(first) } }, n)))
  return [chips, fonts.map(f => h('div.font.card', { class: f === first ? 'pick' : '' }, icon('note'), h('div.names', h('div.t.clip', f.name), h('div.a.clip', f.problem || `${f.mb} MB · ${f.presets} เสียง${f.drums ? ' · มีชุดกลอง' : ''}`)),
    !f.problem && button('ฟัง', 'play', () => hear(f), 'small'), f === first ? h('b.using', icon('check'), 'ใช้อยู่') : !f.problem && button('ใช้ชุดนี้', 'check', () => act('sound.fonts', { fonts: lead(f) }, `ใช้ “${f.name}” แล้ว`), 'small main'))),
  large.card(), h('div.wraprow', button('เพิ่มไฟล์ .sf2', 'plus', () => act('sound.addFont', {}, 'เพิ่ม SoundFont แล้ว')), search), near]
}

// ---------------------------------------------------------------- microphone
let stopMic = null
async function micPage() {
  const now = await ask('mic.get'), list = h('div.inputs')
  const presets = h('div.wraprow.presets', S.presets.map(p => h('button.btn', { type: 'button', class: p.id === now.preset ? 'on' : '', onclick: async e => { const b = e.currentTarget; try { await ask('mic.preset', { id: p.id }); for (const x of presets.children) x.classList.toggle('on', x === b) } catch (x) { toast(x.message, 'error') } } }, p.name)))
  const quiet = button('ตั้งให้อัตโนมัติ', 'bolt', async () => {
    const text = quiet.querySelector('span')
    quiet.disabled = true
    text.textContent = 'เงียบก่อนนะ กำลังฟัง…'
    try { await ask('mic.calibrate'); toast('ตั้งระดับเสียงรบกวนให้แล้ว') } catch (x) { toast(x.message, 'error') }
    quiet.disabled = false
    text.textContent = 'ตั้งให้อัตโนมัติ'
  })
  queueMicrotask(() => { if (root && page?.body === micPage) { stopMic?.(); stopMic = mic.inline(list) } })
  return [list, h('h3', 'เสียงร้องแบบไหน'), presets, h('p.muted', 'ร้องสักท่อน จะได้ยินเสียงตัวเองออกลำโพงพร้อมเอคโค่ที่เลือก'),
    h('div.opt', h('span.grow', 'ตัดเสียงรบกวนในห้อง', h('small.muted', 'เลือกไมค์แล้วกดปุ่มนี้ และเงียบสองวินาที คะแนนจะแม่นขึ้น')), quiet)]
}

// ---------------------------------------------------------------- the end
async function summary() {
  try { fonts = (await ask('sound')).fonts } catch { fonts ??= [] }
  const font = fonts.find(f => f.on && !f.problem), bad = mic.trouble(), l = S.library
  const line = (n, text, good) => h('button.setsum.card.can', { type: 'button', class: good ? 'good' : 'bad', style: { '--i': n }, onclick: () => go(n) }, icon(good ? 'check' : 'info'), h('b', pages[n].name), h('span.grow.clip', text), h('small.muted', 'แก้'))
  return [
    line(1, `ธีม${themes[ui('theme')]?.[0] ?? ''}`, true),
    line(2, l.opening ? 'กำลังเปิดคลังเพลง' : l.count ? `${count(l.count)} เพลง` : 'ยังไม่มีเพลง ลองเพลงตัวอย่างไปก่อนได้', l.count > 0),
    line(3, S.state.output === 'on' ? speakerName() || 'พร้อมใช้' : 'ยังเปิดลำโพงไม่ได้', S.state.output === 'on'),
    line(4, font?.name ?? 'ยังไม่มี SoundFont ที่เปิดได้', !!font),
    line(5, bad || S.state.mic.name || 'พร้อมใช้', !bad),
    line(6, `${S.singers.list.length ? S.singers.list.map(s => s.name).join(', ') : 'ยังไม่ได้ใส่ชื่อ'} · จองจากมือถือ${S.phone.on ? 'เปิดอยู่' : 'ปิดอยู่'}`, true),
    !S.license.registered && h('div.setline', icon('gift'), h('p.grow', 'รับไลเซนส์ฟรี เพื่อร้องคาราโอเกะแบบวีดีโอของค่าย Metal-X และอัปเดตในคลิกเดียว'), button('ดูรายละเอียด', null, about.register, 'small')),
  ]
}

// ---------------------------------------------------------------- the frame
function draw() {
  const p = pages[at], last = at === pages.length - 1, turn = draw.turn = (draw.turn ?? 0) + 1, same = page === p, top = body.scrollTop
  page?.leave?.()
  page = p
  seen.add(at)
  fill(rail, pages.map((x, i) => h('li', h('button', { type: 'button', class: i === at ? 'on' : seen.has(i) ? 'done' : '', 'aria-current': i === at ? 'step' : null, onclick: () => go(i) }, h('i', icon(i !== at && seen.has(i) ? 'check' : x.icon)), h('span', x.name)))))
  const put = kids => { if (!root || turn !== draw.turn) return; fill(body, h('header', h('h2', p.title), h('p.muted', p.text)), h('div.setpage', { class: same ? 'still' : '' }, kids)); body.scrollTop = same ? top : 0 }
  const kids = p.body()
  if (kids instanceof Promise) { if (!same) put(h('div.spinner')); kids.then(put, e => put(h('p', e.message))) } else put(kids)
  fill(foot, at > 0 ? button('ย้อนกลับ', 'back', () => go(at - 1)) : button('ไว้ตั้งทีหลัง', null, later, 'ghost'), h('span.grow'),
    last ? [button('เริ่มร้องเลย', 'mic', () => finish(false)), button('สอนการใช้งาน', 'help', () => finish(true), 'main big')] : button(at ? 'ต่อไป' : 'เริ่มตั้งค่า', 'play', () => go(at + 1), 'main big'))
  if (!same) foot.querySelector('.main').focus({ preventScroll: true })
}
function go(i) { at = i; draw(); if (i === pages.length - 1) fx.confetti(90) }

export function open(step = 0) {
  if (!main || root) return
  if (S.state.phase !== 'idle') { toast('ร้องเพลงนี้จบก่อน แล้วค่อยตั้งค่าทีละขั้นนะคะ'); return }
  sheet.close()
  at = step
  seen = new Set()
  page = null
  root = h('div.shade.setup', h('section.panel.setbox', { role: 'dialog', 'aria-modal': 'true', 'aria-label': 'ตั้งค่าครั้งแรก' }, h('aside', h('div.logo', h('b', 'Karaoke'), h('i', 'X')), rail), h('div.setmain', iconButton('close', 'ไว้ตั้งทีหลัง (Esc)', later, 'ghost setclose'), body, foot)))
  root.close = later // Escape
  document.getElementById('layer').append(root)
  draw()
}
function shut() {
  page?.leave?.()
  page = null
  root?.remove()
  root = null
}
async function later() {
  if (!await confirm('ไว้ตั้งทีหลังไหม', 'ที่เลือกไปแล้วถูกบันทึกไว้แล้ว เปิดหน้านี้ใหม่ได้ที่ ตั้งค่า › เกี่ยวกับ', 'ปิดหน้านี้') || !root) return
  shut()
  tell('welcomed')
}
function finish(teach) {
  shut()
  tell('welcomed')
  if (ui('tips') === undefined) setUi({ tips: true })
  if (teach) emit('tour.open')
}

on('setup.open', () => open())
for (const what of ['library', 'devices', 'bank', 'singers', 'phone']) on(what, () => { if (page?.live?.includes(what)) again() })
// a phone may start a song: the words come first, and the set-up comes back after it
on('state', m => {
  if (root && m.phase !== 'idle') { waiting = at; shut() }
  else if (!root && waiting >= 0 && m.phase === 'idle') { const i = waiting; waiting = -1; setTimeout(() => open(i)) }
})
// keys pressed beside the fields must not reach the stage behind
addEventListener('keydown', e => { if (root && !e.target.closest?.('[role=dialog]') && !['Escape', 'Tab', 'F11'].includes(e.key)) e.stopImmediatePropagation() }, true)
