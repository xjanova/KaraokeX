// The page that says what every screen shows, and the cameras: pairing phones, finding USB cameras, the picture behind the singer.
import { S, h, fill, icon, iconButton, button, dial, toggle, choose, segments, on, ask, tell, toast, confirm, uiOf, sceneOf, visualScenes, clamp } from './core.js'
import { tellSoon, userFile } from './host.js'
import * as sheet from './sheet.js'
import { qr } from './gifts.js'
import { places, put, below, withCams } from './cams.js'
import { Shot, open_ } from './cam/shot.js'
import { problems, devices, waiting } from './cam/feed.js'
import * as air from './airpage.js'
import { targets, styles } from './visual.js'

const body = h('div.pane')
let tab = 'screens', screen = '', chosen = ''
const tabs = h('div.tabs', { role: 'tablist' }, [['screens', 'จอแสดงผล', 'screen'], ['cams', 'กล้อง', 'camera'], ['air', 'ถ่ายทอดสด', 'live']].map(([v, text, ic]) => h('button', { type: 'button', role: 'tab', 'data-v': v, onclick: () => go(v) }, icon(ic), h('span', text))))

// ---------------------------------------------------------------- drawing: pictures of cameras live on while the page around them changes
const shots = new Map()
let used = new Set(), drawn = ''
function shot(key, cam, options) {
  used.add(key)
  if (!shots.has(key)) shots.set(key, new Shot(cam, options))
  const s = shots.get(key)
  s.update(cam)
  return s
}
const rest = () => { for (const s of shots.values()) s.close(); shots.clear(); drawn = '' }
const open = () => sheet.name() === 'live'
/** What a slider changes does not need a new page. */
const loose = /(^|\.)(camSize|camFade|camX|camY|zoom|light|soft|blur|near|key|rimColour|width|height|seconds|kbps|dropped)$/
const shape = () => JSON.stringify([tab, screen, chosen, found, busy, S.screens, S.cams, tab === 'cams' ? S.state.phase === 'idle' : 0, tab === 'air' ? S.air : 0], (k, v) => loose.test(k) && typeof v !== 'object' ? undefined : v)
function draw(force) {
  if (!open()) return
  const now = shape()
  if (now === drawn && !force) { refresh(); return }
  if (tab === 'air' && !force && body.contains(document.activeElement) && document.activeElement.matches('input')) return // somebody is typing a key
  drawn = now
  for (const t of tabs.children) { t.classList.toggle('on', t.dataset.v === tab); t.setAttribute('aria-selected', String(t.dataset.v === tab)) }
  const at = body.scrollTop
  used = new Set()
  fill(body, tab === 'screens' ? screensPage() : tab === 'cams' ? camsPage() : air.page(() => draw(true), () => { screen = 'air'; go('screens') }))
  for (const [k, s] of shots) if (!used.has(k)) { s.close(); shots.delete(k) }
  refresh()
  body.scrollTop = at
}
function go(v) { tab = v; body.scrollTop = 0; draw() }
const opt = (text, small, control) => h('label.opt', h('span.grow', text, small && h('small.muted', small)), control)
const percent = v => Math.round(v * 100) + '%'
const action = async (cmd, args, done) => { try { const r = await ask(cmd, args); done?.(r) } catch (e) { toast(e.message, 'error'); draw(true) } }

