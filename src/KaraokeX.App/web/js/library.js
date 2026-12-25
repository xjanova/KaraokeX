// Where the songs come from: the first start without any, the folder list in the settings, files dropped on the window.
import { S, h, fill, icon, button, iconButton, on, ask, tell, toast, count, confirm } from './core.js'
import { drop } from './host.js'

const pick = cmd => async () => { try { await ask(cmd) } catch (e) { toast(e.message, 'error') } }
const kinds = () => h('div.kinds', ['.emk', 'NCN (.mid .lyr .cur)', '.kar', '.mid', '.zip'].map(k => h('span.tag', k)))
const adders = big => [button('เพิ่มโฟลเดอร์เพลง', 'folder', pick('library.folder'), big ? 'main big' : ''), button('เลือกไฟล์เพลง', 'plus', pick('library.files'), big ? 'big' : '')]

// ---------------------------------------------------------------- no songs yet
let found = null
const near = h('div.near'), nearSetup = h('div.near')
const look = () => { if (!found) { found = []; ask('library.find').then(f => { found = f; showFound() }, () => {}) } showFound() }

export function welcome() {
  const lost = S.library.folders?.some(f => f.missing)
  look()
  return h('div.welcome',
    h('h2', lost ? 'หาโฟลเดอร์เพลงไม่เจอ' : 'เพิ่มเพลงก่อน แล้วเริ่มร้องได้เลย'),
    lost && h('p', 'ตรวจว่าต่อไดรฟ์ไว้แล้ว จากนั้นกดตรวจอีกครั้ง'), lost && button('ตรวจอีกครั้ง', 'repeat', () => tell('library.refresh'), 'main'),
    h('div.wraprow', adders(true)), near,
    h('p.muted', 'หรือลากไฟล์ โฟลเดอร์ หรือไฟล์ zip มาวางบนหน้าต่างนี้'), kinds(),
    h('div.wraprow', button('ลองเพลงตัวอย่าง', 'play', () => tell('demo'))),
    h('small.muted', 'โปรแกรมไม่มีเพลงแถมมาให้ ใช้กับไฟล์เพลงที่คุณมีสิทธิ์ใช้'))
}
/** For the first set-up: what is there already, and every way to add more. */
export function sources() {
  look()
  const l = S.library, there = (l.folders ?? []).filter(f => f.count > 0 || f.missing)
  return [
    l.opening ? h('div.setline', h('div.spinner'), h('p', l.message || 'กำลังเปิดคลังเพลง')) : l.count > 0 && h('div.setline.good', icon('check'), h('p', h('b.num', count(l.count)), ' เพลงพร้อมร้องแล้ว เพิ่มอีกได้')),
    there.length > 0 && h('div.folders', there.slice(0, 5).map(f => h('div.folder.card', { class: f.missing ? 'missing' : '' }, icon(f.own ? 'save' : 'folder'), h('span.grow.path', f.own ? 'เพลงที่นำเข้า' : f.path), h('span.num', f.missing ? 'ไม่พบไดรฟ์' : `${count(f.count)} เพลง`)))),
    nearSetup, h('div.wraprow', adders(true)),
    h('p.muted', 'หรือลากไฟล์ โฟลเดอร์ หรือไฟล์ zip มาวางบนหน้าต่างนี้ได้เลย'), kinds(),
    h('p.muted', 'โฟลเดอร์ที่เพิ่มจะใช้ไฟล์จากที่เดิม ไม่แก้ไขและไม่ย้าย โปรแกรมไม่มีเพลงแถมมาให้ ใช้กับไฟล์ที่คุณมีสิทธิ์ใช้'),
  ]
}
function showFound() {
  const left = (found ?? []).filter(p => !S.library.folders?.some(f => f.path === p))
  for (const e of [near, nearSetup]) fill(e, left.length ? [h('p', 'พบคลังเพลงคาราโอเกะในเครื่องนี้'), left.slice(0, 4).map(path => h('div.folder.card', icon('folder'), h('span.grow.path', path), button('ใช้คลังนี้', 'check', () => tell('library.use', { path }), 'main small')))] : null)
}

// ---------------------------------------------------------------- the page in the settings
export function page() {
  const l = S.library
  return [
    h('p', h('b.num', count(l.count)), ' เพลงในเครื่อง ', l.opening && h('span.muted', l.message)),
    h('div.folders', (l.folders ?? []).map(f => h('div.folder.card', { class: f.missing ? 'missing' : '' }, icon(f.own ? 'save' : 'folder'),
      h('div.grow', h('div', f.own ? 'เพลงที่นำเข้า' : f.path.split(/[\\/]/).filter(Boolean).pop()), h('small.muted.path', f.path), f.missing && h('small.warn', 'ไม่พบโฟลเดอร์นี้ ตรวจว่าต่อไดรฟ์ไว้แล้ว')),
      h('span.num', `${count(f.count)} เพลง`),
      f.own ? button('เปิดโฟลเดอร์', null, () => tell('library.show'), 'small') : iconButton('close', 'เอาออกจากคลัง', async () => { if (await confirm('เอาโฟลเดอร์นี้ออกจากคลังไหม', 'ไฟล์เพลงในโฟลเดอร์ยังอยู่ครบ โปรแกรมแค่ไม่แสดงเพลงจากที่นี่', 'เอาออก')) tell('library.remove', { path: f.path }) }, 'ghost small')))),
    h('div.wraprow', adders(false), button('ตรวจหาเพลงใหม่', 'repeat', () => tell('library.refresh'))),
    h('p.muted', 'โฟลเดอร์ที่เพิ่มจะใช้ไฟล์จากที่เดิม ส่วนไฟล์ที่เลือกหรือลากมาวางจะถูกคัดลอกเข้า “เพลงที่นำเข้า”'), kinds(),
  ]
}

// ---------------------------------------------------------------- copying songs takes a while
const line = h('span.num.grow'), gauge = h('i'), bar = h('div.importbar.panel', { hidden: true, role: 'status' }, icon('save'), line, h('div.gauge', gauge), button('ยกเลิก', null, () => tell('library.stop'), 'small'))
on('import', m => {
  bar.hidden = !m.all
  line.textContent = `กำลังนำเข้าเพลง ${count(m.done)} จาก ${count(m.all)}`
  gauge.style.width = m.done / Math.max(1, m.all) * 100 + '%'
})

// ---------------------------------------------------------------- files dropped on the window
const zone = h('div.dropzone', { hidden: true }, h('div.panel.crest', icon('note'), h('b', 'วางเพลงที่นี่'), h('span.muted', 'ไฟล์เพลง โฟลเดอร์ หรือ zip')))
let inside = 0
const files = e => e.dataTransfer?.types.includes('Files')
export function watch(root) {
  root.append(zone, bar)
  addEventListener('dragenter', e => { if (files(e)) { inside++; zone.hidden = false } })
  addEventListener('dragleave', e => { if (files(e) && --inside <= 0) { inside = 0; zone.hidden = true } })
  addEventListener('dragover', e => { e.preventDefault(); if (e.dataTransfer) e.dataTransfer.dropEffect = files(e) ? 'copy' : 'none' })
  addEventListener('drop', e => {
    e.preventDefault()
    inside = 0
    zone.hidden = true
    if (e.dataTransfer?.files.length && !drop(e.dataTransfer.files)) toast('ลากไฟล์มาวางได้เฉพาะในหน้าต่างโปรแกรม')
  })
}
