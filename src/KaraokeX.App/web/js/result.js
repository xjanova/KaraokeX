// The end of a song: score, today's ranking, listen again.
import { S, h, fill, icon, button, face, giftImage, count, time, on, tell, ask, toast, main } from './core.js'
import { stars } from './stage.js'
import { cups } from './cheer.js'
import { silver } from './coins.js'
import * as clock from './clock.js'
import * as fx from './fx.js'
import { find } from './mic.js'

export const root = h('div.result', { hidden: true })
let shown = null, bars = [], number = null, want = 0, have = 0, wait = null, until = 0, seconds = 0, player = null, playedBar = null, playedTime = null

const line = (text, v, i) => { const bar = h('i'); bars.push([bar, v, i]); return h('div.scoreline.card', h('span', text), h('div.gauge', bar), h('b.num', v)) }

/** What the song has brought to whoever sang it: experience, a new level, trophies. */
function earned(r) {
  const e = r.earned, up = e?.level > e?.was
  if (!e) return main && r.sang && !r.person ? h('p.nobody', icon('trophy'), 'เลือกชื่อผู้ร้องก่อนร้อง จะได้เลเวล เหรียญ และโทรฟี่ของตัวเอง') : null
  const width = xp => Math.max(0, Math.min(100, (xp - e.from) / (e.next - e.from) * 100)), bar = h('i', { style: { width: width(e.before) + '%' } })
  setTimeout(() => { bar.style.width = width(e.now) + '%' }, 1200)
  return h('section.panel.earned', { class: up ? 'up' : '' }, face(e.person, r.singer, r.avatar), h('div.grow', h('div.row', h('b.level', up ? `ขึ้นเลเวล ${e.level}!` : `เลเวล ${e.level}`), h('span.grow.clip.muted', e.title), h('b.num', `+${count(e.xp)} EXP`), r.coins > 0 && silver(r.coins)), h('div.gauge', bar), h('small.muted.num', `อีก ${count(e.next - e.now)} EXP ถึงเลเวล ${e.level + 1}`)),
    e.trophies.length > 0 && h('div.cups', cups(e.trophies, 3)))
}