// ================================================================ screens
const W = '<path d="M9 26h46M17 31h30" class="w"/>', person = '<path class="p" d="M32 9a5 5 0 1 1 0 10 5 5 0 0 1 0-10zM20 36c0-9 5-14 12-14s12 5 12 14z"/>'
const scenes = {
  karaoke: ['คาราโอเกะ', 'เนื้อเพลง ทำนอง คะแนน', '<path d="M8 6h20M44 6h12" class="t"/><path d="M8 15h7M19 12h6M29 17h8M41 13h6M51 16h5" class="n"/>' + W],
  singer: ['นักร้องเต็มจอ', 'กล้องกับเนื้อเพลง', person + W],
  camera: ['กล้องอย่างเดียว', 'ไม่มีเนื้อเพลง', person],
  words: ['เนื้อร้องตัวใหญ่', 'จอสำหรับคนร้อง', '<path d="M7 14h50M12 24h40" class="w big"/>'],
  band: ['วงดนตรี 3 มิติ', 'เล่นตามโน้ตของเพลง', '<g transform="translate(-9 9) scale(.75)">' + person + '</g><g transform="translate(25 9) scale(.75)">' + person + '</g>' + person],
  gifts: ['กำแพงของขวัญ', 'QR และสายเปย์คืนนี้', '<rect x="7" y="9" width="14" height="14" class="t box"/><path d="M27 12h16M27 19h16M27 26h16" class="n"/><path d="M48 12h9M48 19h9M48 26h9" class="t"/>'],
  queue: ['คิวและอันดับ', 'เพลงต่อไป คะแนนวันนี้', '<path d="M8 11h20M8 18h20M8 25h20" class="n"/><path d="M36 11h20M36 18h20M36 25h20" class="t"/>'],
  picture: ['รูปหรือป้ายร้าน', 'เลือกรูปเอง', '<circle cx="20" cy="12" r="4" class="n fill"/><path d="M6 31l15-12 9 7 12-13 16 18z" class="p"/>'],
  black: ['จอดำ', 'พักจอไว้ก่อน', ''],
}
const drawing = v => { const t = document.createElement('template'); t.innerHTML = `<svg class="scenepic" viewBox="0 0 64 36" aria-hidden="true">${scenes[v][2]}</svg>`; return t.content.firstChild }
const names = { lane: 'แถบทำนองและเส้นเสียงร้อง', score: 'คะแนนและดาว', songcard: 'ชื่อเพลงและคีย์', feed: 'ชื่อคนส่งของขวัญ', gifts: 'ของขวัญบินบนจอ', foot: 'เพลงต่อไป และ QR ส่งของขวัญ', bandOver: 'วงดนตรีบนเวที', lights: 'ไฟเวทีตามจังหวะ', chords: 'คอร์ดเพลง', tab: 'แท็บกีตาร์' }
const details = {
  karaoke: ['lane', 'score', 'songcard', 'feed', 'gifts', 'foot', 'bandOver', 'lights', 'chords', 'tab'], singer: ['lane', 'score', 'songcard', 'feed', 'gifts', 'foot', 'bandOver', 'chords', 'tab'],
  camera: ['score', 'songcard', 'feed', 'gifts', 'foot', 'bandOver'], band: ['score', 'songcard', 'feed', 'gifts', 'foot'], words: ['lane', 'songcard', 'chords', 'tab'], gifts: ['gifts'], queue: ['gifts'], picture: ['gifts'], black: [],
}
const themes = [['', 'ตามหน้าต่างหลัก'], ['neon', 'นีออน'], ['fair', 'งานวัด'], ['sea', 'ทะเล'], ['band', 'วงดนตรี']]

const screenOf = () => S.screens.find(s => s.id === screen) ?? S.screens.find(s => s.on && !s.own && !s.air && s.id !== 'main') ?? S.screens[0]
const title = s => s.id === 'main' ? 'หน้าต่างนี้' : s.name || `จอ ${s.number}`
/** Everything except the scene and the theme is remembered for each scene, so that a screen can go back and forth. */
const change = (s, name, v) => tellSoon('screen ' + s.id + name, 'screen.show', { screen: s.id, set: { [['scene', 'theme'].includes(name) ? name : sceneOf(s.ui) + '.' + name]: v } })

function screenCard(s) {
  const own = s.id === 'main', sw = !own && !s.air && toggle(s.on, v => action('screen.on', { screen: s.id, on: v }), `เปิดจอ ${title(s)}`)
  return h('div.screencard.card.can', { class: s.id === screenOf().id ? 'pick' : '' },
    h('button.grow', { type: 'button', 'aria-pressed': String(s.id === screenOf().id), onclick: () => { screen = s.id; draw() } }, h('span.monitor', { class: s.height > s.width ? 'upright' : '' }, own ? icon('home') : s.air ? icon('live') : s.number), h('span.names', h('b.clip', title(s)), h('small.muted.num', own ? 'จอที่ใช้ควบคุม' : s.air ? (s.on ? 'กำลังไลฟ์' : 'ไม่ขึ้นจอในห้อง') : `${s.width}×${s.height}`))), sw)
}

