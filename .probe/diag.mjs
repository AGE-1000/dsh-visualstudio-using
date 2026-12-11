import { spawn } from 'node:child_process';
import readline from 'node:readline';
const exe = process.argv[2];
const target = process.argv[3] || 'msedgewebview2';
const child = spawn(exe, [], { stdio: ['pipe', 'pipe', 'pipe'], windowsHide: true });
const rl = readline.createInterface({ input: child.stdout });
const pending = new Map(); let seq = 0;
rl.on('line', (l) => { let f; try { f = JSON.parse(l); } catch { return; } if (f.id != null && pending.has(f.id)) { const r = pending.get(f.id); pending.delete(f.id); r(f); } });
function req(op, args, ms) { const id = ++seq; const p = new Promise((res) => { const t = setTimeout(() => { pending.delete(id); res({ ok: false, error: { code: 'TIMEOUT', message: op } }); }, ms || 90000); pending.set(id, (f) => { clearTimeout(t); res(f); }); }); child.stdin.write(JSON.stringify({ id, op, args: args || {} }) + '\n'); return p; }
await req('hello', {});
const g = await req('gpu.sample', { processName: target, intervalMs: 600, samples: 3 }, 60000);
console.log('GPU', JSON.stringify(g.data || g.error).slice(0, 1000));
const t = await req('metrics.threads', { processName: target, intervalMs: 600, top: 4 }, 60000);
console.log('THREADS', JSON.stringify(t.data || t.error).slice(0, 500));
const fr = await req('frame.report', { processName: target, durationSec: 4, intervalMs: 500 }, 90000);
console.log('FRAME', JSON.stringify(fr.data || fr.error).slice(0, 1000));
child.stdin.end();
setTimeout(() => { try { child.kill(); } catch {} process.exit(0); }, 200);
