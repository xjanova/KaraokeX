// Look, singing, devices, library, phones.
import { S, h, fill, icon, button, dial, toggle, choose, segments, on, ask, tell, toast, count, ui, setUi, emit } from './core.js'
import * as sheet from './sheet.js'
import * as stage from './stage.js'
import { phonePanel } from './gifts.js'
import * as library from './library.js'
import * as about from './about.js'
import * as live from './live.js'
import { status } from './mic.js'
import { targets, styles, preview } from './visual.js'

const body = h('div.pane')
let tab = 'look', scan = null
const tabs = h('div.tabs', { role: 'tablist' }, [['look', 'หน้าตา', 'palette'], ['chords', 'คอร์ด', 'chord'], ['sing', 'การร้อง', 'mic'], ['device', 'ลำโพงและไมค์', 'phones'], ['library', 'คลังเพลง', 'folder'], ['phone', 'มือถือ', 'phone'], ['keys', 'ปุ่มลัด', 'keys'], ['about', 'เกี่ยวกับ', 'info']].map(([v, text, ic]) => h('button', { type: 'button', role: 'tab', 'data-v': v, onclick: () => go(v) }, icon(ic), h('span', text))))
function go(v) {
  tab = v
  for (const t of tabs.children) { t.classList.toggle('on', t.dataset.v === v); t.setAttribute('aria-selected', String(t.dataset.v === v)) }
  const e = pages[v]()
  if (e instanceof Promise) { fill(body, h('div.spinner')); e.then(x => { if (tab === v) fill(body, x) }, x => { if (tab === v) fill(body, h('p', x.message)) }) } else fill(body, e)
}
const opt = (text, small, control) => h('label.opt', h('span.grow', text, small && h('small.muted', small)), control)
const look = (name, text, small) => opt(text, small, toggle(ui(name), v => setUi({ [name]: v }), text))
const option = (name, text, small) => opt(text, small, toggle(S.options[name], async v => { try { S.options = await ask('options', { [name]: v }) } catch (e) { toast(e.message, 'error'); go(tab) } }, text))

function visuals() {
  const grid = h('div.themes.visuals')
  const mark = () => {
    for (const b of grid.children) {
      const chosen = ui('visual') !== 'off' && b.dataset.style === ui('visualStyle')
      b.classList.toggle('pick', chosen)
      b.setAttribute('aria-pressed', String(chosen))
    }
  }
  const target = segments(targets, ui('visual'), v => { setUi({ visual: v }); mark() })
  for (const [v, name] of styles) {
    const canvas = h('canvas.preview', { width: 240, height: 134, 'aria-hidden': 'true' })
    preview(canvas, v)
    grid.append(h('button.themecard.card.can', { type: 'button', 'data-style': v, onclick: () => {
      if (ui('visual') === 'off') target.set('screen')
      setUi({ visualStyle: v, visual: target.value })
      mark()
    } }, canvas, h('b', name)))
  }
  mark()
  return [h('h3', 'กราฟิกตามเพลง'), target, grid, h('small.muted', 'ขยับตามโน้ตและจังหวะขณะร้อง • เลือก LED เพื่อเปิดวง 3 มิติในธีมนี้')]
}

