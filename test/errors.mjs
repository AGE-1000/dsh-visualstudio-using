import { createBridge } from '../lib/bridge/client.js';

function delay(ms) { return new Promise((r) => setTimeout(r, ms)); }
const results = [];
function step(name, ok, detail) {
  results.push({ name, ok, detail: detail || null });
  console.log((ok ? 'PASS  ' : 'FAIL  ') + name + (detail ? ' — ' + detail : ''));
}

const bridge = createBridge({ config: { requestTimeoutMs: 30000 }, logger: { warn: () => {}, info: () => {} } });
let code = null;

try {
  await bridge.request('hello', {});

  // 1) 未连接就调用
  code = null;
  try { await bridge.request('inspect.stack', {}); } catch (e) { code = e.code; }
  step('VS_NOT_CONNECTED（未连接读栈）', code === 'VS_NOT_CONNECTED', String(code));

  // 2) 不存在的实例
  code = null;
  try { await bridge.request('vs.connect', { instanceId: '!VisualStudio.DTE.17.0:999999' }); } catch (e) { code = e.code; }
  step('INSTANCE_NOT_FOUND（假实例）', code === 'INSTANCE_NOT_FOUND', String(code));

  // 3) 不存在的进程
  code = null;
  try { await bridge.request('metrics.sample', { pid: 999999, intervalMs: 200, samples: 1 }); } catch (e) { code = e.code; }
  step('PROCESS_NOT_FOUND（假 PID）', code === 'PROCESS_NOT_FOUND', String(code));

  // 4) 真进程指标可用（不依赖 VS）
  const m = await bridge.request('metrics.sample', { processName: 'explorer', intervalMs: 200, samples: 1 });
  step('指标采集（explorer）', typeof m.cpuPeak === 'number' && m.source === 'os', 'cpuPeak=' + m.cpuPeak);

  // 5) 连一个真实例，测面板/断点/非断点态
  const status = await bridge.request('vs.status', {});
  const instances = status.instances || [];
  if (instances.length === 0) {
    step('实例相关错误路径', true, '本机当前没有运行中的 VS，跳过');
  } else {
    let connected = null;
    for (const it of instances) {
      try { connected = await bridge.request('vs.connect', { instanceId: it.instanceId }, { timeoutMs: 30000 }); break; } catch (e) { /* next */ }
    }
    step('连接真实例', !!connected, connected ? connected.instanceId : 'none');

    code = null;
    let paneResult = null;
    try { paneResult = await bridge.request('output.read', { pane: 'NoSuchPaneXyz', maxBytes: 1000 }); } catch (e) { code = e.code; }
    if (code) step('PANE_NOT_FOUND（假面板）', code === 'PANE_NOT_FOUND', String(code));
    else step('面板回退（假面板→常规）', paneResult && (paneResult.fallback === true || paneResult.pane !== 'NoSuchPaneXyz'), 'pane=' + (paneResult && paneResult.pane) + ' fallback=' + (paneResult && paneResult.fallback));

    code = null;
    try { await bridge.request('breakpoint.exec', { action: 'add', file: 'C:\\definitely\\missing\\file.cs', line: 1 }); } catch (e) { code = e.code; }
    step('BREAKPOINT_INVALID（假文件）', code === 'BREAKPOINT_INVALID', String(code));

    code = null;
    try { await bridge.request('inspect.locals', { depth: 1, maxChildren: 5 }); } catch (e) { code = e.code; }
    step('NOT_BREAKING 或正常返回（设计模式读局部变量）', code === 'NOT_BREAKING' || code === null, String(code));

    code = null;
    try { await bridge.request('inspect.evaluate', { expressions: ['1+1'] }); } catch (e) { code = e.code; }
    step('设计模式求值不崩', code === null, String(code));
  }
} catch (error) {
  step('错误路径测试', false, (error && error.code) + ': ' + (error && error.message));
} finally {
  await bridge.dispose();
  await delay(100);
  const failed = results.filter((r) => !r.ok).length;
  console.log('\n结果: ' + (results.length - failed) + '/' + results.length + ' 通过');
  process.exit(failed > 0 ? 1 : 0);
}