// Shows how the program is used: a light on the real buttons and drawers, one chapter for each part. Can be left at any step and switched off.
import { S, main, h, fill, icon, button, iconButton, toggle, dialog, on, ask, tell, toast, ui, setUi, clamp } from './core.js'
import * as sheet from './sheet.js'
import * as sound from './sound.js'
import * as settings from './settings.js'
import * as live from './live.js'
import * as honours from './honours.js'
import * as fx from './fx.js'

const chapters = [
  { id: 'songs', name: 'หาเพลงและคิว', text: 'ค้นหา จอง สลับคิว', icon: 'search' },
  { id: 'stage', name: 'ตอนร้องเพลง', text: 'เนื้อเพลง คะแนน คีย์ จังหวะ', icon: 'mic' },
  { id: 'sound', name: 'ห้องเสียง', text: 'เอคโค่ มิกเซอร์ SoundFont', icon: 'sliders' },
  { id: 'party', name: 'ของขวัญและแรงก์', text: 'ของขวัญ เลเวล โทรฟี่ มือถือ', icon: 'gift' },
  { id: 'live', name: 'กล้อง จอ และไลฟ์', text: 'หลายจอ กล้อง ถ่ายทอดสด', icon: 'live' },
  { id: 'settings', name: 'ตั้งค่า', text: 'ธีม คอร์ด คลังเพลง ปุ่มลัด', icon: 'gear' },
]
const drawer = name => `.sheet.s-${name}`
const ranks = v => () => { sheet.open('honours'); honours.go(v) }
/** c: chapter, at: what the light falls on, open: brings its drawer, stage: needs the sample song on stage. */
const steps = [
  { c: 'songs', at: '.home .searchbox', t: 'ค้นหาเพลง', d: 'พิมพ์ชื่อเพลง ศิลปิน เนื้อร้อง หรือรหัส พิมพ์ผิดนิดหน่อยหรือลืมเปลี่ยนภาษาก็หาเจอ กด Enter เพื่อจอง หรือ Ctrl + Enter เพื่อร้องเลย' },
  { c: 'songs', at: '.home .finder .chips', t: 'กรองเพลง', d: 'ดูเฉพาะเพลงโปรด เพลงที่ร้องล่าสุด เพลงที่ร้องบ่อย หรือเพลงที่มีทำนองนำซึ่งให้คะแนนตรงคีย์ได้ ปุ่มกรองจะขึ้นครบเมื่อมีเพลงในคลัง' },
  { c: 'songs', at: '.home .songlist', t: 'จองหรือร้องเลย', d: 'กด “จองเพลง” เพื่อเข้าคิว กดปุ่มเล่นหรือดับเบิลคลิกเพื่อร้องทันที กดหัวใจเพื่อเก็บเป็นเพลงโปรด ถ้าเห็นป้าย “3 แบบ” แปลว่าเพลงนั้นมีหลายดนตรีให้เลือก' },
  { c: 'songs', at: '.home [data-v=xman]', t: 'เพลงจาก XMAN', d: 'คาราโอเกะแบบวีดีโอของค่าย Metal-X ร้องฟรีเมื่อมีไลเซนส์ฟรี เล่นผ่านอินเทอร์เน็ต ปรับคีย์ไม่ได้และไม่มีคะแนน' },
  { c: 'songs', at: '.home .queue', t: 'คิวเพลง', d: 'ลากจุดด้านขวาของเพลงเพื่อสลับลำดับ ชี้ที่เพลงเพื่อร้องเลยหรือเอาออก แล้วกด “เริ่มร้อง”' },
  { c: 'songs', at: '.home .who', t: 'ใครร้อง', d: 'เลือกชื่อก่อนจอง เพลงนั้นจะนับคะแนน เลเวล และโทรฟี่ให้คนนั้น กดเครื่องหมายบวกเพื่อเพิ่มชื่อและเลือกรูป' },

  { c: 'stage', stage: true, at: '.stage .words', t: 'เนื้อเพลง', d: 'สีวิ่งตามเสียงร้องทีละพยางค์ จุดนับถอยหลังบอกว่าใกล้ถึงคิวร้อง ช่วงดนตรียาว ๆ กด Enter เพื่อข้ามได้' },
  { c: 'stage', stage: true, at: '.stage .lane', t: 'แถบทำนอง', d: 'แท่งคือโน้ตที่ต้องร้อง เส้นคือเสียงของคุณ เส้นทับแท่งแปลว่าตรงคีย์ เพลงที่ไม่มีทำนองนำจะไม่มีแถบนี้' },
  { c: 'stage', stage: true, at: '.stage .scorebox', t: 'คะแนนสด', d: 'ให้คะแนนจากเสียงร้องจริง: ตรงคีย์ ตรงจังหวะ ลากเสียง และลูกคอ ร้องต่อเนื่องได้คอมโบ' },
  { c: 'stage', stage: true, at: '.bar .play,.bar .next', t: 'เล่น พัก ข้าม', d: 'ลากเส้นบนขอบแถบเพื่อเลื่อนเพลง ปุ่ม Space พักหรือเล่นต่อ ปุ่ม N ไปเพลงต่อไป ตอนร้องแถบนี้จะซ่อนเอง ขยับเมาส์แล้วจะกลับมา' },
  { c: 'stage', stage: true, at: '.bar .stack', t: 'คีย์และจังหวะ', d: 'สูงไปหรือต่ำไปก็ปรับคีย์ได้ทันที ช้าเร็วก็ปรับได้ โปรแกรมจำค่าของแต่ละเพลงไว้ให้ ดับเบิลคลิกตัวเลขเพื่อกลับค่าเดิม' },
  { c: 'stage', stage: true, at: '.bar .vol', t: 'ความดังและไมค์', d: 'ปรับเสียงดนตรีกับเสียงไมค์แยกกัน ถ้าปุ่มไมค์ขึ้นขอบแดงแปลว่าไม่มีเสียงเข้า กดแล้วโปรแกรมช่วยหาไมค์ที่ใช้ได้ให้' },
  { c: 'stage', stage: true, at: '.bar .tool[aria-pressed]', t: 'คอร์ดและแท็บกีตาร์', d: 'เปิดแล้วคอร์ดขึ้นเหนือคำร้อง พร้อมรูปนิ้วหรือแท็บ 6 สาย แกะจากเพลงให้เองและเปลี่ยนตามคีย์ (ปุ่ม C และ T)' },
  { c: 'stage', t: 'ร้องจบแล้ว', d: 'หน้าคะแนนแสดงผลแต่ละด้านและอันดับวันนี้ กดฟังเสียงที่เพิ่งร้อง หรือเก็บเป็นไฟล์ MP3 หรือ WAV ได้ แล้วเพลงต่อไปจะขึ้นเอง' },

  { c: 'sound', at: drawer('sound'), open: () => sound.show('mic'), t: 'ไมค์และเอคโค่', d: 'เลือกเสียงสำเร็จรูป หรือหมุนเอง: เอคโค่ ความก้อง ทุ้ม กลาง แหลม และกันไมค์หอน' },
  { c: 'sound', at: drawer('sound'), open: () => sound.show('mixer'), t: 'มิกเซอร์', d: 'ตอนเล่นเพลง ปรับเครื่องดนตรีทีละชิ้นได้ ปิดเสียง ฟังชิ้นเดียว หรือเปลี่ยนเป็นเครื่องดนตรีอื่น' },
  { c: 'sound', at: drawer('sound'), open: () => sound.show('tone'), t: 'โทนและจูนเสียง', d: 'อีควอไลเซอร์ 10 ย่านพร้อมแบบสำเร็จรูป จูนให้ตรงกับเครื่องดนตรีจริง และปรับความดังเสียงไกด์ร้อง' },
  { c: 'sound', at: drawer('sound'), open: () => sound.show('fonts'), t: 'SoundFont', d: 'เปลี่ยนวงดนตรีทั้งวงด้วยไฟล์ .sf2 เรียงลำดับได้หลายไฟล์ และบันทึกเป็นชุดเสียงของตัวเอง' },
  { c: 'sound', at: drawer('sound'), open: () => sound.show('map'), t: 'แมพเสียง', d: 'เลือกเสียงให้เครื่องดนตรีหรือกลองทีละชิ้นจากคนละ SoundFont ก็ได้ กดฟังก่อนบันทึก' },

  { c: 'party', at: drawer('gifts'), open: () => sheet.open('gifts'), t: 'ส่งของขวัญ', d: 'เลือกของขวัญ จำนวน ผู้ส่งและผู้รับ แล้วของขวัญจะบินขึ้นเวที ใช้เหรียญเงินที่เล่นกันในปาร์ตี้ (ปุ่ม G)' },
  { c: 'party', at: `${drawer('gifts')} .padline`, open: () => sheet.open('gifts'), t: 'เสียงประกอบ', d: 'ปรบมือ เสียงเฮ รัวกลอง แตร กดที่นี่หรือกดปุ่ม 1 – 8 ระหว่างเพลงก็ได้' },
  { c: 'party', at: drawer('settings'), open: () => settings.show('phone'), t: 'มือถือของแขก', d: 'เปิดสวิตช์แล้วให้แขกสแกน QR ก็จองเพลงและส่งของขวัญจากมือถือได้ ต้องอยู่ Wi‑Fi เดียวกับเครื่องนี้' },
  { c: 'party', at: drawer('honours'), open: ranks('people'), t: 'เลเวล แรงก์ และโทรฟี่', d: 'เลเวลขึ้นตามคะแนนร้อง แรงก์ 10 ระดับขึ้นตามของขวัญที่ได้ และมีโทรฟี่ 80 ภารกิจให้ล่า (ปุ่ม R)' },
  { c: 'party', at: drawer('honours'), open: ranks('coins'), t: 'เหรียญเงิน', d: 'เจ้าของเครื่องเติมให้แต่ละคนและตั้งรหัสล็อกได้ เป็นเหรียญเล่นกันเท่านั้น ซื้อหรือแลกเป็นเงินไม่ได้' },
  { c: 'party', at: drawer('honours'), open: ranks('gold'), when: () => S.gold.offered, t: 'เหรียญทอง', d: 'เหรียญเติมเงินจริง ซื้อ ส่ง และแลกคืนที่เว็บ XMAN Studio เจ้าของเครื่องต้องเปิดรับเองก่อน' },

  { c: 'live', at: drawer('live'), open: () => live.show('screens'), t: 'หลายจอ', d: 'ต่อทีวีหรือโปรเจกเตอร์แล้วเลือกให้แต่ละจอแสดงคนละอย่าง เช่น เนื้อร้องตัวใหญ่ วงดนตรี หรือคิวเพลง (ปุ่ม L)' },
  { c: 'live', at: drawer('live'), open: () => live.show('cams'), t: 'กล้องขึ้นจอ', d: 'ใช้มือถือหรือกล้อง USB ถ่ายคนร้องขึ้นเวที ตัดหรือเบลอฉากหลังได้ ภาพไม่ถูกบันทึก' },
  { c: 'live', at: drawer('live'), open: () => live.show('air'), t: 'ถ่ายทอดสด', d: 'ไลฟ์ไป YouTube, Facebook และ TikTok พร้อมกันได้ วางคีย์สตรีมครั้งเดียวแล้วกดเริ่ม คนดูจะไม่เห็นปุ่มควบคุม' },

  { c: 'settings', at: drawer('settings'), open: () => settings.show('look'), t: 'หน้าตา', d: 'ธีม แบบอักษร ขนาดเนื้อเพลง รูปพื้นหลังของคุณเอง และให้วงดนตรี 3 มิติขึ้นเวทีในธีมไหนก็ได้' },
  { c: 'settings', at: drawer('settings'), open: () => settings.show('chords'), t: 'คอร์ด', d: 'คอร์ดแบบง่ายสำหรับมือใหม่ ตั้งคาโป้เองหรือให้โปรแกรมเลือกช่องที่จับง่ายที่สุด' },
  { c: 'settings', at: drawer('settings'), open: () => settings.show('sing'), t: 'การร้อง', d: 'ขึ้นเพลงต่อไปเอง อัดเสียงที่ร้อง เสียงประกาศคะแนน และปรับทุกเพลงให้ดังเท่ากัน' },
  { c: 'settings', at: drawer('settings'), open: () => settings.show('device'), t: 'ลำโพงและไมค์', d: 'เปลี่ยนอุปกรณ์ หาไมค์ที่มีเสียง และชดเชยเสียงช้าของทีวีหรือบลูทูธ' },
  { c: 'settings', at: drawer('settings'), open: () => settings.show('library'), t: 'คลังเพลง', d: 'เพิ่มโฟลเดอร์หรือไฟล์เพลงใหม่ หรือลากมาวางบนหน้าต่างได้ทุกเมื่อ' },
  { c: 'settings', at: drawer('settings'), open: () => settings.show('keys'), t: 'ปุ่มลัด', d: 'ปุ่มทั้งหมดอยู่หน้านี้ ที่ใช้บ่อยคือ Space, N, M, + และ − และ F11 สำหรับเต็มจอ' },
  { c: 'settings', at: drawer('settings'), open: () => settings.show('about'), t: 'เกี่ยวกับ', d: 'เปิดการสอนนี้หรือหน้าตั้งค่าทีละขั้นอีกครั้ง รับไลเซนส์ฟรี และอัปเดตเวอร์ชันใหม่ได้ที่นี่' },
]

