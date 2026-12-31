// The sound room: SoundFonts, sound map, mixer, tone and tuning, microphone and echo.
import { S, h, fill, icon, button, iconButton, slider, dial, toggle, choose, on, ask, tell, toast, confirm, dialog, clamp } from './core.js'
import { tellSoon } from './host.js'
import { status, delay } from './mic.js'
import * as sheet from './sheet.js'
import * as large from './large.js'

const percent = v => Math.round(v * 100) + '%', plus = v => (v > 0 ? '+' : '') + v
const db = g => g <= 0.001 ? 'ปิด' : plus(Math.round(20 * Math.log10(g))) + ' dB'
let tab = 'mic', info = null, meters = null
const body = h('div.pane'), tabs = h('div.tabs', { role: 'tablist' }, [['mic', 'ไมค์และเอคโค่', 'mic'], ['mixer', 'มิกเซอร์', 'sliders'], ['tone', 'โทนและจูนเสียง', 'sound'], ['fonts', 'SoundFont', 'note'], ['map', 'แมพเสียง', 'keys']].map(([v, text, ic]) => h('button', { type: 'button', role: 'tab', 'data-v': v, onclick: () => go(v) }, icon(ic), h('span', text))))

function go(v) {
  tab = v
  for (const t of tabs.children) { t.classList.toggle('on', t.dataset.v === v); t.setAttribute('aria-selected', String(t.dataset.v === v)) }
  tell('meters', { on: v === 'mixer' })
  meters = null
  fill(body, h('div.spinner'))
  pages[v]().then(e => { if (tab === v) fill(body, e) }).catch(e => { if (tab === v) fill(body, h('div.empty', icon('info'), h('p', e.message))) })
}
export const show = v => { tab = v; sheet.name() === 'sound' ? go(v) : sheet.open('sound') }
const load = async () => info = await ask('sound')

// ---------------------------------------------------------------- microphone

