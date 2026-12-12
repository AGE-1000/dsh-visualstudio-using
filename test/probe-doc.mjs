import { createBridge } from '../lib/bridge/client.js';
const bridge = createBridge({ config: { requestTimeoutMs: 45000 }, logger: { warn: () => {}, info: () => {} } });
try {
  await bridge.request('hello', {});
  const c = await bridge.request('vs.connect', { pid: 45476 }, { timeoutMs: 45000 });
  const st = await bridge.request('debug.state', {});
  console.log('active_doc=' + JSON.stringify(st));
} catch (e) { console.log('FAIL ' + (e.code || '') + ' ' + (e.message || e)); }
finally { await bridge.dispose(); setTimeout(() => process.exit(0), 200); }