// ---------------------------------------------------------------- the choice of chapters
const seen = () => ui('toured') ?? {}
const mark = id => { if (!seen()[id]) setUi({ toured: { ...seen(), [id]: true } }) }
const stepsOf = ids => steps.filter(s => ids.includes(s.c) && (!s.when || s.when()))
let menu = null

function choose() {
  if (!main || root || menu?.isConnected || document.querySelector('.setup')) return
  if (S.state.phase !== 'idle') { toast('ร้องเพลงนี้จบก่อน แล้วค่อยเปิดการสอนนะคะ'); return }
  sheet.close()
  const start = ids => { menu.close(); play(ids) }
  menu = dialog('KaraokeX ทำอะไรได้บ้าง', [
    h('p.muted', 'เลือกเรื่องที่อยากดู หรือดูทั้งหมดรวดเดียว ปิดกลางทางได้เสมอ'),
    h('div.setcards', chapters.map((c, i) => h('button.setcard.card.can', { type: 'button', style: { '--i': i }, onclick: () => start([c.id]) }, icon(c.icon), h('b', c.name), h('small.muted', c.text), seen()[c.id] && h('span.donemark', { title: 'ดูแล้ว' }, icon('check'))))),
    h('label.opt', h('span.grow', 'แนะนำเมื่อเปิดหน้าใหม่ครั้งแรก', h('small.muted', 'ปิดได้ถ้าไม่อยากให้สอนอีก')), toggle(ui('tips'), v => setUi({ tips: v }), 'แนะนำเมื่อเปิดหน้าใหม่ครั้งแรก')),
    h('div.row.end', button('ปิด', null, () => menu.close(), 'ghost'), button('สอนทั้งหมด', 'play', () => start(chapters.map(c => c.id)), 'main', { autofocus: true })),
  ], { wide: true })
}