let mic = null, micParts = []
async function micPage() {
  mic = await ask('mic.get')
  const v = mic.value
  const send = () => { tellSoon('mic', 'mic.set', { value: v }); mark('custom') }
  const d = (label, name, min, max, step, show) => { const e = dial({ label, min, max, step, value: v[name], show, oninput: x => { v[name] = x; send() } }); e.name = name; return e }
  micParts = [
    d('ความดังเอคโค่', 'echoLevel', 0, 1, 0.01, percent), d('ระยะสะท้อน', 'echoTimeMs', 60, 700, 5, x => `${Math.round(x)} ms`), d('จำนวนสะท้อน', 'echoFeedback', 0, 0.8, 0.01, x => x < 0.03 ? '1' : `~${Math.min(20, Math.max(1, Math.round(Math.log(0.1) / Math.log(x))))}`), d('ความใสของเอคโค่', 'echoTone', 0, 1, 0.01, percent), d('สลับซ้ายขวา', 'echoBounce', 0, 1, 0.01, percent),
    d('ความก้อง', 'reverbLevel', 0, 1, 0.01, percent), d('ความยาวเสียงก้อง', 'reverbSeconds', 0.3, 6, 0.1, x => `${x.toFixed(1)} วิ`), d('ขนาดห้อง', 'reverbSize', 0.3, 1.5, 0.01, x => x < 0.55 ? 'เล็ก' : x < 0.95 ? 'กลาง' : 'ใหญ่'), d('เสียงคู่', 'double', 0, 1, 0.01, percent),
    d('ทุ้ม', 'lowDb', -12, 12, 0.5, x => plus(x) + ' dB'), d('กลาง', 'midDb', -12, 12, 0.5, x => plus(x) + ' dB'), d('แหลม', 'highDb', -12, 12, 0.5, x => plus(x) + ' dB'), d('ให้เสียงนิ่ง (คอมเพรส)', 'compress', 0, 1, 0.01, percent), d('ตัดเสียงรบกวนต่ำกว่า', 'gateDb', -80, -20, 1, x => x <= -79 ? 'ไม่ตัด' : `${x} dB`),
  ]
  const by = names => micParts.filter(p => names.includes(p.name))
  const presets = h('div.wraprow.presets', S.presets.map(p => h('button.btn', { type: 'button', 'data-v': p.id, onclick: async () => { try { mic = await ask('mic.preset', { id: p.id }); Object.assign(v, mic.value); for (const e of micParts) e.set(v[e.name]); mark(p.id) } catch (e) { toast(e.message, 'error') } } }, p.name)))
  const mark = id => { for (const b of presets.children) b.classList.toggle('on', b.dataset.v === id) }
  mark(mic.preset)
  const howl = toggle(v.antiHowl, x => { v.antiHowl = x; send() }, 'กันไมค์หอน')
  const monitor = toggle(mic.monitor, x => tell('mic.set', { monitor: x }), 'ได้ยินเสียงร้องออกลำโพง')
  const floor = h('span.num', `${Math.round(mic.floor)} dB`)
  const test = button('ตั้งให้อัตโนมัติ', 'bolt', async e => {
    const b = e.currentTarget
    b.disabled = true
    b.querySelector('span').textContent = 'เงียบก่อนนะ กำลังฟัง…'
    try { const m = await ask('mic.calibrate'); floor.textContent = `${Math.round(m.floor)} dB`; v.gateDb = m.value.gateDb; by(['gateDb'])[0].set(v.gateDb); toast('ตั้งระดับเสียงรบกวนให้แล้ว') } catch (x) { toast(x.message, 'error') }
    b.disabled = false
    b.querySelector('span').textContent = 'ตั้งให้อัตโนมัติ'
  })
  return [status(), delay(), h('h3', 'เสียงสำเร็จรูป'), presets,
    h('div.grid2', h('div', h('h3', 'เอคโค่'), by(['echoLevel', 'echoTimeMs', 'echoFeedback', 'echoTone', 'echoBounce'])), h('div', h('h3', 'ความก้อง'), by(['reverbLevel', 'reverbSeconds', 'reverbSize', 'double'])),
      h('div', h('h3', 'เนื้อเสียง'), by(['lowDb', 'midDb', 'highDb', 'compress'])), h('div', h('h3', 'ไมค์'), dial({ label: 'ความดังไมค์', min: 0, max: 1.6, step: 0.01, value: v.volume, show: percent, oninput: x => { v.volume = x; tellSoon('micv', 'volume', { mic: x }) } }), by(['gateDb']),
        h('label.opt', h('span.grow', 'กันไมค์หอน', h('small.muted', 'เลื่อนเสียงเล็กน้อยไม่ให้ลำโพงวนเข้าไมค์')), howl), h('label.opt', h('span.grow', 'ได้ยินเสียงร้องออกลำโพง', h('small.muted', 'ปิดเมื่อใช้มิกเซอร์ภายนอก เสียงไมค์ยังเข้าไฟล์อัดและไลฟ์')), monitor),
        h('div.opt', h('span.grow', 'ระดับเสียงรบกวนในห้อง ', floor, h('small.muted', 'เสียงที่เบากว่านี้ไม่นับเป็นเสียงร้อง')), test)))]
}

// ---------------------------------------------------------------- mixer

