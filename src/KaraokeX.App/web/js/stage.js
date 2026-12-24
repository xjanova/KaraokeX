// The singing screen: song card, score, melody lane, words, gifts coming in.
import { S, h, fill, on, ui, withBand, low, scene, clamp, face, rankName, giftImage, icon, main } from './core.js'
import { Lyrics } from './lyrics.js'
import { Lane } from './lane.js'
import { Strip } from './strip.js'
import * as fx from './fx.js'
import * as video from './video.js'
import * as mic from './mic.js'

const star = '<svg viewBox="0 0 100 100"><path d="M50 4 61.800 36.800 96.500 38 69 59.400 78.600 92.800 50 73.200 21.400 92.800 31 59.400 3.500 38 38.200 36.800Z"/></svg>'
export function stars(n) {
  const e = h('div.stars', { role: 'img' })
  for (let i = 0; i < 5; i++) {
    const s = h('span.star')
    s.innerHTML = star + star
    s.children[0].style.fill = 'var(--star-off)'
    s.children[1].style.fill = 'var(--star)'
    s.children[1].classList.add('lit')
    e.append(s)
  }
  e.set = v => { e.setAttribute('aria-label', `${v} ดาว`); [...e.children].forEach((c, i) => c.classList.toggle('on', i < v)) }
  e.set(n)
  return e
}

const title = h('div.title.clip'), artist = h('div.artist.clip'), key = h('span'), tempo = h('span'), who = h('div', { hidden: true })
const card = h('div.songcard.panel.crest', who, h('div.grow', title, artist), h('div.chips', h('span.chip', h('b', 'คีย์'), key), h('span.chip', h('b', 'จังหวะ'), tempo)))
const total = h('div.total', '0'), combo = h('div.combo.off', 'x0'), starRow = stars(0)
const bulbs = h('div.bulbs', Array.from({ length: 18 }, (_, i) => h('i', { style: { '--i': i } })))
const score = h('div.scorebox.panel', bulbs, total, starRow, combo)
const canvas = h('canvas'), laneNote = h('div.note')
const laneBox = h('div.lane.panel', canvas, laneNote)
const stripCanvas = h('canvas'), stripBox = h('div.strip.panel', { hidden: true, role: 'img', 'aria-label': 'คอร์ดและแท็บกีตาร์' }, stripCanvas)
const feed = h('div.feed'), words = h('div.words'), micHint = h('div.michint.panel', { hidden: true })
const titleCard = h('div.titlecard'), pauseMark = h('div.pausemark', { hidden: true }, icon('pause'))
export const root = h('div.stage', { hidden: true }, video.root, laneBox, stripBox, words, feed, card, score, micHint, titleCard, pauseMark)

export const lane = new Lane(canvas)
export const lyrics = new Lyrics(words)
export const strip = new Strip(stripCanvas)

let shownScore = 0, wantScore = 0, titleUntil = 0, silentFor = 0, judgedAt = 0, judged = []

export function size() {
  const w = root.clientWidth, hh = root.clientHeight
  if (!w) return
  const upright = w / hh < 0.8
  const chords = !stripBox.hidden && ui('chords'), tab = !stripBox.hidden && ui('tab'), room = upright || hh < 500 || low() ? (chords ? 0.9 : 1) : chords && tab ? 0.74 : chords ? 0.82 : tab ? 0.8 : 1
  const base = Math.min(w * (upright ? 0.086 : 0.069), hh * (hh < 500 ? 0.17 : upright ? 0.06 : withBand() ? 0.112 : S.face ? 0.096 : 0.128) * room)
  root.style.setProperty('--ly', (base * ui('lyricSize')).toFixed(1) + 'px')
  words.classList.toggle('center', !!ui('lyricCenter') || w / hh < 1.45)
  lane.resize()
  strip.resize()
  lyrics.refit()
}

/** The camera or the band alone: gifts still come in, the words are on another screen. */
export const bare = () => ['camera', 'band'].includes(scene())