export function show(r) {
  root.hidden = !r
  if (!r || r === shown) { if (!r) shown = null; return }
  shown = r
  bars = []
  want = r.total
  have = 0
  number = h('div.big.num', '0')
  const five = stars(0)
  const medal = h('div.medal', h('div.bulbs', Array.from({ length: 24 }, (_, i) => h('i', { style: { '--i': i } }))), number, five)
  const kept = r.gifts.filter(g => g.count)
  const left = h('section.panel.crest.side', h('h2', 'คะแนน'),
    r.exact ? [line('เสียงตรงคีย์', r.pitch, 0), line('ตรงจังหวะ', r.timing, 1), line('ลากเสียง', r.sustain, 2), line('ลูกคอ', r.vibrato, 3)] : [line('เข้ากับดนตรี', r.pitch, 0), line('ร้องตามเนื้อ', r.timing, 1), h('p.muted', 'เพลงนี้ไม่มีทำนองนำในไฟล์ จึงให้คะแนนจากเสียงที่เข้ากับดนตรีและการร้องตามเนื้อ')],
    h('div.facts', r.exact && h('span', `ร้องตรง ${count(r.hit)} จาก ${count(r.notes)} ตัวโน้ต`), h('span', `คอมโบสูงสุด ${count(r.combo)}`), r.coins > 0 && !r.earned && h('span', `กระเป๋าของบ้านได้ ${count(r.coins)} เหรียญ`)))
  const right = h('section.panel.crest.side', h('h2', 'อันดับวันนี้'),
    r.top.length ? r.top.map(p => h('div.rank.card', { class: p.me ? 'pick' : '' }, h('span.medalno', { class: 'm' + p.rank }, p.rank), face(p.person, p.singer, p.avatar), h('div.grow', h('div.clip', p.singer || 'ไม่ระบุชื่อ'), h('small.clip.muted', p.title)), h('b.num', p.total))) : h('p.muted', 'ยังไม่มีคะแนนวันนี้'),
    kept.length ? h('div.got', kept.map(g => h('div', giftImage(g.id), h('span.num', `×${g.count}`)))) : null)
  const middle = r.sang ? h('div.middle', medal, h('div.ribbon', h('span', r.word)), h('div.what', h('b.clip', r.title), h('span.clip', [r.artist, r.singer && `ร้องโดย ${r.singer}`].filter(Boolean).join(' · ')))) :
    r.video ? h('div.middle', h('section.panel.crest.quiet', icon('star'), h('h2', 'ร้องจบแล้ว'), h('p', r.title), h('p.muted', 'คาราโอเกะแบบวีดีโอไม่มีโน้ตในไฟล์ จึงไม่มีคะแนน'))) :
    h('div.middle', h('section.panel.crest.quiet', icon('micoff'), h('h2', 'จบเพลงแล้ว'), h('p', 'ไม่ได้ยินเสียงร้องจากไมค์ เพลงนี้เลยไม่มีคะแนน'), main && button('ตรวจไมค์', 'mic', find)))
  const again = button('ร้องอีกครั้ง', 'repeat', () => tell('again'), 'big'), listen = r.recording && button('ฟังเสียงที่ร้อง', 'phones', () => tell('listen'), 'big')
  seconds = r.seconds
  until = seconds ? performance.now() + seconds * 1000 : 0
  wait = h('small.num')
  const next = S.queue.length ? h('button.btn.main.big', { type: 'button', onclick: () => tell('next') }, icon('next'), h('span', 'เพลงต่อไป'), wait) : button('เลือกเพลงต่อ', 'search', () => tell('stop'), 'main big')
  playedBar = h('i')
  playedTime = h('span.num')
  const track = h('div.track', { onpointerdown: e => { const b = track.getBoundingClientRect(); tell('seek', { t: (e.clientX - b.left) / b.width * S.state.length }) } }, playedBar)
  const toggle = button('พัก', 'pause', () => tell('pause'), 'main')
  player = h('div.player.panel', { hidden: true }, icon('phones'), toggle, track, playedTime, button('เก็บเป็นไฟล์', 'save', save), button('ปิด', 'close', () => tell('listen.stop'), 'ghost'))
  player.toggle = toggle
  const stay = seconds > 0 && button('อยู่หน้านี้ก่อน', null, e => { until = 0; wait.textContent = ''; tell('wait'); e.currentTarget.remove() }, 'ghost')
  fill(root, h('div.resultcols', { class: r.sang ? '' : 'single' }, r.sang && left, middle, r.sang && right), earned(r), main && h('div.actions', again, listen, next, stay), main && player)
  if (!r.sang) return
  setTimeout(() => { for (const [b, v] of bars) b.style.width = v + '%' }, 250)
  setTimeout(() => five.set(r.stars), 900)
  if (r.earned?.trophies.length || r.earned?.level > r.earned?.was) setTimeout(() => { if (shown === r) fx.confetti(120) }, 2300)
  if (r.stars >= 3) { fx.confetti(r.stars * 45); for (let i = 0; i < r.stars * 2; i++) fx.firework(undefined, undefined, 1, 0.4 + i * 0.35) }
}
async function save() { try { const r = await ask('recording.save'); if (r?.saved) toast('เก็บไฟล์เสียงแล้ว') } catch (e) { toast(e.message, 'error') } }

export function state() {
  if (!player) return
  const listening = S.state.phase === 'listening'
  player.hidden = !listening
  root.classList.toggle('listening', listening)
  if (listening) { until = 0; if (wait) wait.textContent = ''; fill(player.toggle, icon(S.state.playing ? 'pause' : 'play'), h('span', S.state.playing ? 'พัก' : 'เล่น')) }
}

export function frame(dt) {
  if (root.hidden || !number) return
  if (have !== want) { have = Math.min(want, have + Math.max(12, (want - have) * 2.2) * dt * 1.6); const t = String(Math.round(have)); if (number.textContent !== t) number.textContent = t }
  if (until) { const left = Math.max(0, Math.ceil((until - performance.now()) / 1000)); const t = left ? `ใน ${left}` : ''; if (wait.textContent !== t) wait.textContent = t }
  if (S.state.phase === 'listening' && S.state.length) { const t = clock.position(); playedBar.style.transform = `scaleX(${Math.min(1, t / S.state.length)})`; const s = `${time(t / 1000)} / ${time(S.state.length / 1000)}`; if (playedTime.textContent !== s) playedTime.textContent = s }
}
on('wait', () => { until = 0 })