async function mixerPage() {
  const m = await ask('mixer'), used = m.filter(c => c.notes > 0 || c.ch === 9)
  if (!S.song) return h('div.empty', icon('sliders'), h('p', 'เล่นเพลงก่อน แล้วปรับเสียงเครื่องดนตรีแต่ละชิ้นของเพลงนั้นได้ที่นี่'))
  meters = new Map()
  const strip = c => {
    const set = a => tellSoon('mix' + c.ch + Object.keys(a)[0], 'mixer.set', { ch: c.ch, ...a })
    const bar = h('i')
    meters.set(c.ch, bar)
    const name = c.ch === 9 ? 'กลองชุด' : c.guide ? 'ทำนองนำ' : S.programs[c.locked >= 0 ? c.locked : c.program] ?? ''
    const mute = h('button.btn.small', { type: 'button', class: c.mute ? 'on' : '', title: 'ปิดเสียงชิ้นนี้', onclick: () => { c.mute = !c.mute; mute.classList.toggle('on', c.mute); tell('mixer.set', { ch: c.ch, mute: c.mute }) } }, 'ปิด')
    const solo = h('button.btn.small', { type: 'button', class: c.solo ? 'on' : '', title: 'ฟังชิ้นนี้ชิ้นเดียว', onclick: () => { c.solo = !c.solo; solo.classList.toggle('on', c.solo); tell('mixer.set', { ch: c.ch, solo: c.solo }) } }, 'เดี่ยว')
    return h('div.strip.card', h('div.names', h('div.clip', h('b.num', c.ch + 1), ' ', name), c.ch !== 9 && choose([[-1, 'ตามเพลง'], ...S.programs.map((p, i) => [i, `${i + 1} ${p}`])], c.locked, x => tell('mixer.set', { ch: c.ch, program: +x }), 'เปลี่ยนเครื่องดนตรี')),
      h('div.gauge.live', bar), slider({ max: 2, value: c.volume, label: 'ความดัง', oninput: x => set({ volume: x }) }), slider({ min: -1, max: 1, value: c.pan, mid: true, label: 'ซ้าย/ขวา', oninput: x => set({ pan: x }), style: { width: '5rem' } }), slider({ max: 2, value: c.reverb, label: 'ก้อง', oninput: x => set({ reverb: x }), style: { width: '5rem' } }), mute, solo)
  }
  return [h('div.row', h('p.muted.grow', 'ปรับเฉพาะเพลงที่กำลังเล่น'), button('คืนค่าเดิม', 'repeat', () => { tell('mixer.reset').then(() => go('mixer')) }, 'small')), h('div.strip.head.muted', h('span', 'เครื่องดนตรี'), h('span', 'ระดับ'), h('span', 'ความดัง'), h('span', 'ซ้าย–ขวา'), h('span', 'ก้อง')), used.map(strip)]
}
on('meters', m => { if (meters) for (const [ch, e] of meters) e.style.transform = `scaleX(${clamp(m.l[ch] / 1000 * 1.6, 0, 1)})` })

// ---------------------------------------------------------------- tone and tuning

const bands = ['31', '62', '125', '250', '500', '1k', '2k', '4k', '8k', '16k']
const curves = { 'ตรงตามเพลง': [0, 0, 0, 0, 0, 0, 0, 0, 0, 0], 'เบสแน่น': [5, 5, 4, 2, 0, 0, 0, 1, 1, 0], 'ใสพุ่ง': [0, 0, 0, -1, -1, 0, 2, 3, 4, 4], 'งานวัด': [6, 6, 3, -1, -2, 0, 3, 4, 3, 2], 'เสียงร้องเด่น': [-1, -1, 0, 0, -1, -2, -3, -1, 0, 1], 'กลางคืนเบา ๆ': [-6, -5, -3, 0, 1, 1, 0, -1, -2, -3] }
async function tonePage() {
  await load()
  const eq = [...info.eq], send = () => tellSoon('tone', 'sound.tone', { eq })
  const cols = eq.map((v, i) => { const out = h('output.num', plus(v)), s = slider({ min: -12, max: 12, step: 0.5, value: v, mid: true, label: `${bands[i]} Hz`, oninput: x => { eq[i] = x; out.textContent = plus(x); send() } }); return { s, out, e: h('div.eqcol', out, h('div.vert', s), h('span.muted', bands[i])) } })
  const apply = c => { c.forEach((v, i) => { eq[i] = v; cols[i].s.set(v); cols[i].out.textContent = plus(v) }); send() }
  return [h('h3', 'อีควอไลเซอร์ 10 ย่าน'), h('div.wraprow', Object.entries(curves).map(([n, c]) => button(n, null, () => apply(c), 'small'))), h('div.eq.card', cols.map(c => c.e)),
    h('h3', 'จูนเสียง'), dial({ label: 'เทียบเสียงกับเครื่องดนตรีจริง', min: -100, max: 100, step: 1, value: info.tune, mid: true, show: v => `${plus(Math.round(v))} เซนต์ · A = ${(440 * 2 ** (v / 1200)).toFixed(1)} Hz`, oninput: v => tellSoon('tune', 'sound.tone', { tune: v }) }),
    h('div.wraprow', button('440 Hz มาตรฐาน', null, async () => { await tell('sound.tone', { tune: 0 }); go('tone') }, 'small'), button('442 Hz', null, async () => { await tell('sound.tone', { tune: 7.85 }); go('tone') }, 'small'), button('432 Hz', null, async () => { await tell('sound.tone', { tune: -31.77 }); go('tone') }, 'small')),
    h('h3', 'บรรยากาศของดนตรี'), dial({ label: 'ก้อง (รีเวิร์บ)', max: 2, value: info.reverb, show: percent, oninput: v => tellSoon('rev', 'sound.tone', { reverb: v }) }), dial({ label: 'หนา (คอรัส)', max: 2, value: info.chorus, show: percent, oninput: v => tellSoon('cho', 'sound.tone', { chorus: v }) }),
    h('h3', 'ทำนองนำ (ไกด์ร้อง)'), dial({ label: 'ความดังเสียงไกด์', max: 1.5, value: S.state.guide, show: percent, oninput: v => tellSoon('guide', 'volume', { guide: v }) })]
}

