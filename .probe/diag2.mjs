import { spawn } from 'node:child_process';
import readline from 'node:readline';
const exe = process.argv[2];
const pid = Number(process.argv[3]);
const child = spawn(exe, [], { stdio: ['pipe', 'pipe', 'pipe'], windowsHide: true });
const rl = readline.createInterface({ input: child.stdout });
const pending = new Map(); let seq = 0;
rl.on('line', (l) => { let f; try { f = JSON.parse(l); } catch { return; } if (f.id != null && pending.has(f.id)) { const r = pending.get(f.id); pending.delete(f.id); r(f); } });
function req(op, args, ms) { const id = ++seq; const p = new Promise((res) => { const t = setTimeout(() => { pending.delete(id); res({ ok: false, error: { code: 'TIMEOUT', message: op } }); }, ms || 90000); pending.set(id, (f) => { clearTimeout(t); res(f); }); }); child.stdin.write(JSON.stringify({ id, op, args: args || {} }) + '\n'); return p; }
await req('hello', {});
const g = await req('gpu.sample', { pid, intervalMs: 800, samples: 4 }, 60000);
console.log('GPU', JSON.stringify(g.data || g.error).slice(0, 1200));
const fr = await req('frame.report', { pid, durationSec: 5, intervalMs: 500 }, 90000);
console.log('FRAME', JSON.stringify(fr.data || fr.error).slice(0, 1200));
child.stdin.end();
setTimeout(() => { try { child.kill(); } catch {} process.exit(0); }, 200);
