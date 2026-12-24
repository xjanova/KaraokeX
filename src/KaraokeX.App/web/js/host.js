// The wire to the program: WebView2 messages in the real window, a WebSocket in a test browser.
// other programs show pages in WebView2 too, so the address decides, not the browser
const view = location.hostname === 'kx.app' ? window.chrome?.webview : null
const listeners = new Map(), waiting = new Map(), later = new Map()
let nextId = 1, socket = null

function receive(m) {
  if (m.type === 'reply') {
    const w = waiting.get(m.id)
    if (!w) return
    waiting.delete(m.id)
    if (m.ok) w.resolve(m.data); else w.reject(new Error(m.error || 'ทำรายการนี้ไม่สำเร็จ ลองอีกครั้งนะคะ'))
    return
  }
  emit(m.type, m)
}

export function on(type, f) { if (!listeners.has(type)) listeners.set(type, new Set()); listeners.get(type).add(f); return () => listeners.get(type).delete(f) }
export function emit(type, m) { for (const f of listeners.get(type) ?? []) try { f(m) } catch (e) { report(type, e) } }

/** Asks the program for something; the promise fails with a text the user can read. */
export function ask(cmd, args) {
  return new Promise((resolve, reject) => {
    const id = nextId++
    waiting.set(id, { resolve, reject })
    const m = { no: id, cmd, ...args } // not "id": that is what many commands call their song, preset or microphone
    if (view) view.postMessage(m)
    else if (socket?.readyState === 1) socket.send(JSON.stringify(m))
    else { waiting.delete(id); reject(new Error('ยังเชื่อมต่อกับโปรแกรมไม่ได้')) }
  })
}
/** Like ask, but a problem is shown as a message by itself. */
export const tell = (cmd, args) => ask(cmd, args).catch(e => { emit('toast', { text: e.message, kind: 'error' }) })

/** Without an answer: the pictures of a broadcast. */
export function send(cmd, args) { const m = { cmd, ...args }; if (view) view.postMessage(m); else if (socket?.readyState === 1) socket.send(JSON.stringify(m)) }

/** For sliders: only the newest value of each kind travels, at most 25 times a second. */
export function tellSoon(key, cmd, args) {
  const had = later.get(key)
  if (had) { had.args = { ...had.args, ...args }; return }
  const job = { args: null }
  later.set(key, job)
  tell(cmd, args)
  const step = () => { if (!job.args) { later.delete(key); return } const a = job.args; job.args = null; tell(cmd, a); setTimeout(step, 40) }
  setTimeout(step, 40)
}

/** Hands dropped files to the program with their real paths; only the program's own window can do that. */
export function drop(files) {
  if (!view?.postMessageWithAdditionalObjects) return false
  view.postMessageWithAdditionalObjects('drop', files)
  return true
}

let reports = 0
export function report(where, e) {
  console.error(where, e)
  if (reports++ < 30) ask('log', { text: `${where}: ${e?.message ?? e} ${String(e?.stack ?? '').split('\n').slice(1, 4).join(' | ')}` }).catch(() => {})
}

export const userFile = name => (view ? 'https://user.kx.app/' : '/user/') + encodeURIComponent(name)

export function connect() {
  if (view) { view.addEventListener('message', e => receive(e.data)); return Promise.resolve() }
  return new Promise(ready => {
    const open = () => {
      socket = new WebSocket(`ws://${location.host}/ws`)
      socket.onopen = () => { if (ready) { ready(); ready = null } else emit('reconnected', {}) }
      socket.onmessage = e => receive(JSON.parse(e.data))
      socket.onclose = () => { for (const w of waiting.values()) w.reject(new Error('การเชื่อมต่อกับโปรแกรมหลุด')); waiting.clear(); setTimeout(open, 1000) }
    }
    open()
  })
}