const shapeOf = s => s.id === 'main' ? innerWidth / innerHeight : s.width / s.height || 16 / 9
let stagePicture = null
/** A small stage with the real cameras in their real places; they can be dragged. */
function preview(s) {
  const wide = shapeOf(s), sc = sceneOf(s.ui), get = name => uiOf(s.ui, name)
  const theme = get('theme'), own = get('background'), file = sc === 'picture' ? get('picture') && userFile(get('picture')) : own ? userFile(own) : theme === 'band' ? '' : `img/bg-${theme}.jpg`
  const layer = h('div.piccams'), kind = withCams.includes(sc) ? get('cam') : 'off', pick = get('camPick'), live = kind === 'off' ? [] : S.cams.list.filter(c => c.on && c.live && (!pick || pick === c.id)).slice(0, 4)
  const box = h('div.stagepic', { class: `sc-${sc} th-${theme}`, style: { aspectRatio: String(wide) } }, file && h('img', { src: file, alt: '', style: { objectFit: sc === 'picture' ? get('pictureFit') : 'cover' } }), layer,
    ['karaoke', 'singer'].includes(sc) && get('songcard') && h('i.pc'), ['karaoke', 'singer', 'camera', 'band'].includes(sc) && get('score') && h('i.ps'), ['karaoke', 'singer', 'words'].includes(sc) && get('lane') && h('i.pl'),
    ['karaoke', 'singer', 'words'].includes(sc) && h('div.pw', h('i'), h('i')), !['karaoke', 'singer', 'camera', 'picture'].includes(sc) && drawing(sc))
  const at = { x: get('camX'), y: get('camY'), size: get('camSize') }
  const lay = () => put([...layer.children].map(e => e.shot), places(kind, wide, live.map(c => { const v = shots.get('stage' + c.id); return { ratio: v?.width ? v.width / v.height : c.width ? c.width / c.height : 0, open: open_(c.look) } }), { ...at, top: below(theme, get('score') && sc !== 'camera') }))
  layer.classList.add('how-' + kind)
  layer.style.opacity = get('camFade')
  for (const c of live) { const v = shot('stage' + c.id, c, { limit: 400, rate: 10, changed: () => stagePicture?.lay() }); v.root.shot = v; layer.append(v.root) }
  if (live.length && kind !== 'full') {
    let held = false
    box.classList.add('hold')
    box.title = 'ลากเพื่อย้ายกล้อง ดับเบิลคลิกเพื่อกลับที่เดิม'
    const move = e => {
      const r = box.getBoundingClientRect(), x = clamp((e.clientX - r.left) / r.width, 0, 1), y = clamp((e.clientY - r.top) / r.height, 0, 1)
      if (kind === 'side') { const v = x < 0.5 ? 0 : 1; if (v !== at.x) change(s, 'camX', at.x = v) } else { change(s, 'camX', at.x = Math.round(x * 1000) / 1000); if (kind === 'corner') change(s, 'camY', at.y = Math.round(y * 1000) / 1000) }
      lay()
    }
    box.addEventListener('pointerdown', e => { held = true; box.setPointerCapture(e.pointerId); move(e) })
    box.addEventListener('pointermove', e => { if (held) move(e) })
    for (const e of ['pointerup', 'pointercancel']) box.addEventListener(e, () => { held = false })
    box.addEventListener('dblclick', () => { at.x = at.y = null; change(s, 'camX', null); change(s, 'camY', null); lay() })
  }
  stagePicture = { lay, at, layer }
  return box
}