const pages = {
  look: () => [
    h('div.themes', [['neon', 'นีออน', 'คอนเสิร์ตกลางคืน'], ['fair', 'งานวัด', 'เวทีลูกทุ่ง'], ['sea', 'ทะเล', 'สว่าง อ่านง่าย'], ['band', 'วงดนตรีสด', 'นักดนตรี 3 มิติเล่นตามโน้ต']].map(([v, n, s]) => h('button.themecard.card.can', { type: 'button', class: v + (ui('theme') === v ? ' pick' : ''), onclick: () => { setUi({ theme: v }); go('look') } }, h('i.preview'), h('b', n), h('small.muted', s)))),
    h('p.muted', 'ใช้กับทุกจอที่ไม่ได้ตั้งไว้เอง ', button('ตั้งแยกแต่ละจอ', 'screen', () => live.show('screens'), 'small')),
    ui('theme') !== 'band' && look('bandOver', 'ให้วงดนตรีขึ้นเวทีในธีมนี้ด้วย', 'ตัวละครเล่นตามโน้ตของเพลง'),
    visuals(),
    h('h3', 'เนื้อเพลง'), h('label.field', h('span', 'ขนาด'), segments([[0.8, 'เล็ก'], [1, 'ปกติ'], [1.2, 'ใหญ่'], [1.4, 'ใหญ่มาก']], ui('lyricSize'), v => setUi({ lyricSize: v }))),
    h('label.field', h('span', 'แบบอักษร'), choose([['Mitr', 'มิตร (หนา อ่านง่าย)'], ['Kanit', 'คณิต'], ['Prompt', 'พร้อมท์'], ['Sarabun', 'สารบรรณ'], ['Mali', 'มะลิ (ลายมือ)'], ['Itim', 'ไอติม'], ['Chonburi', 'ชลบุรี (มีหัวแบบป้าย)'], ['Charm', 'ชาร์ม (ลายไทย)']], ui('lyricFont'), v => setUi({ lyricFont: v }), 'แบบอักษรเนื้อเพลง')),
    look('lyricBold', 'ตัวหนา'), look('lyricCenter', 'จัดเนื้อเพลงไว้ตรงกลาง', 'ปิดไว้ = บรรทัดบนชิดซ้าย บรรทัดล่างชิดขวา'),
    h('h3', 'บนเวที'), look('lane', 'แสดงแถบทำนองและเส้นเสียงร้อง'), look('hits', 'แสดงคำชมและคอมโบ'), look('lights', 'ไฟเวทีขยับตามจังหวะ'), look('camera', 'กล้องเคลื่อนไหว (วงดนตรี)'),
    h('label.field', h('span', 'คุณภาพภาพ 3 มิติ'), segments([['low', 'ประหยัด'], ['auto', 'อัตโนมัติ'], ['high', 'สูง']], ui('quality'), v => setUi({ quality: v }))),
    h('h3', 'พื้นหลังและขนาด'), h('div.wraprow', button('เลือกรูปพื้นหลังเอง', 'folder', async () => { try { const r = await ask('background.pick'); if (r) setUi({ background: r.name }); go('look') } catch (e) { toast(e.message, 'error') } }), ui('background') && button('ใช้พื้นหลังของธีม', 'repeat', () => { setUi({ background: '' }); go('look') })),
    dial({ label: 'หรี่พื้นหลัง', max: 0.8, step: 0.02, value: ui('dim'), show: v => Math.round(v * 100) + '%', oninput: v => setUi({ dim: v }) }), dial({ label: 'ขนาดเมนู', min: 0.8, max: 1.4, step: 0.05, value: ui('scale'), show: v => Math.round(v * 100) + '%', oninput: v => setUi({ scale: v }) }),
  ],
  chords: () => {
    const strip = stage.strip, guitars = strip.sources ?? [], now = strip.capo || 0
    return [look('chords', 'แสดงคอร์ดเพลง', 'ชื่อคอร์ดเหนือคำร้อง และรูปนิ้วที่ต้องจับ (ปุ่ม C)'), look('tab', 'แสดงแท็บกีตาร์', 'เลขช่องบนสาย 6 เส้น วิ่งตามเพลง (ปุ่ม T)'), look('simpleChords', 'คอร์ดแบบง่าย', 'ตัดคอร์ด 7, sus และเบสสแลชออก เหมาะกับมือใหม่'),
      h('label.field', h('span', 'คาโป้'), choose([['0', 'ไม่ใช้'], ['auto', 'อัตโนมัติ (จับง่ายที่สุด)'], ...Array.from({ length: 9 }, (_, i) => [String(i + 1), `ช่องที่ ${i + 1}`])], String(ui('capo')), v => { setUi({ capo: v }); go('chords') }, 'คาโป้')),
      ui('capo') === 'auto' && S.song && h('p.muted', now ? `เพลงนี้ใช้คาโป้ช่องที่ ${now}` : 'เพลงนี้ไม่ต้องใช้คาโป้'),
      h('label.field', h('span', 'แท็บมาจาก'), choose([['', guitars.length ? 'กีตาร์ตัวหลักในเพลง' : 'กีตาร์ในเพลง (ไม่มีจะเกาตามคอร์ด)'], ...guitars.map(p => [String(p.ch), `${S.programs[p.program]} (ช่อง ${p.ch + 1})`]), ['chords', 'เกาตามคอร์ด']], ui('tabFrom'), v => setUi({ tabFrom: v }), 'แท็บมาจาก')),
      h('p.muted', 'คอร์ดแกะจากโน้ตของเครื่องดนตรีทุกชิ้นในเพลง และเปลี่ยนตามคีย์ที่ปรับให้เอง')]
  },
  sing: () => [option('autoNext', 'ขึ้นเพลงต่อไปเอง', 'หลังแสดงคะแนนครู่หนึ่ง'), option('record', 'อัดเสียงที่ร้องไว้ฟัง', 'เก็บ 5 เพลงล่าสุด กดบันทึกเป็นไฟล์ได้ที่หน้าคะแนน'), option('announce', 'เสียงประกาศคะแนน'), option('levelSongs', 'ปรับทุกเพลงให้ดังเท่ากัน'), h('p.muted', 'คีย์และจังหวะที่ปรับของแต่ละเพลงจะถูกจำไว้ให้ครั้งหน้า')],
  device: async () => {
    S.devices = await ask('devices')
    const list = (all, name) => [['', `ตามที่ตั้งใน Windows${all.find(d => d.default) ? ` (${all.find(d => d.default).name})` : ''}`], ...all.map(d => [d.id, d.name])]
    const set = a => ask('options', a).then(o => { S.options = o }).catch(e => toast(e.message, 'error'))
    return [h('label.field', h('span', 'ลำโพง'), choose(list(S.devices.speakers), S.options.speaker, v => set({ speaker: v }), 'ลำโพง')), h('label.field', h('span', 'ไมค์'), choose(list(S.devices.mics), S.options.micDevice, v => set({ micDevice: v }), 'ไมค์')), status(),
      h('p', { class: S.state.output === 'on' ? 'muted' : '' }, S.state.output === 'on' ? 'ลำโพงทำงานปกติ' : 'ยังเปิดลำโพงไม่ได้ โปรแกรมจะลองใหม่เองเรื่อย ๆ'),
      dial({ label: 'ชดเชยลำโพงที่เสียงช้า (ทีวี/บลูทูธ)', max: 0.6, step: 0.01, value: S.options.speakerDelay, show: v => `${Math.round(v * 1000)} ms`, oninput: v => { clearTimeout(set.t); set.t = setTimeout(() => set({ speakerDelay: v }), 200) } }), h('p.muted', 'ถ้าเนื้อเพลงวิ่งนำเสียง ให้เพิ่มจนเนื้อตรงกับเสียงที่ได้ยิน'),
      h('p.muted', 'คาราโอเกะแบบวีดีโอ: เสียงดนตรีออกที่ลำโพงหลักของ Windows ส่วนเสียงไมค์ออกที่ลำโพงที่เลือกไว้ตรงนี้ เลือกให้ตรงกันจะดีที่สุด'),
      option('safeBuffer', 'เครื่องช้า: ใช้บัฟเฟอร์ยาวขึ้น', 'กันเสียงสะดุด แต่เสียงไมค์จะช้าลงเล็กน้อย')]
  },
  library: () => [library.page(),
    option('checkLibrary', 'ตรวจไฟล์เพลงให้เบื้องหลัง', 'หาเพลงที่เสียและเพลงที่มีทำนองนำ หยุดเองตอนร้องเพลง'), scan && h('p.muted', scan.done >= scan.all ? `ตรวจครบแล้ว พบไฟล์เสีย ${count(scan.bad)} เพลง` : `ตรวจแล้ว ${count(scan.done)} จาก ${count(scan.all)} เพลง`), scan && scan.done < scan.all && h('div.gauge', h('i', { style: { width: scan.done / scan.all * 100 + '%' } }))],
  phone: () => [phonePanel(true), option('phoneSongs', 'ให้จองเพลงจากมือถือได้')],
  keys: () => [h('div.keys', [['Space', 'พัก / เล่นต่อ'], ['N', 'เพลงต่อไป'], ['Enter', 'ข้ามช่วงดนตรี หรือดูคะแนนเมื่อร้องจบ'], ['/', 'ค้นหาเพลง'], ['G', 'ส่งของขวัญ'], ['R', 'แรงก์ โทรฟี่ และเหรียญ'], ['M', 'เปิด / ปิดไมค์'], ['S', 'ห้องเสียง'], ['L', 'กล้องและจอ'], ['C', 'แสดง / ซ่อนคอร์ด'], ['T', 'แสดง / ซ่อนแท็บกีตาร์'], ['+  −', 'เพิ่ม / ลดคีย์'], ['[  ]', 'ช้าลง / เร็วขึ้น'], ['←  →', 'ถอย / ข้าม 5 วินาที'], ['↑  ↓', 'เสียงดนตรีดังขึ้น / เบาลง'], ['1 – 8', 'เสียงประกอบ ปรบมือ เฮ แตร'], ['F1', 'สอนการใช้งาน'], ['F11', 'เต็มจอ'], ['Esc', 'ปิดหน้าต่างที่เปิดอยู่']].map(([k, t]) => [h('kbd', k), h('span', t)]))],
  about: () => [h('h3', 'เริ่มต้นใช้งาน'), h('div.wraprow', button('สอนการใช้งาน', 'help', () => emit('tour.open')), button('ตั้งค่าทีละขั้น', 'sliders', () => emit('setup.open'))), look('tips', 'แนะนำเมื่อเปิดหน้าใหม่ครั้งแรก', 'แถบเล็ก ๆ ถามว่าจะดูวิธีใช้หน้านั้นไหม'), about.page(), option('checkUpdates', 'ตรวจหาเวอร์ชันใหม่ให้เอง', 'ถามเว็บ XMAN Studio เงียบ ๆ ตอนไม่ได้ร้องเพลง'), option('news', 'แสดงข่าวและเพลงใหม่จาก XMAN Studio', 'โหลดมาเก็บไว้ในเครื่อง ชั่วโมงละครั้งตอนไม่ได้ร้องเพลง')],
}
on('scan', m => { scan = m; if (sheet.name() === 'settings' && tab === 'library') go('library') })
on('phone', () => { if (sheet.name() === 'settings' && tab === 'phone') go('phone') })
on('library', () => { if (sheet.name() === 'settings' && tab === 'library') go('library') })
about.changed(() => { if (sheet.name() === 'settings' && tab === 'about') go('about') })
export const show = v => { tab = v; sheet.name() === 'settings' ? go(v) : sheet.open('settings') }
sheet.define('settings', 'ตั้งค่า', 'right', () => ({ body: [tabs, body], shown: () => go(tab) }), { width: '44rem', wide: true })