// ---------------------------------------------------------------- walking through the steps
let root = null, spot, card, list = [], at = 0, turn = 0, timer = 0, demo = false, moving = Promise.resolve(), found = null
const until = async (test, ms) => { for (const end = performance.now() + ms; !test() && performance.now() < end;) await new Promise(r => setTimeout(r, 40)); return test() }

function play(ids) {
  list = stepsOf(ids)
  spot = h('div.spot')
  card = h('section.panel.tourcard', { role: 'dialog', 'aria-modal': 'true', 'aria-live': 'polite', tabindex: '-1' })
  root = h('div.tour', spot, card)
  document.getElementById('layer').append(root)
  document.body.dataset.tour = ''
  timer = setInterval(place, 80) // drawers slide in and fill themselves later
  go(0)
}

/** The sample song stands still at its first words, so that everything of the stage can be seen in peace. */
async function setStage(wanted) {
  if (wanted === demo) return
  if (wanted) {
    demo = true
    try { await ask('demo') } catch (e) { toast(e.message, 'error'); return }
    if (!await until(() => S.state.phase === 'singing' && S.state.playing, 12000)) return
    await tell('seek', { t: (S.song?.first ?? 0) + 1500 })
    await tell('pause', { on: true })
  } else {
    await tell('stop')
    await until(() => S.state.phase === 'idle', 3000)
    demo = false
  }
}
/** One after the other: whoever clicks fast must not start and stop the song at once. */
const stage = wanted => moving = moving.then(() => setStage(wanted))