function screensPage() {
  const s = screenOf()
  if (!s) return h('div.spinner')
  screen = s.id
  const mine = s.id === 'main', sc = sceneOf(s.ui), get = name => uiOf(s.ui, name), others = S.screens.filter(x => x.id !== 'main' && !x.own && !x.air), live = S.cams.list.filter(c => c.on)
  const has = name => s.ui[sc + '.' + name] ?? s.ui[name] ?? null
  return [
    h('div.screencards', S.screens.filter(x => !x.own).map(screenCard)),
    others.length ? h('div.wraprow', button('ดูเลขจอ', 'eye', () => tell('screen.names'), 'small'), h('span.muted', 'เลขใหญ่จะขึ้นบนทุกจอครู่หนึ่ง จะได้รู้ว่าจอไหนคือจอไหน')) : h('p.muted', 'ต่อทีวีหรือจอเพิ่มด้วยสาย HDMI (ทีวีไร้สายกด ⊞ + K) แล้วเลือก “ขยายจอ” ใน Windows จอใหม่จะขึ้นที่นี่เอง'),
    h('div.showhead', h('div.showpic', { style: { flexBasis: `${(15 * shapeOf(s)).toFixed(1)}rem` } }, preview(s)), h('div.grow', h('h3', `${title(s)} แสดง`), h('p.muted', s.air ? 'คนดูไลฟ์เห็นภาพนี้ โดยไม่มีปุ่มควบคุมและ QR ของในห้อง' : !mine && !s.on ? 'จอนี้ยังปิดอยู่ ตั้งค่าไว้ก่อนได้ แล้วค่อยเปิดสวิตช์ด้านบน' : scenes[sc][0]),
      s.air && button('ไปหน้าถ่ายทอดสด', 'live', () => go('air'), 'small'), !mine && !s.air && !s.on && button('เปิดจอนี้', 'screen', () => action('screen.on', { screen: s.id, on: true }), 'main'))),
    h('div.scenes', Object.keys(scenes).filter(v => !mine || ['karaoke', 'singer'].includes(v)).map(v => h('button.scene.card.can', { type: 'button', class: v === sc ? 'pick' : '', 'aria-pressed': String(v === sc), onclick: () => change(s, 'scene', v) }, drawing(v), h('b', scenes[v][0]), h('small.muted', scenes[v][1])))),
    sc === 'picture' && h('div.wraprow', button(get('picture') ? 'เปลี่ยนรูป' : 'เลือกรูป', 'folder', () => action('screen.picture', {}, r => r && change(s, 'picture', r.name)), 'main'), get('picture') && segments([['cover', 'เต็มจอ'], ['contain', 'เห็นทั้งรูป']], get('pictureFit'), v => change(s, 'pictureFit', v))),
    withCams.includes(sc) && [h('h3', 'กล้องบนจอนี้'), !live.length && h('p.muted', S.cams.list.length ? 'ยังไม่มีกล้องที่กดขึ้นจอ' : 'ยังไม่ได้ต่อกล้อง', ' ', button('ไปหน้ากล้อง', 'camera', () => go('cams'), 'small')),
      segments([['off', 'ไม่แสดง'], ['full', 'เต็มจอ'], ['stand', 'ยืนบนเวที'], ['corner', 'กรอบเล็ก'], ['side', 'ข้างเวที']], get('cam'), v => change(s, 'cam', v)),
      get('cam') === 'stand' && h('p.muted', 'สวยที่สุดเมื่อกล้องนั้นตั้งฉากหลังเป็น “ตัดคน” หรือ “ฉากเขียว”'),
      get('cam') !== 'off' && live.length > 1 && h('label.field', h('span', 'กล้องที่แสดง'), choose([['', 'ทุกกล้องที่ขึ้นจอ'], ...S.cams.list.map(c => [c.id, c.name])], get('camPick'), v => change(s, 'camPick', v), 'กล้องที่แสดง')),
      !['off', 'full'].includes(get('cam')) && dial({ label: 'ขนาด', min: 0.4, max: 1.8, step: 0.02, value: get('camSize'), show: percent, oninput: v => { change(s, 'camSize', v); if (stagePicture) { stagePicture.at.size = v; stagePicture.lay() } } }),
      get('cam') !== 'off' && dial({ label: 'ความทึบ', min: 0.2, max: 1, step: 0.02, value: get('camFade'), show: percent, oninput: v => { change(s, 'camFade', v); if (stagePicture) stagePicture.layer.style.opacity = v } }),
      get('cam') !== 'off' && h('p.muted', 'ตอนร้องคาราโอเกะแบบวีดีโอ กล้องจะย้ายไปอยู่ข้างวีดีโอเอง')],
    details[sc].length > 0 && [h('h3', 'สิ่งที่อยู่บนจอ'), h('div.optgrid', details[sc].filter(n => !mine || !['foot', 'chords', 'tab'].includes(n)).map(n => opt(names[n], '', toggle(get(n), v => change(s, n, v), names[n]))))],
    !mine && !['black', 'picture'].includes(sc) && [h('h3', 'หน้าตาของจอนี้'), h('label.field', h('span', 'ธีม'), segments(themes, s.ui.theme ?? '', v => change(s, 'theme', v || null))),
      ['karaoke', 'singer', 'words'].includes(sc) && h('label.field', h('span', 'ขนาดเนื้อเพลง'), segments([[0.8, 'เล็ก'], [1, 'ปกติ'], [1.2, 'ใหญ่'], [1.4, 'ใหญ่มาก'], [1.7, 'ใหญ่ที่สุด']], get('lyricSize'), v => change(s, 'lyricSize', v)))],
    !mine && visualScenes.includes(sc) && [
      h('label.field', h('span', 'กราฟิกตามเพลง'), choose([['', 'ตามหน้าต่างหลัก'], ...targets], has('visual') ?? '', v => change(s, 'visual', v || null), 'กราฟิกตามเพลง')),
      h('label.field', h('span', 'รูปแบบกราฟิก'), choose([['', 'ตามหน้าต่างหลัก'], ...styles], has('visualStyle') ?? '', v => change(s, 'visualStyle', v || null), 'รูปแบบกราฟิก'))],
    h('div.wraprow.foothold', !mine && !s.air && others.length > 1 && button('ใช้แบบนี้กับทุกจอ', 'screen', () => action('screen.show', { screen: s.id, all: true }, () => toast('ทุกจอแสดงแบบเดียวกันแล้ว'))),
      Object.keys(s.ui).some(k => has(k) !== null || k.includes('.')) && button('กลับค่าเริ่มต้น', 'repeat', () => action('screen.show', { screen: s.id, reset: true }))),
  ]
}

