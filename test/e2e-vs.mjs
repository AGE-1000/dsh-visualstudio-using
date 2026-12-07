import { spawn } from 'node:child_process';
import { readFile, writeFile } from 'node:fs/promises';
import path from 'node:path';
import { createBridge } from '../lib/bridge/client.js';

const args = process.argv.slice(2);
function argOf(name, fallback) {
  const i = args.indexOf('--' + name);
  return i >= 0 && args[i + 1] ? args[i + 1] : fallback;
}
const sln = path.resolve(argOf('sln', 'samples/ConsoleSample/ConsoleSample.sln'));
const processName = path.basename(sln, '.sln');
const shouldLaunch = args.indexOf('--launch') >= 0;
const devenv = argOf('devenv', 'C:\\Program Files\\Microsoft Visual Studio\\2022\\Preview\\Common7\\IDE\\devenv.exe');
const steps = [];
let failed = 0;

function step(name, ok, detail) {
  if (!ok) failed += 1;
  steps.push({ name, ok, detail: detail || null });
  console.log((ok ? 'PASS  ' : 'FAIL  ') + name + (detail ? ' — ' + detail : ''));
}
function delay(ms) { return new Promise((r) => setTimeout(r, ms)); }

const source = await readFile(path.join(path.dirname(sln), 'Program.cs'), 'utf8');
const lines = source.split(/\r?\n/);
const bpLine = lines.findIndex((l) => l.indexOf('total = Add(total, i);') >= 0) + 1;
if (bpLine <= 0) { console.error('样例源码里找不到断点行'); process.exit(2); }

const bridge = createBridge({ config: { requestTimeoutMs: 60000 }, logger: { warn: (m) => console.log('WARN ' + m), info: () => {} } });
let launched = null;
let report = { sln, bpLine, startedAt: new Date().toISOString(), steps };

