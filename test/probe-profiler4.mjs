import { createBridge } from '../lib/bridge/client.js';
const bridge = createBridge({ config: { requestTimeoutMs: 60000 }, logger: { warn: (m) => console.log('WARN ' + m), info: () => {} } });
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const show = (label, v) => console.log(label + ' ' + JSON.stringify(v).slice(0, 420));
try {
  await bridge.request('hello', {});
  const c = await bridge.request('vs.connect', { pid: 45476 }, { timeoutMs: 45000 });
  console.log('connected mode=' + c.mode);
  show('status0', await bridge.request('profiler.status', {}, { timeoutMs: 30000 }));
  const start = await bridge.request('profiler.start', {}, { timeoutMs: 60000 }).catch((e) => ({ error: e.code + ': ' + e.message }));
  show('start', start);
  await sleep(6000);
  show('status1', await bridge.request('profiler.status', {}, { timeoutMs: 30000 }));
  const stop = await bridge.request('profiler.stop', {}, { timeoutMs: 60000 }).catch((e) => ({ error: e.code + ': ' + e.message }));
  show('stop', stop);
  show('list', await bridge.request('profiler.list', { limit: 3 }, { timeoutMs: 30000 }));
} catch (e) { console.log('FAIL ' + (e.code || '') + ' ' + (e.message || e)); }
finally { await bridge.dispose(); setTimeout(() => process.exit(0), 200); }