// ================================================================ cameras
let found = null, busy = ''
async function findUsb() {
  if (busy) return
  busy = 'usb'
  found = null
  draw()
  try {
    const all = await devices()
    const fresh = all.filter(d => !S.cams.list.some(c => c.device === d.deviceId || c.label && c.label === d.label)).map(d => ({ device: d.deviceId, label: d.label }))
    found = { list: fresh, text: fresh.length ? '' : all.length ? 'กล้อง USB ที่เสียบอยู่เพิ่มครบทุกตัวแล้ว' : 'ไม่พบกล้อง เสียบกล้อง USB แล้วลองใหม่นะคะ' }
    if (fresh.length === 1) { await add(fresh[0]); found = null }
  } catch (e) { found = { list: [], text: e.name === 'NotFoundError' ? 'ไม่พบกล้อง เสียบกล้อง USB แล้วลองใหม่นะคะ' : problems[e.name] ?? e.message, privacy: e.name === 'NotAllowedError' } }
  busy = ''
  draw(true)
}
async function add(d) {
  const r = await ask('cam.add', d)
  chosen = r.cam
  if (found) found.list = found.list.filter(x => x.device !== d.device)
  toast('เพิ่มกล้องแล้ว และขึ้นจอให้เลย')
}
async function pair(args) {
  busy = 'pair'
  draw()
  await action('cam.pair', args, r => { if (args.home === false && !r.site) toast('ยังติดต่อเว็บไม่ได้ ใช้ QR ของเครื่องนี้ไปก่อนนะคะ', 'error') })
  busy = ''
  draw(true)
}
const look = (c, name, v) => tellSoon('look ' + c.id + name, 'cam.set', { cam: c.id, set: { [name]: v } })

/** A phone opens the page of the site from anywhere, but its picture gets through only inside the same network. */
function stateOf(c) {
  if (c.fault) return ['warn', c.fault]
  if (!c.live) return ['muted', 'มือถือหลุดไป รอต่อกลับมาเอง']
  if (c.phone && waiting(c.id) > (c.web ? 16_000 : 9000)) return ['warn', 'ต่อแล้ว แต่ภาพยังมาไม่ถึง ให้มือถือใช้ Wi‑Fi เดียวกับเครื่องนี้ (Wi‑Fi สำหรับแขกมักใช้ไม่ได้)']
  return c.on ? ['onair', 'ขึ้นจออยู่'] : ['muted', 'พร้อมขึ้นจอ']
}
function camCard(c) {
  const name = h('input.camname', { type: 'text', value: c.name, maxlength: '40', 'aria-label': 'ชื่อกล้อง', onchange: () => name.value.trim() && action('cam.set', { cam: c.id, name: name.value.trim() }), onkeydown: e => { if (e.key === 'Enter') name.blur() } })
  const [cls, text] = stateOf(c), state = h('small', { class: cls, 'data-state': c.id }, text)
  return h('div.camcard.card', { class: c.id === chosen ? 'pick' : '' }, h('button.camthumb', { type: 'button', title: 'แต่งภาพ', 'aria-label': `แต่งภาพ ${c.name}`, onclick: () => { chosen = c.id; draw() } }, icon(c.phone ? 'phone' : 'camera'), c.live && !c.fault && shot('thumb' + c.id, c, { plain: true }).root),
    h('div.grow', name, state), h('label.row.onoff', h('span', 'ขึ้นจอ'), toggle(c.on, v => action('cam.set', { cam: c.id, on: v }), `ขึ้นจอ ${c.name}`)),
    iconButton('sliders', 'แต่งภาพและฉากหลัง', () => { chosen = chosen === c.id ? '' : c.id; draw() }, c.id === chosen ? 'on small' : 'small'),
    iconButton('trash', 'เอากล้องนี้ออก', async () => { if (await confirm('เอากล้องนี้ออกไหม', `“${c.name}” จะหายจากทุกจอ และค่าที่แต่งภาพไว้จะหายไปด้วย`, 'เอาออก', true)) action('cam.remove', { cam: c.id }) }, 'small ghost'))
}

