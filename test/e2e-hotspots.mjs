import { spawn } from 'node:child_process';
import path from 'node:path';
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
  const projects = await bridge.request('solution.exec', { action: 'listProjects' });
  const proj = (projects.projects || []).find((p) => p.name === 'HotspotSample');
  if (proj) await bridge.request('solution.exec', { action: 'setStartupProject', project: proj.uniqueName });

  await bridge.request('debug.exec', { action: 'start' });
  let st0 = null;
  for (let i = 0; i < 60; i++) { st0 = await bridge.request('debug.state', {}); if (st0.mode === 'run' || st0.mode === 'break') break; await delay(500); }
  console.log('mode after start=' + (st0 && st0.mode));

  const hs = await bridge.request('hotspots.collect', { mode: 'debugger', samples: 25, intervalMs: 60, depth: 5 }, { timeoutMs: 300000 });
  console.log('HOTSPOTS ' + JSON.stringify(hs).slice(0, 1200));

  await bridge.request('debug.exec', { action: 'stop' });
  console.log('done');
} catch (error) {
  console.log('FAIL ' + (error.code || '') + ' ' + (error.message || String(error)));
} finally {
  await bridge.dispose();
  if (launched && launched.pid) {
    try { spawn('taskkill', ['/PID', String(launched.pid), '/T', '/F'], { stdio: 'ignore', windowsHide: true }); } catch (e) { }
  }
  setTimeout(() => process.exit(0), 300);
}