/** Which parts are on stage: the melody lane, the chords, the tablature. */
export function parts() {
  // not S.song: that one stays the last song until the next one has arrived, when the lane and the strip are already empty
  const song = strip.song, any = !!song && song.chords?.length > 0 && (ui('chords') || ui('tab')) && !bare()
  laneBox.hidden = !ui('lane') || !song?.exact || (any && low()) || bare()
  stripBox.hidden = !any
  card.hidden = !ui('songcard')
  score.hidden = !ui('score')
  feed.hidden = !ui('feed')
  root.classList.toggle('bare', bare())
  root.classList.toggle('nolane', laneBox.hidden)
  for (const [c, on] of [['with-chords', any && ui('chords')], ['with-tab', any && ui('tab')]]) root.classList.toggle(c, !!on)
  strip.change()
  lyrics.chords(any && ui('chords') ? strip.chords : [])
  size()
}

export function load(song) {
  const star = S.people.get(song?.person)
  who.hidden = !star
  fill(who, star && face(star.id, star.name, star.avatar))
  title.textContent = song?.title ?? ''
  artist.textContent = [song?.artist, song?.singer && `ร้องโดย ${song.singer}`].filter(Boolean).join(' · ')
  root.classList.toggle('video', !!song?.video)
  lyrics.load(song)
  lane.load(song)
  strip.load(song)
  parts()
  micHint.hidden = true
  shownScore = wantScore = silentFor = 0
  total.textContent = '0'
  starRow.set(0)
  combo.textContent = 'x0'
  combo.classList.add('off')
  judged = []
  for (const j of root.querySelectorAll('.judge')) j.remove()
  if (!song) { titleCard.replaceChildren(); return }
  const first = lyrics.lines[0]?.start ?? 1e9
  titleUntil = clamp(first - 3200, 2600, 6500)
  titleCard.classList.remove('bye')
  fill(titleCard, h('div.t', song.title), h('div.s', song.artist), star ? h('div.s.onstage', face(star.id, star.name, star.avatar, 'huge'), h('div', star.name, h('small', `${rankName(star.rank)} · เลเวล ${star.level}`))) : song.singer && h('div.s', `♪ ${song.singer} ♪`))
  size()
}

export function state() {
  const s = S.state, singing = (s.phase === 'singing' || s.phase === 'loading') && !video.showing()
  video.state()
  root.classList.toggle('rest', s.phase !== 'singing' && s.phase !== 'loading')
  if (S.song && strip.song && strip.key !== s.key) { strip.key = s.key; parts() }
  key.textContent = s.key > 0 ? `+${s.key}` : String(s.key)
  tempo.textContent = S.song?.bpm ? String(Math.round(S.song.bpm * s.tempo)) : `${Math.round(s.tempo * 100)}%`
  const paused = s.phase === 'singing' && !s.playing && root.dataset.began === '1'
  root.classList.toggle('paused', paused)
  pauseMark.hidden = !paused || video.showing()
  if (s.playing) root.dataset.began = '1'
  if (s.phase === 'loading') root.dataset.began = '0'
  if (singing && s.mic.state !== 'on') hint(mic.trouble(s.mic))
  else if (silentFor < 8) micHint.hidden = true
}
function hint(text) { fill(micHint, h('span.row', icon('micoff'), text, main && mic.broken() && h('button.btn', { type: 'button', onclick: mic.find }, 'หาไมค์'))); micHint.hidden = false }

on('score', m => {
  wantScore = m.total
  starRow.set(m.stars)
  combo.textContent = `x${m.combo}`
  combo.classList.toggle('off', m.combo < 2)
})

