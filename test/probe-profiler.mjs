import { spawn } from 'node:child_process';
import path from 'node:path';
import { readdir, stat } from 'node:fs/promises';
import { createBridge } from '../lib/bridge/client.js';

const sln = path.resolve('samples/HotspotSample/HotspotSample.sln');
const devenv = 'C:\\Program Files\\Microsoft Visual Studio\\2022\\Preview\\Common7\\IDE\\devenv.exe';
const bridge = createBridge({ config: { requestTimeoutMs: 60000 }, logger: { warn: (m) => console.log('WARN ' + m), info: () => {} } });
const delay = (ms) => new Promise((r) => setTimeout(r, ms));
let launched = null;

async function findInstance() {
  const st = await bridge.request('vs.status', {});
  for (const it of st.instances || []) {
    try {
      const c = await bridge.request('vs.connect', { instanceId: it.instanceId }, { timeoutMs: 30000 });
      if (c.solution && path.resolve(c.solution).toLowerCase() === sln.toLowerCase()) return c;
    } catch (e) { }
  }
  return null;
}
async function newDiagsessions(since) {
  const dirs = [process.env.TEMP, process.env.LOCALAPPDATA + '\\Temp', path.join(process.env.USERPROFILE, 'Documents'), path.join(process.env.USERPROFILE, 'Documents', 'Visual Studio 2022')];
  const found = [];
  for (const d of dirs) {
    try {
      const entries = await readdir(d, { withFileTypes: true });
      for (const e of entries) {
        if (!e.isFile || !e.name.toLowerCase().endsWith('.diagsession')) continue;
        const full = path.join(d, e.name);
        const s = await stat(full);
        if (s.mtimeMs >= since) found.push(full + ' (' + s.size + 'B)');
      }
    } catch (err) { }
  }
  return found;
}

try {
  await bridge.request('hello', {});
  let inst = await findInstance();
  if (!inst) {
    launched = spawn(devenv, [sln], { detached: true, stdio: 'ignore' });
    launched.unref();
    console.log('launched VS pid=' + launched.pid);
    for (let i = 0; i < 40 && !inst; i++) { await delay(3000); inst = await findInstance(); }
  }
  if (!inst) { console.log('FAIL no instance'); process.exit(1); }
  console.log('connected ' + inst.instanceId);

  const build = await bridge.request('solution.exec', { action: 'build', wait: true }, { timeoutMs: 180000 });
  console.log('build errors=' + build.buildErrors);

  const t0 = Date.now() - 2000;
  const start = await bridge.request('debug.command', { command: 'Debug.DiagnosticsHub.Launch' }, { timeoutMs: 60000 });
  console.log('launch -> ' + JSON.stringify(start).slice(0, 200));
  await delay(3000);
  const afterLaunch = await newDiagsessions(t0);
  console.log('files after launch: ' + JSON.stringify(afterLaunch));

  const t1 = Date.now() - 1000;
  const started = await bridge.request('debug.command', { command: 'Debug.StartPerformanceAnalysis' }, { timeoutMs: 60000 }).catch((e) => ({ error: e.code + ' ' + e.message }));
  console.log('startAnalysis -> ' + JSON.stringify(started).slice(0, 300));
  await delay(6000);
  const during = await newDiagsessions(t1);
  console.log('files during: ' + JSON.stringify(during));

  const stopped = await bridge.request('debug.command', { command: 'Debug.StopPerformanceAnalysis' }, { timeoutMs: 60000 }).catch((e) => ({ error: e.code + ' ' + e.message }));
  console.log('stopAnalysis -> ' + JSON.stringify(stopped).slice(0, 300));
  await delay(5000);
  const after = await newDiagsessions(t1);
  console.log('files after stop: ' + JSON.stringify(after));
} catch (error) {
  console.log('FAIL ' + (error.code || '') + ' ' + (error.message || String(error)));
} finally {
  await bridge.dispose();
  if (launched && launched.pid) { try { spawn('taskkill', ['/PID', String(launched.pid), '/T', '/F'], { stdio: 'ignore', windowsHide: true }); } catch (e) { } }
  setTimeout(() => process.exit(0), 300);
}