const behind = [['none', 'ภาพปกติ', 'เห็นห้องตามจริง'], ['fade', 'ขอบฟุ้ง', 'ขอบภาพกลืนไปกับเวที'], ['cut', 'ตัดคน', 'วางคนลงบนเวที'], ['blur', 'เบลอหลัง', 'คนชัด ห้องเบลอ'], ['picture', 'เปลี่ยนฉาก', 'ใช้รูปเป็นฉากหลัง'], ['green', 'ฉากเขียว', 'มีผ้าเขียวหรือฟ้า คมที่สุด']]
const sceneries = [['img/bg-neon.jpg', 'คอนเสิร์ต'], ['img/bg-fair.jpg', 'งานวัด'], ['img/bg-sea.jpg', 'ทะเล']]
function editor(c) {
  const l = c.look, bg = l.bg ?? 'none', person = ['cut', 'blur', 'picture'].includes(bg), key = h('input', { type: 'color', value: l.key || '#00b140', 'aria-label': 'สีของฉาก', oninput: () => look(c, 'key', key.value) })
  const view = shot('edit' + c.id, c, { limit: 640, rate: 20, changed: () => { if (view.width) box.style.aspectRatio = `${view.width}/${view.height}` } })
  const box = h('div.lookpic', { class: bg === 'green' ? 'pickable' : '', style: { aspectRatio: view.width ? `${view.width}/${view.height}` : '16/9' }, onclick: e => { if (bg === 'green') { const col = colourAt(view, box, e); if (col) { key.value = col; look(c, 'key', col) } } } }, h('img', { src: `img/bg-${['fair', 'sea'].includes(S.ui.theme) ? S.ui.theme : 'neon'}.jpg`, alt: '' }), view.root)
  view.sink = h('small.muted.num')
  const range = (name, label, v, min, max, show = percent) => dial({ label, min, max, step: 0.01, value: l[name] ?? v, show, oninput: x => look(c, name, x) })
  return h('section.lookbox.card', h('div.lookgrid', h('div', box, view.sink), h('div.behind', behind.map(([v, text, small]) => h('button.card.can', { type: 'button', class: v === bg ? 'pick' : '', 'aria-pressed': String(v === bg), onclick: () => { look(c, 'bg', v); if (v === 'picture' && !l.picture) look(c, 'picture', sceneries[0][0]); if (v === 'green' && !l.key) { const col = clothOf(view); if (col) look(c, 'key', col) } } }, h('b', text), h('small.muted', small))))),
    bg === 'picture' && h('div.wraprow', sceneries.map(([v, text]) => h('button.scenery', { type: 'button', class: l.picture === v ? 'on' : '', title: text, 'aria-label': text, onclick: () => look(c, 'picture', v) }, h('img', { src: v, alt: '' }))),
      l.picture && !l.picture.startsWith('img/') && h('span.scenery.on', h('img', { src: userFile(l.picture), alt: '' })), button('เลือกรูปเอง', 'folder', () => action('cam.picture', {}, r => r && look(c, 'picture', r.name)))),
    bg === 'green' && [h('div.row', key, h('span.muted', 'แตะที่ผ้าในภาพ เพื่อเลือกสีที่จะเอาออก')), range('near', 'เอาสีออกมากแค่ไหน', 0.35, 0, 1)],
    bg === 'blur' && range('blur', 'ความเบลอ', 0.5, 0.05, 1),
    bg === 'cut' && h('div.row', h('span', 'ขอบตัวคน'), segments([['none', 'ไม่มี'], ['glow', 'เรืองแสง'], ['line', 'เส้นขอบ']], l.rim ?? 'none', v => look(c, 'rim', v)), ['glow', 'line'].includes(l.rim) && h('input', { type: 'color', value: l.rimColour || getComputedStyle(document.documentElement).getPropertyValue('--main-flat').trim(), 'aria-label': 'สีของขอบ', oninput: e => look(c, 'rimColour', e.target.value) })),
    bg !== 'none' && range('soft', bg === 'fade' ? 'ความกว้างของขอบ' : 'ความนุ่มของขอบ', 0.35, 0, 1),
    person && h('p.muted', 'ตัดได้เนียนเมื่อแสงส่องหน้าคนพอ และเสื้อไม่กลืนกับผนัง'),
    h('div.optgrid', opt('กลับซ้ายขวาเหมือนกระจก', '', toggle(!!l.mirror, v => look(c, 'mirror', v), 'กลับซ้ายขวาเหมือนกระจก'))),
    range('zoom', 'ซูม', 1, 1, 3, v => v.toFixed(1) + '×'), range('light', 'ความสว่าง', 1, 0.5, 1.7),
    !c.phone && h('label.field', h('span', 'ความละเอียด'), segments([[480, 'ประหยัด'], [720, 'ปกติ'], [1080, 'สูง']], l.size ?? 720, v => look(c, 'size', v))))
}
const hex = c => '#' + c.map(n => Math.round(n).toString(16).padStart(2, '0')).join('')
/** The cloth behind the singer: what is strongly green or blue on both sides of the picture. */
function clothOf(view) {
  if (!view.video.videoWidth) return ''
  const g = h('canvas', { width: 32, height: 18 }).getContext('2d'), cloth = []
  g.drawImage(view.video, 0, 0, 32, 18)
  const d = g.getImageData(0, 0, 32, 18).data
  for (let i = 0; i < d.length; i += 4) {
    const x = i / 4 % 32, p = [d[i], d[i + 1], d[i + 2]], strong = Math.max(p[1] - Math.max(p[0], p[2]), p[2] - Math.max(p[0], p[1]))
    if ((x < 8 || x > 23) && strong > 30) cloth.push([strong, p])
  }
  if (cloth.length < 60) return ''
  const best = cloth.sort((a, b) => b[0] - a[0]).slice(0, cloth.length >> 1)
  return hex([0, 1, 2].map(k => best.reduce((sum, [, p]) => sum + p[k], 0) / best.length))
}
/** The colour of the camera's own picture under the mouse. */
function colourAt(view, box, e) {
  const v = view.video, r = box.getBoundingClientRect(), w = v.videoWidth, hh = v.videoHeight
  if (!w) return ''
  const fit = Math.max(r.width / w, r.height / hh), zoom = view.look.zoom ?? 1, x = w / 2 + (e.clientX - r.left - r.width / 2) / fit / zoom * (view.look.mirror ? -1 : 1), y = hh / 2 + (e.clientY - r.top - r.height / 2) / fit / zoom
  const c = h('canvas', { width: 1, height: 1 }), g = c.getContext('2d')
  g.drawImage(v, clamp(x - 6, 0, w - 12), clamp(y - 6, 0, hh - 12), 12, 12, 0, 0, 1, 1) // the mean of a small patch
  return hex([...g.getImageData(0, 0, 1, 1).data.slice(0, 3)])
}