async function go(i) {
  const my = ++turn, s = list[at = i]
  found = null
  if (!s.open) sheet.close()
  draw(s)
  if (demo !== !!s.stage) { card.classList.add('wait'); await stage(!!s.stage); if (my !== turn || !root) return; card.classList.remove('wait') }
  s.open?.()
  place()
}
function draw(s) {
  const c = chapters.find(x => x.id === s.c), last = at === list.length - 1
  card.setAttribute('aria-label', s.t)
  card.classList.remove('wait')
  fill(card, h('header', h('span.tag', c.name), h('span.muted.num.grow', `${at + 1} / ${list.length}`), iconButton('close', 'ปิดการสอน (Esc)', () => stop(false), 'ghost small')),
    h('h2', s.t), h('p', s.d), h('div.gauge', h('i', { style: { width: (at + 1) / list.length * 100 + '%' } })),
    h('div.row', button('ปิดการสอน', null, () => stop(false), 'ghost small'), h('span.grow'), at > 0 && iconButton('back', 'ย้อนกลับ (←)', back), button(last ? 'เสร็จแล้ว' : 'ต่อไป', last ? 'check' : 'play', next, 'main')))
  card.focus({ preventScroll: true })
}
function next() {
  const s = list[at], after = list[at + 1]
  if (after?.c !== s.c) mark(s.c)
  after ? go(at + 1) : stop(true)
}
const back = () => { if (at > 0) go(at - 1) }