// ---------------------------------------------------------------- SoundFonts

async function fontPage() {
  await load()
  const send = async list => { try { info = await ask('sound.fonts', { fonts: list.map(f => ({ path: f.path, on: f.on })) }) } catch (e) { toast(e.message, 'error') } if (tab === 'fonts') go('fonts') }
  const move = (i, d) => { const l = [...info.fonts], [f] = l.splice(i, 1); l.splice(clamp(i + d, 0, l.length), 0, f); send(l) }
  const first = info.fonts.findIndex(f => f.on)
  return [h('p.muted', 'เสียงมาจากไฟล์ที่เปิดอยู่ลำดับบนสุดก่อน เสียงที่ไฟล์นั้นไม่มีจะใช้ของไฟล์ถัดไป'),
    info.fonts.map((f, i) => h('div.font.card', { class: i === first ? 'pick' : '' }, toggle(f.on, v => send(info.fonts.map(x => x === f ? { ...x, on: v } : x)), 'ใช้ไฟล์นี้'), h('div.names', h('div.t.clip', f.name), h('div.a.clip', f.problem || `${f.mb} MB · ${f.presets} เสียง${f.drums ? ' · มีชุดกลอง' : ''}${i === first ? ' · ตัวหลัก' : ''}`)), iconButton('up', 'เลื่อนขึ้น', () => move(i, -1), 'ghost small'), iconButton('down', 'เลื่อนลง', () => move(i, 1), 'ghost small'), iconButton('trash', 'เอาออกจากรายการ (ไฟล์ยังอยู่)', async () => { if (await confirm('เอาออกจากรายการไหม', `“${f.name}” จะไม่ถูกใช้ แต่ไฟล์ในเครื่องยังอยู่`, 'เอาออก')) { try { info = await ask('sound.removeFont', { path: f.path }) } catch (e) { toast(e.message, 'error') } go('fonts') } }, 'ghost small'))),
    large.card(),
    button('เพิ่ม SoundFont (.sf2)', 'plus', async () => { try { if (await ask('sound.addFont')) toast('เพิ่ม SoundFont แล้ว') } catch (e) { toast(e.message, 'error') } go('fonts') }, 'main'), button('ค้นหา SoundFont ในเครื่องนี้', 'search', findFonts), nearby,
    h('h3', 'ชุดเสียงที่บันทึกไว้'), h('p.muted', 'เก็บ SoundFont แมพเสียง โทน และจูนทั้งหมดไว้ในชื่อเดียว'),
    h('div.wraprow', info.profiles.map(n => h('span.saved', button(n, 'check', async () => { try { info = await ask('sound.profile.load', { name: n }); toast(`ใช้ชุดเสียง “${n}” แล้ว`) } catch (e) { toast(e.message, 'error') } go('fonts') }), iconButton('close', 'ลบชุดนี้', async () => { if (await confirm('ลบชุดเสียงนี้ไหม', n, 'ลบ', true)) { await tell('sound.profile.delete', { name: n }); go('fonts') } }, 'ghost small'))), button('บันทึกชุดปัจจุบัน', 'save', saveProfile)),
    h('div.row.end', button('คืนค่าเสียงทั้งหมด', 'repeat', async () => { if (await confirm('คืนค่าเสียงทั้งหมดไหม', 'แมพเสียง โทน และจูนจะกลับเป็นค่าเริ่มต้น ลำดับ SoundFont และชุดที่บันทึกไว้ยังอยู่', 'คืนค่า', true)) { await tell('sound.reset'); go('fonts') } }, 'small danger'))]
}
// ---------------------------------------------------------------- fonts somewhere on this PC
const nearby = h('div.near')
let finding = false
async function findFonts() {
  if (finding) return
  finding = true
  fill(nearby, h('div.spinner'), h('p.muted', 'กำลังหาทุกไดรฟ์ ใช้เวลาไม่เกินครึ่งนาที'))
  try {
    const found = await ask('sound.findFonts')
    fill(nearby, found.length ? found.map(f => {
      const row = h('div.font.card', h('div.names', h('div.t.clip', f.name), h('div.a.clip', `${f.mb} MB · ${f.path}`)), button('ใช้ไฟล์นี้', 'plus', async () => { try { info = await ask('sound.useFont', { path: f.path }); row.remove(); toast(`ใช้ “${f.name}” เป็นเสียงหลักแล้ว`) } catch (e) { toast(e.message, 'error') } if (tab === 'fonts') go('fonts') }, 'small'))
      return row
    }) : h('p.muted', 'ไม่พบ SoundFont ไฟล์อื่นในเครื่องนี้'))
  } catch (e) { fill(nearby, h('p', e.message)) }
  finding = false
}
function saveProfile() {
  const name = h('input', { type: 'text', maxlength: '40', placeholder: 'เช่น ลูกทุ่งงานวัด', 'aria-label': 'ชื่อชุดเสียง', autofocus: true })
  const save = async () => { try { await ask('sound.profile.save', { name: name.value }); d.close(); toast('บันทึกชุดเสียงแล้ว'); go('fonts') } catch (e) { toast(e.message, 'error') } }
  name.addEventListener('keydown', e => { if (e.key === 'Enter') save() })
  const d = dialog('บันทึกชุดเสียง', [name, h('div.row.end', button('บันทึก', 'save', save, 'main'))])
}

