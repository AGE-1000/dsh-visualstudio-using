import { spawn } from 'node:child_process';
import path from 'node:path';
import { createBridge } from '../lib/bridge/client.js';

const sln = path.resolve('samples/HotspotSample/HotspotSample.sln');
const devenv = 'C:\\Program Files\\Microsoft Visual Studio\\2022\\Preview\\Common7\\IDE\\devenv.exe';
const bridge = createBridge({ config: { requestTimeoutMs: 90000 }, logger: { warn: (m) => console.log('WARN ' + m), info: () => {} } });
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
let launched = null;
let failed = 0;
function step(name, ok, detail) { if (!ok) failed++; console.log((ok ? 'PASS  ' : 'FAIL  ') + name + (detail ? ' — ' + detail : '')); }

async function findInstance() {
  for (let attempt = 0; attempt < 3; attempt++) {
    try {
      const st = await bridge.request('vs.status', {}, { timeoutMs: 45000 });
      for (const it of st.instances || []) {
        try {
          const c = await bridge.request('vs.connect', { instanceId: it.instanceId }, { timeoutMs: 30000 });
          if (c.solution && path.resolve(c.solution).toLowerCase() === sln.toLowerCase()) return c;
        } catch (e) { }
      }
      return null;
    } catch (e) { await sleep(2000); }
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
    for (let i = 0; i < 40 && !inst; i++) { await sleep(3000); inst = await findInstance(); }
  }
  step('连接实例', !!inst, inst ? inst.instanceId : 'none');
  if (!inst) throw new Error('no instance');

  const build = await bridge.request('solution.exec', { action: 'build', wait: true }, { timeoutMs: 180000 });
  step('构建解决方案', build.buildErrors === 0, 'errors=' + build.buildErrors);
  const projects = await bridge.request('solution.exec', { action: 'listProjects' });
  const proj = (projects.projects || []).find((p) => p.name === 'HotspotSample');
  if (proj) await bridge.request('solution.exec', { action: 'setStartupProject', project: proj.uniqueName });

  const before = await bridge.request('profiler.status', {}, { timeoutMs: 30000 });
  console.log('baseline latest=' + (before.latest && before.latest.name));

  const started = await bridge.request('profiler.start', {}, { timeoutMs: 90000 });
  step('启动性能探查器', !!(started.session && started.session.name), started.session ? started.session.name : JSON.stringify(started).slice(0, 120));

  await sleep(8000);
  const during = await bridge.request('profiler.status', {}, { timeoutMs: 30000 });
  step('采集进行中', during.running === true, 'elapsed=' + during.elapsedSec + 's data=' + ((during.dataDir && during.dataDir.bytes) || 0) + 'B');

  const stopped = await bridge.request('profiler.stop', {}, { timeoutMs: 90000 });
  step('停止并落盘', !!stopped.session && !!stopped.dataDir && stopped.dataDir.files > 0, 'session=' + (stopped.session && stopped.session.name) + ' dataFiles=' + (stopped.dataDir && stopped.dataDir.files) + ' bytes=' + (stopped.dataDir && stopped.dataDir.bytes));

  const listed = await bridge.request('profiler.list', { limit: 5 }, { timeoutMs: 30000 });
  step('会话可枚举', listed.count > 0, 'count=' + listed.count + ' dir=' + listed.dir);
} catch (error) {
  step('性能探查器流程', false, (error.code || '') + ' ' + (error.message || String(error)));
} finally {
  await bridge.dispose();
  if (launched && launched.pid) { try { spawn('taskkill', ['/PID', String(launched.pid), '/T', '/F'], { stdio: 'ignore', windowsHide: true }); } catch (e) { } }
  console.log('\n结果: ' + (failed === 0 ? '通过' : failed + ' 项失败'));
  setTimeout(() => process.exit(failed ? 1 : 0), 300);
}
