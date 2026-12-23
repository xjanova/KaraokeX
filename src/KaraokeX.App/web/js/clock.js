// Where the song is right now. The program reports the position a few times a second; in between it is
// calculated. Messages can only arrive late, never early, so the largest offset of the last few is the truth.
let base = 0, at = 0, speed = 0, settled = 0
const offsets = []

export const position = (now = performance.now()) => base + (now - at) * speed
export const running = () => speed > 0

export function jump(t) { base = t; at = performance.now(); offsets.length = 0; settled = at + 400 }

export function heard(m) {
  const now = performance.now()
  if (now < settled && Math.abs(position(now) - m.t) > 700) return // still reports the place before the jump
  if (m.v !== speed || Math.abs(position(now) - m.t) > 150) {
    speed = m.v
    base = m.t
    at = now
    offsets.length = 0
    if (speed) offsets.push(m.t - speed * now)
    return
  }
  if (!speed) { base = m.t; at = now; return }
  offsets.push(m.t - speed * now)
  if (offsets.length > 16) offsets.shift()
  const wanted = Math.max(...offsets), have = base - speed * at
  const step = Math.max(-4, Math.min(4, (wanted - have) * 0.5)) // glide, so the words never jerk
  base = position(now) + step
  at = now
}