async function stop(whole) {
  if (!root) return
  turn++
  clearInterval(timer)
  root.remove()
  root = null
  delete document.body.dataset.tour
  sheet.close()
  await stage(false)
  if (whole) { fx.confetti(110); choose() } else toast('ปิดการสอนแล้ว เปิดดูใหม่ได้ที่ปุ่ม “สอนใช้งาน” หน้าแรก')
}

/** Puts the light on its target and the card where there is room beside it. */
function place() {
  if (!root) return
  const s = list[at], W = innerWidth, H = innerHeight, gap = 18
  let r = null
  if (s.at && demo === !!s.stage) for (const e of document.querySelectorAll(s.at)) {
    const b = e.getBoundingClientRect()
    if (!b.width || !b.height) continue
    if (!found) { found = e; e.scrollIntoView({ block: 'nearest' }) }
    r = r ? { l: Math.min(r.l, b.left), t: Math.min(r.t, b.top), r: Math.max(r.r, b.right), b: Math.max(r.b, b.bottom) } : { l: b.left, t: b.top, r: b.right, b: b.bottom }
  }
  if (r && found?.closest('.home,.stage')) r.b = Math.min(r.b, document.querySelector('.bar').getBoundingClientRect().top - 12) // the bar lies on top of both
  const w = card.offsetWidth, c = card.offsetHeight
  root.classList.toggle('blank', !r)
  let x = (W - w) / 2, y = (H - c) / 2
  if (r) {
    r = { l: Math.max(4, r.l - 8), t: Math.max(4, r.t - 8), r: Math.min(W - 4, r.r + 8), b: Math.min(H - 4, r.b + 8) }
    Object.assign(spot.style, { left: r.l + 'px', top: r.t + 'px', width: r.r - r.l + 'px', height: r.b - r.t + 'px' })
    x = (r.l + r.r - w) / 2
    if (r.b + gap + c < H) y = r.b + gap
    else if (r.t - gap - c > 0) y = r.t - gap - c
    else { y = (r.t + r.b - c) / 2; x = r.l - gap - w > 0 ? r.l - gap - w : r.r + gap + w < W ? r.r + gap : x; if (x === (r.l + r.r - w) / 2) y = r.b - c - gap }
  }
  card.style.transform = `translate(${Math.round(clamp(x, 10, Math.max(10, W - w - 10)))}px,${Math.round(clamp(y, 10, Math.max(10, H - c - 10)))}px)`
}

// while it runs, the keys turn its pages and nothing else
addEventListener('keydown', e => {
  if (!root || e.key === 'F11') return
  e.stopImmediatePropagation()
  if (e.key === 'Escape') stop(false)
  else if (e.key === 'ArrowRight' && !e.repeat) next()
  else if (e.key === 'ArrowLeft' && !e.repeat) back()
  else if (e.key === 'Tab') { // stays inside the card
    const all = [...card.querySelectorAll('button')], i = all.indexOf(document.activeElement)
    e.preventDefault()
    all[(i + (e.shiftKey ? all.length - 1 : 1) + (i < 0 && e.shiftKey ? 1 : 0)) % all.length].focus()
  } else if (!['Enter', ' '].includes(e.key)) e.preventDefault()
  else if (!e.target.closest?.('button')) { e.preventDefault(); if (!e.repeat) next() }
}, true)
// somebody started a song from a phone: the words come first
on('state', m => { if (m.phase !== 'idle' && !demo) { if (root) stop(false); menu?.close() } })
on('tour.open', choose)

// ---------------------------------------------------------------- a word in a drawer that is opened for the first time
const about = { sound: 'sound', gifts: 'party', honours: 'party', live: 'live', settings: 'settings' }
let tip = null
on('sheet', m => {
  tip?.remove()
  tip = null
  const c = chapters.find(x => x.id === about[m.name])
  if (!main || !c || root || !ui('tips') || seen()[c.id] || S.state.phase !== 'idle') return
  const off = () => { tip?.remove(); tip = null }
  tip = h('div.tipline.card', icon('help'), h('span.grow', `เปิด “${c.name}” ครั้งแรก ดูวิธีใช้ไหม`), button('ดูเลย', 'play', () => { off(); play([c.id]) }, 'small main'), button('ไม่ต้องแนะนำอีก', null, () => { off(); setUi({ tips: false }); toast('ปิดคำแนะนำแล้ว เปิดใหม่ได้ที่ ตั้งค่า › เกี่ยวกับ') }, 'small ghost'), iconButton('close', 'ไม่ดูเรื่องนี้', () => { off(); mark(c.id) }, 'small ghost'))
  document.querySelector(`${drawer(m.name)}>.body`)?.prepend(tip)
})