// ---------------------------------------------------------------- sound map

let kind = 'instrument', onlyUsed = true
async function mapPage() {
  await load()
  const drum = kind === 'drum', map = drum ? info.drums : info.instruments, used = drum ? info.usedDrums : info.used
  const numbers = onlyUsed && used.length ? used : drum ? Object.keys(S.drums).map(Number) : S.programs.map((_, i) => i)
  const family = drum ? S.families.drum : S.families.melodic, gains = drum ? info.drumGain : info.melodicGain
  const row = n => {
    const m = map[n], font = m?.font ? info.fonts.find(f => f.path === m.font) : null
    const what = m ? [m.mute ? 'ปิดเสียง' : font ? `${font.name} ${m.bank}:${m.program + 1}` : '', m.gain !== 1 ? db(m.gain) : '', m.transpose ? `${plus(m.transpose)} ครึ่งเสียง` : '', m.cents ? `${plus(Math.round(m.cents))} เซนต์` : '', drum && m.key >= 0 && m.key !== n ? `→ ${S.drums[m.key] ?? m.key}` : ''].filter(Boolean).join(' · ') : 'ตาม SoundFont หลัก'
    return h('div.mapline.card.can', { class: m ? 'pick' : '', ondblclick: () => editMap(n, m) }, h('span.num.code', drum ? n : n + 1), h('div.names', h('div.t.clip', drum ? S.drums[n] ?? `เสียงที่ ${n}` : S.programs[n]), h('div.a.clip', what || 'ปรับแล้ว')), iconButton('play', 'ฟังเสียง', () => tell('sound.preview', { kind, number: n }), 'small'), button('ปรับ', 'sliders', () => editMap(n, m), 'small'))
  }
  return [h('div.row.wrap', h('div.seg', h('button', { type: 'button', class: drum ? '' : 'on', onclick: () => { kind = 'instrument'; go('map') } }, 'เครื่องดนตรี'), h('button', { type: 'button', class: drum ? 'on' : '', onclick: () => { kind = 'drum'; go('map') } }, 'กลองทีละชิ้น')), S.song && h('label.row', toggle(onlyUsed, v => { onlyUsed = v; go('map') }, 'เฉพาะที่เพลงนี้ใช้'), 'เฉพาะที่เพลงนี้ใช้')),
    h('details.card', h('summary', 'ความดังตามกลุ่มเครื่องดนตรี'), h('div.grid2.tight', family.map((n, i) => dial({ label: n, max: 2, value: gains[i], show: db, oninput: v => tellSoon('fam' + kind + i, 'sound.family', { kind, index: i, gain: v }) })))),
    h('div.maplist', numbers.map(row))]
}

