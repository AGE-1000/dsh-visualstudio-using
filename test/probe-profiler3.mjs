import { createBridge } from '../lib/bridge/client.js';
const bridge = createBridge({ config: { requestTimeoutMs: 60000 }, logger: { warn: () => {}, info: () => {} } });
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
try {
  await bridge.request('hello', {});
  const conn = await bridge.request('vs.connect', { pid: 45476 }, { timeoutMs: 60000 });
  console.log('mode=' + conn.mode);
  for (const cmd of ['Debug.StartPerformanceAnalysis', 'Debug.StartPerformanceAnalysisPaused', 'Debug.LaunchProfiling', 'Debug.DiagnosticAnalysis', 'Debug.DiagnosticsHub.Relaunch', 'Debug.DiagnosticsHub.StopCollection']) {
    const r = await bridge.request('debug.command', { command: cmd }, { timeoutMs: 30000 }).catch((e) => ({ error: e.code + ': ' + e.message.slice(0, 80) }));
    console.log(cmd + ' -> ' + (r.error ? r.error : 'OK'));
    await sleep(1200);
  }
  const st = await bridge.request('debug.state', {});
  console.log('state=' + JSON.stringify(st).slice(0, 200));
} catch (e) {
  console.log('FAIL ' + (e.code || '') + ' ' + (e.message || e));
} finally { await bridge.dispose(); setTimeout(() => process.exit(0), 200); }
