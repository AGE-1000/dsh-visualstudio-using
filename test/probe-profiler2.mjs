import path from 'node:path';
import { readdir, stat } from 'node:fs/promises';
import { createBridge } from '../lib/bridge/client.js';
const bridge = createBridge({ config: { requestTimeoutMs: 90000 }, logger: { warn: (m) => console.log('WARN ' + m), info: () => {} } });
const delay = (ms) => new Promise((r) => setTimeout(r, ms));
async function scan(since) {
  const dirs = [process.env.TEMP, (process.env.LOCALAPPDATA || '') + '\\Temp', path.join(process.env.USERPROFILE, 'Documents')];
  const out = [];
  for (const d of dirs) {
    try {
      for (const e of await readdir(d, { withFileTypes: true })) {
        if (!e.isFile || !e.name.toLowerCase().endsWith('.diagsession')) continue;
        const full = path.join(d, e.name);
        const s = await stat(full);
        if (s.mtimeMs >= since) out.push(e.name + ' (' + s.size + 'B)');
      }
    } catch (err) { }
  }
  return out;
}
try {
  await bridge.request('hello', {});
  const conn = await bridge.request('vs.connect', { pid: 45476 }, { timeoutMs: 60000 });
  console.log('connected ' + conn.instanceId + ' mode=' + conn.mode);
  const t0 = Date.now() - 2000;
  for (const cmd of ['Debug.DiagnosticsHub.Launch', 'Debug.StartPerformanceAnalysis']) {
    const r = await bridge.request('debug.command', { command: cmd }, { timeoutMs: 60000 }).catch((e) => ({ error: e.code + ': ' + e.message }));
    console.log(cmd + ' -> ' + JSON.stringify(r).slice(0, 200));
    await delay(4000);
  }
  console.log('files ~ ' + JSON.stringify(await scan(t0)));
  const stop = await bridge.request('debug.command', { command: 'Debug.StopPerformanceAnalysis' }, { timeoutMs: 60000 }).catch((e) => ({ error: e.code + ': ' + e.message }));
  console.log('stop -> ' + JSON.stringify(stop).slice(0, 200));
  await delay(6000);
  console.log('files after ' + JSON.stringify(await scan(t0)));
} catch (e) {
  console.log('FAIL ' + (e.code || '') + ' ' + (e.message || e));
} finally {
  await bridge.dispose();
  setTimeout(() => process.exit(0), 300);
}