function pairBox() {
  const p = S.cams.pair, sw = toggle(p.on, v => pair({ on: v }), 'ให้มือถือเป็นกล้อง')
  sw.disabled = busy === 'pair'
  return h('section.pairbox.card', h('div.row', icon('phone'), h('div.grow', h('b', 'ใช้มือถือเป็นกล้อง'), h('small.muted', 'สแกน QR แล้วภาพขึ้นจอ ต่อได้พร้อมกัน 4 เครื่อง')), sw),
    busy === 'pair' ? h('div.spinner') : p.on && p.url ? [h('div.qrrow', qr(p.url, 'สแกนเพื่อใช้มือถือเป็นกล้อง'), h('ol.steps', h('li', h('span', 'ให้มือถือต่อ Wi‑Fi เดียวกับเครื่องนี้ แล้วสแกน')), !p.site && h('li', h('span', 'มือถือจะเตือนว่าการเชื่อมต่อไม่เป็นส่วนตัว เพราะหน้านี้มาจากเครื่องของคุณเอง ไม่ได้มาจากอินเทอร์เน็ต', h('br'), h('b', 'Android'), ' กด “ขั้นสูง” แล้ว “ไปยัง…”', h('br'), h('b', 'iPhone'), ' กด “แสดงรายละเอียด” แล้ว “เข้าชมเว็บไซต์นี้”')), h('li', h('span', 'กด “เปิดกล้อง” แล้วกดอนุญาต')))),
      p.lost && h('p.warn', 'ตอนนี้ติดต่อเว็บไม่ได้ กล้องที่ขึ้นจออยู่ใช้ต่อได้ ส่วนมือถือเครื่องใหม่ให้ใช้ QR แบบไม่ต้องมีเน็ต'),
      h('div.optgrid', opt('ขึ้นจอทันทีที่ต่อได้', 'ปิดไว้ = คุณกดขึ้นจอเอง', toggle(S.cams.atOnce, v => action('cam.set', { atOnce: v }), 'ขึ้นจอทันทีที่ต่อได้'))),
      h('div.wraprow', button('เปลี่ยน QR ใหม่', 'repeat', () => pair({ on: true, renew: true }), 'small'), p.site ? button('ใช้ QR แบบไม่ต้องมีเน็ต', 'phone', () => pair({ on: true, home: true }), 'small') : p.offered && button('ใช้ QR ผ่านเว็บ (ไม่มีคำเตือน)', 'phone', () => pair({ on: true, home: false }), 'small'), h('span.muted.url', p.url.replace(/\?.*/, ''))),
      h('p.muted', p.site ? 'หน้ากล้องเปิดผ่านเว็บ แต่ภาพส่งตรงจากมือถือมาที่จอในบ้าน ไม่ผ่านเว็บ' : 'ถ้ามือถือเปิดหน้าไม่ขึ้น ให้กด “อนุญาต” ในหน้าต่าง Windows Firewall แล้วสแกนใหม่')] : p.problem && h('p.warn', p.problem))
}