try {
  const hello = await bridge.request('hello', {});
  step('helper 握手', hello.protocol === 1, 'pid=' + hello.pid + ' clr=' + hello.clr);

  const caps = await bridge.request('vs.capabilities', {});
  step('能力探测: VS 已安装', !!(caps.vs && caps.vs.installed), caps.vs && caps.vs.instances && caps.vs.instances[0] ? caps.vs.instances[0].displayName + ' ' + caps.vs.instances[0].installationVersion : '');

  async function findInstance() {
    const status = await bridge.request('vs.status', {});
    for (const it of status.instances || []) {
      try {
        const conn = await bridge.request('vs.connect', { instanceId: it.instanceId }, { timeoutMs: 30000 });
        if (conn.solution && path.resolve(conn.solution).toLowerCase() === sln.toLowerCase()) return conn;
      } catch (error) {
        step('连接实例失败', false, it.instanceId + ' ' + error.code);
      }
    }
    return null;
  }

  let instance = await findInstance();
  if (!instance && shouldLaunch) {
    launched = spawn(devenv, [sln], { detached: true, stdio: 'ignore' });
    launched.unref();
    step('启动独立 VS 实例', true, 'pid=' + launched.pid);
    for (let i = 0; i < 60 && !instance; i++) {
      await delay(3000);
      instance = await findInstance();
    }
  }
  if (!instance) {
    step('找到目标实例', false, '未找到打开示例解决方案的 VS 实例');
    throw new Error('no instance');
  }
  step('找到目标实例', true, instance.instanceId + ' mode=' + instance.mode);

  const build = await bridge.request('solution.exec', { action: 'build', configuration: 'Debug', wait: true }, { timeoutMs: 180000 });
  step('构建解决方案', build.buildErrors === 0, 'errors=' + build.buildErrors + ' state=' + build.buildState);

  await bridge.request('breakpoint.exec', { action: 'clear' });
  const added = await bridge.request('breakpoint.exec', { action: 'add', file: path.join(path.dirname(sln), 'Program.cs'), line: bpLine, condition: 'i == 3' });
  step('添加条件断点', !!(added.added && added.added.line === bpLine), 'line=' + (added.added && added.added.line) + ' cond=' + (added.added && added.added.condition));

  try {
    const projects = await bridge.request('solution.exec', { action: 'listProjects' });
    const proj = (projects.projects || []).find((p) => p.name === processName);
    if (proj) {
      await bridge.request('solution.exec', { action: 'setStartupProject', project: proj.uniqueName });
      step('设置启动项目', true, proj.name);
    }
  } catch (error) { step('设置启动项目', false, error.code + ' ' + error.message); }

  await bridge.request('debug.exec', { action: 'start' });
  let state = null;
  for (let i = 0; i < 300; i++) {
    state = await bridge.request('debug.state', {});
    if (state.mode === 'break') break;
    if (state.mode === 'design' && i > 20) break;
    await delay(200);
  }
  step('调试停在断点', state && state.mode === 'break', state ? 'mode=' + state.mode + ' reason=' + state.reason : 'no state');

  const stack = await bridge.request('inspect.stack', { maxFrames: 10 });
  step('读取调用栈', stack.frames && stack.frames.length >= 1, (stack.frames && stack.frames[0] ? stack.frames[0].function : '') + ' total=' + stack.totalFrames);

  const locals = await bridge.request('inspect.locals', { depth: 2, maxChildren: 20 });
  const localNames = (locals.locals || []).map((x) => x.name);
  step('读取局部变量', localNames.indexOf('i') >= 0 && localNames.indexOf('total') >= 0, localNames.join(','));

  const ev = await bridge.request('inspect.evaluate', { expressions: ['i', 'total', 'i == 3'] });
  const iValue = (ev.results || []).find((r) => r.expression === 'i');
  step('表达式求值 i == 3', !!iValue && iValue.value === '3', JSON.stringify((ev.results || []).map((r) => r.expression + '=' + r.value)));

  let out = null;
  try {
    out = await bridge.request('output.read', { pane: 'Debug', maxBytes: 5000 });
    step('读取输出面板(Debug)', typeof out.text === 'string', 'chars=' + (out.text ? out.text.length : 0));
  } catch (error) {
    out = await bridge.request('output.read', { pane: 'Build', maxBytes: 5000 });
    step('读取输出面板(Build 回退)', typeof out.text === 'string', 'code=' + error.code + ' pane=' + out.pane + ' chars=' + (out.text ? out.text.length : 0));
  }

  const procs = await bridge.request('vs.status', {});
  let pid = 0;
  try {
    const p = await bridge.request('metrics.sample', { processName: processName, intervalMs: 300, samples: 3 }, { timeoutMs: 60000 });
    pid = p.pid;
    step('采集 CPU/内存', p.count === 3 && typeof p.cpuPeak === 'number', 'pid=' + p.pid + ' cpuPeak=' + p.cpuPeak + '% ws=' + p.workingSetLastMB + 'MB');
    report.metrics = { pid: p.pid, cpuAvg: p.cpuAvg, cpuPeak: p.cpuPeak, workingSetMB: p.workingSetLastMB };
  } catch (error) {
    step('采集 CPU/内存', false, error.code + ' ' + error.message + ' (instances=' + (procs.instances || []).length + ')');
  }

  const before = state ? state.line : 0;
  const stepped = await bridge.request('debug.step', { kind: 'over' });
  const stepOk = stepped.mode === 'break' ? !!stepped.function : stepped.mode === 'run';
  step('步过 (step over)', stepOk, 'mode=' + stepped.mode + ' line=' + stepped.line + ' func=' + stepped.function);

  for (let i = 0; i < 30; i++) {
    const s2 = await bridge.request('debug.state', {});
    if (s2.mode === 'break' || s2.mode === 'design') break;
    await delay(200);
  }
  const bpList = await bridge.request('breakpoint.exec', { action: 'list' });
  const hit = (bpList.breakpoints || [])[0];
  step('断点命中计数', !!hit && hit.currentHits >= 1, 'hits=' + (hit ? hit.currentHits : 'n/a'));

  if (args.indexOf('--autodebug') >= 0) {
    await bridge.request('breakpoint.exec', { action: 'clear' });
    await bridge.request('breakpoint.exec', { action: 'add', file: path.join(path.dirname(sln), 'Program.cs'), line: bpLine });
    const ad = await bridge.request('autodebug.start', { maxBreaks: 3, maxDurationMs: 30000, start: true, watches: ['i'] }, { timeoutMs: 45000 });
    let st = ad;
    const deadline = Date.now() + 35000;
    while (Date.now() < deadline) {
      await delay(500);
      st = await bridge.request('autodebug.status', {});
      if (st.state === 'done' || st.state === 'idle') break;
    }
    step('自动调试收敛', st.state === 'done', 'state=' + st.state + ' stoppedBy=' + st.stoppedBy + ' breaks=' + st.breaks);
    step('自动调试产生命中快照', (st.hits || []).length >= 1, 'hits=' + (st.hits || []).length + ' trace=' + (st.tracePath || ''));
    report.autoDebug = { state: st.state, breaks: st.breaks, hits: (st.hits || []).length, tracePath: st.tracePath };
  }

  const stopped = await bridge.request('debug.exec', { action: 'stop' });
  step('停止调试（不杀进程）', stopped.mode === 'design' || stopped.mode === 'run', 'mode=' + stopped.mode);

  report.verified = true;
} catch (error) {
  step('端到端流程', false, (error && error.code ? error.code + ': ' : '') + (error && error.message ? error.message : String(error)));
  report.verified = false;
} finally {
  try { await bridge.dispose(); } catch (error) { /* ignore */ }
  report.finishedAt = new Date().toISOString();
  report.failed = failed;
  await writeFile(path.resolve('test/e2e-report.json'), JSON.stringify(report, null, 2) + '\n', 'utf8');
  console.log('\n结果: ' + (steps.length - failed) + '/' + steps.length + ' 通过；报告写入 test/e2e-report.json');
  if (launched && launched.pid) {
    try { spawn('taskkill', ['/PID', String(launched.pid), '/T', '/F'], { stdio: 'ignore', windowsHide: true }); } catch (error) { /* ignore */ }
  }
  process.exit(failed > 0 ? 1 : 0);
}