async function editMap(n, old) {
  const drum = kind === 'drum', m = { font: '', bank: 0, program: n, key: -1, transpose: 0, gain: 1, pan: 0, cents: 0, reverb: 1, chorus: 1, mute: false, ...old }
  if (drum && !old) m.program = 0
  const presets = h('div'), kinds = [['', 'ใช้เสียงจาก SoundFont หลัก'], ...info.fonts.map(f => [f.path, f.name])]
  const hear = () => tell('sound.preview', { kind, number: n, entry: m })
  const list = async () => {
    if (!m.font) { fill(presets); return }
    fill(presets, h('div.spinner'))
    let all = await ask('sound.presets', { path: m.font }).catch(e => { toast(e.message, 'error'); return [] })
    all = all.filter(p => (p.bank === 128) === drum)
    if (!all.length) { fill(presets, h('p.muted', drum ? 'ไฟล์นี้ไม่มีชุดกลอง' : 'ไฟล์นี้มีแต่ชุดกลอง')); return }
    if (!all.some(p => p.bank === m.bank && p.program === m.program)) { const p = all.find(p => p.program === m.program) ?? all[0]; m.bank = p.bank; m.program = p.program }
    fill(presets, choose(all.map(p => [`${p.bank}:${p.program}`, `${p.bank}:${p.program + 1}  ${p.name}`]), `${m.bank}:${m.program}`, v => { [m.bank, m.program] = v.split(':').map(Number); hear() }, 'เสียงในไฟล์'))
  }
  const say = (label, name, min, max, step, show) => dial({ label, min, max, step, value: m[name], mid: min < 0, show, oninput: v => { m[name] = v } })
  const body = [h('label.field', h('span', 'เอาเสียงจาก'), choose(kinds, m.font, v => { m.font = v; list().then(hear) }, 'SoundFont')), presets,
    drum && h('label.field', h('span', 'เล่นเป็นเสียงกลอง'), choose([[-1, 'ชิ้นเดิม'], ...Object.entries(S.drums).map(([k, v]) => [k, `${k} ${v}`])], m.key, v => { m.key = +v; hear() }, 'ชิ้นกลอง')),
    say('ความดัง', 'gain', 0, 2, 0.01, db), say('ซ้าย–ขวา', 'pan', -1, 1, 0.05, v => v === 0 ? 'กลาง' : v < 0 ? `ซ้าย ${Math.round(-v * 100)}` : `ขวา ${Math.round(v * 100)}`), !drum && say('เลื่อนระดับเสียง', 'transpose', -24, 24, 1, v => `${plus(v)} ครึ่งเสียง`), say('จูนละเอียด', 'cents', -100, 100, 1, v => `${plus(Math.round(v))} เซนต์`), say('ก้อง', 'reverb', 0, 2, 0.05, percent), say('หนา', 'chorus', 0, 2, 0.05, percent),
    h('label.opt', h('span.grow', 'ปิดเสียงนี้'), toggle(m.mute, v => { m.mute = v }, 'ปิดเสียงนี้')),
    h('div.row.end', button('ใช้ค่าเดิม', 'repeat', async () => { await tell('sound.map', { kind, number: n, entry: null }); d.close(); go('map') }, 'danger'), h('span.grow'), button('ฟังเสียง', 'play', hear), button('บันทึก', 'check', async () => { await tell('sound.map', { kind, number: n, entry: m }); d.close(); go('map') }, 'main'))]
  const d = dialog(drum ? `กลอง ${n} · ${S.drums[n] ?? ''}` : `${n + 1} · ${S.programs[n]}`, body)
  list()
}

const pages = { mic: micPage, mixer: mixerPage, tone: tonePage, fonts: fontPage, map: mapPage }
let largeState = ''
on('large', m => { const s = m.large.state; if (s !== largeState && s === 'listed' && sheet.name() === 'sound' && tab === 'fonts') go('fonts'); largeState = s })
on('song', () => { if (sheet.name() === 'sound' && (tab === 'mixer' || tab === 'map')) go(tab) })
sheet.define('sound', 'ห้องเสียง', 'right', () => ({ body: [tabs, body], shown: () => go(tab), hidden: () => { tell('meters', { on: false }); meters = null } }), { width: '52rem', wide: true })