function camsPage() {
  const all = S.cams.list, c = all.find(x => x.id === chosen)
  return [
    all.length ? h('div.camlist', all.map(x => [camCard(x), x === c && editor(x)])) : h('div.empty', icon('camera'), h('p', 'ต่อกล้องแล้วภาพนักร้องจะขึ้นจอพร้อมเนื้อเพลง'), h('p.muted', 'ใช้ได้ทั้งมือถือและกล้อง USB')),
    all.some(x => x.on) && S.state.phase === 'idle' && h('p.muted', 'บนหน้าต่างนี้ กล้องจะขึ้นตอนเริ่มเพลง'),
    pairBox(),
    h('section.pairbox.card', h('div.row', icon('camera'), h('div.grow', h('b', 'กล้อง USB หรือเว็บแคม'), h('small.muted', 'รวมถึงกล้องในโน้ตบุ๊ก และกล่องแปลงสัญญาณ HDMI')), busy === 'usb' ? h('div.spinner.small') : button('หากล้อง', 'search', findUsb, 'main')),
      found?.list.map(d => h('div.row', h('span.grow.clip', d.label || 'กล้อง USB'), button('เพิ่ม', 'plus', async () => { try { await add(d) } catch (e) { toast(e.message, 'error') } draw(true) }, 'small'))), found?.text && h('p.muted', found.text), found?.privacy && button('เปิดสิทธิ์กล้องใน Windows', 'gear', () => tell('cam.privacy'))),
  ]
}

/** What may change without a new page. */
function refresh() {
  if (tab === 'air') { air.refresh(body); return }
  if (tab === 'screens') { stagePicture?.lay(); return }
  for (const [k, s] of shots) {
    const c = S.cams.list.find(x => k.endsWith(x.id))
    if (c) s.update(c)
  }
}
let awake = 0
setInterval(() => {
  if (!open() || tab !== 'cams') { awake = 0; return }
  // while somebody looks at the code, the program listens closely for a phone that scans it
  if (S.cams.pair.site && Date.now() - awake > 60_000) { awake = Date.now(); tell('cam.awake') }
  for (const e of body.querySelectorAll('[data-state]')) {
    const c = S.cams.list.find(x => x.id === e.dataset.state)
    if (c) [e.className, e.textContent] = stateOf(c)
  }
  const v = shots.get('edit' + chosen)
  if (v?.sink) v.sink.textContent = !v.stats ? '' : v.stats.fps < 9 && v.look.bg !== 'green' ? `เครื่องนี้ตัดฉากหลังได้ ${Math.round(v.stats.fps)} ภาพต่อวินาที ภาพจะกระตุก ใช้ฉากเขียวหรือภาพปกติจะลื่นกว่า` : ''
}, 1000)

on('screens', () => { if (tab === 'screens') draw() })
on('air', () => { if (tab === 'air') draw() })
on('cams', () => draw())
on('state', () => { if (tab === 'cams') draw() })
export const show = v => { tab = v; open() ? draw() : sheet.open('live') }
sheet.define('live', 'กล้อง จอ และถ่ายทอดสด', 'right', () => ({ body: [tabs, body], shown: () => { ask('screens').then(list => { S.screens = list; draw() }).catch(() => {}); draw(true) }, hidden: rest }), { width: '46rem', wide: true })