on('voice', m => {
  if (m.p.length) lane.sing(m.p)
  // a microphone that sends nothing at all is switched off or muted; quiet rooms are never completely silent
  if (S.state.phase === 'singing' && S.state.playing && S.state.mic.state === 'on' && !video.showing()) {
    silentFor = m.db <= -90 ? silentFor + 0.033 : 0
    if (silentFor > 8 && micHint.hidden) hint('ไมค์เงียบสนิท ตรวจสวิตช์ที่ตัวไมค์หรือปุ่มปิดเสียง')
    if (silentFor === 0 && !micHint.hidden) micHint.hidden = true
  }
  for (let i = 0; i < m.h.length; i += 3) judge(m.h[i], m.h[i + 1], m.h[i + 2])
})

let lastCombo = 0
function judge(index, points, run) {
  judged.push(points)
  if (run >= 10 && run % 10 === 0 && run !== lastCombo) {
    lastCombo = run
    say(`คอมโบ ${run}!`, 'var(--score)')
    combo.classList.remove('bump')
    void combo.offsetWidth
    combo.classList.add('bump')
    const r = combo.getBoundingClientRect()
    if (ui('hits')) fx.burst(r.left + r.width / 2, r.top + r.height / 2, '#ffd23f', 18 + run / 2, 300)
    if (run % 50 === 0 && ui('hits')) for (let i = 0; i < 4; i++) fx.firework(undefined, undefined, 1, i * 0.25)
    judged = []
    judgedAt = performance.now()
    return
  }
  const now = performance.now()
  if (now - judgedAt < 1300 || judged.length < 2) return
  judgedAt = now
  const mean = judged.reduce((a, b) => a + b, 0) / judged.length
  judged = []
  if (mean >= 88) say('เป๊ะ!', 'var(--j1)'); else if (mean >= 68) say('เยี่ยม', 'var(--j2)'); else if (mean >= 45) say('ดี', 'var(--j3)')
}
function say(text, colour) {
  if (!ui('hits') || !laneBox.offsetWidth || !lane.mark) return
  const e = h('div.judge', { style: { '--c': colour, left: laneBox.offsetLeft + lane.mark.x + 'px', top: laneBox.offsetTop + clamp(lane.mark.y - 26, 4, 400) + 'px' } }, text)
  root.append(e)
  setTimeout(() => e.remove(), 800)
}

/** A card that comes in beside the song and leaves by itself. */
export function beside(e) {
  feed.prepend(e)
  while (feed.children.length > 4) feed.lastChild.remove()
  setTimeout(() => { e.classList.add('bye'); setTimeout(() => e.remove(), 500) }, 9000)
}
on('gift', m => {
  beside(h('div.feedcard.panel', { class: m.gold ? 'gold' : '' }, giftImage(m.gift), h('div.grow', h('div.who.row', face(m.person, m.from, m.avatar), h('span.clip', m.from)), h('div.what', `ส่ง${m.name}`, m.count > 1 && h('b.many', ` ×${m.count}`), !m.stage && m.receiver && ` ให้ ${m.receiver}`))))
  if (ui('gifts') && !video.showing()) fx.gift(m.gift, m.count) // a film moves aside for the card instead
})

export function frame(t, dt) {
  if (root.hidden || bare() && !ui('score')) return
  if (titleCard.firstChild && t > titleUntil) { titleCard.classList.add('bye'); if (t > titleUntil + 900) titleCard.replaceChildren() }
  if (t < titleUntil && t < (lyrics.lines[0]?.start ?? 1e9) - 3200) { if (lyrics.shown[0] || lyrics.shown[1]) lyrics.clear() } else lyrics.frame(t)
  if (!laneBox.hidden) lane.draw(t, dt)
  if (!stripBox.hidden) strip.draw(t)
  if (shownScore !== wantScore) {
    const d = wantScore - shownScore
    shownScore = Math.abs(d) < 0.6 ? wantScore : shownScore + d * Math.min(1, dt * 7)
    const text = String(Math.round(shownScore))
    if (total.textContent !== text) total.textContent = text
  }
}

export function jumped(t) { lane.jumped(t); strip.jumped(); lyrics.clear(); titleUntil = Math.min(titleUntil, t) }
export const spot = () => laneBox
if (!main) root.classList.add('audience')
