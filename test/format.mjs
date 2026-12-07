import { formatCapabilities, formatStack, formatLocals, formatMetrics, formatBreakpoints, formatDebug } from '../lib/format/text.js';

export async function run(check) {
  const caps = formatCapabilities({
    helper: { version: '0.1.0', protocol: 1, clr: '4.0', degraded: false },
    os: { version: 'Windows 11', arch: 'x64', processorCount: 16 },
    elevation: { self: false },
    vs: { installed: true, instances: [{ displayName: 'Visual Studio Professional 2022', installationVersion: '17.14', piaPresent: true }], latestDevenv: 'x' },
    perf: { os: true, dotnetCounters: false, dotnetTrace: false }
  });
  check('能力渲染包含版本', caps.indexOf('Visual Studio Professional 2022') >= 0, caps.slice(0, 120));

  const stack = formatStack({ threadId: 1, threadName: 'Main', totalFrames: 3, frames: [{ index: 0, function: 'A.Main', module: 'A.exe' }, { index: 1, function: 'B.Run' }], file: 'C:\\a.cs', line: 7, lineSource: 'breakpointLastHit' });
  check('栈渲染含帧', stack.indexOf('#0 A.Main') >= 0 && stack.indexOf('C:\\a.cs:7') >= 0, stack.slice(0, 120));

  const locals = formatLocals({ function: 'Main', depth: 2, maxChildren: 5, locals: [{ name: 'i', type: 'int', value: '3', children: [{ name: 'x', type: 'int', value: '1' }] }], arguments: [] });
  check('局部变量渲染', locals.indexOf('i : int = 3') >= 0 && locals.indexOf('x : int = 1') >= 0, locals.slice(0, 160));

  const metrics = formatMetrics({ pid: 42, processName: 'app', source: 'os', intervalMs: 500, cpuAvg: 12.5, cpuPeak: 30, workingSetPeakMB: 128, workingSetLastMB: 120, samples: [{ cpuPercent: 12.5, workingSetMB: 128, privateMB: 60, handles: 300, threads: 12 }] });
  check('指标渲染', metrics.indexOf('pid=42') >= 0 && metrics.indexOf('30%') >= 0, metrics.slice(0, 160));

  const bps = formatBreakpoints({ count: 1, breakpoints: [{ index: 0, file: 'C:\\a.cs', line: 9, enabled: true, condition: 'i == 5', currentHits: 2 }] });
  check('断点渲染', bps.indexOf('C:\\a.cs:9') >= 0 && bps.indexOf('命中:2') >= 0, bps.slice(0, 160));

  const dbg = formatDebug({ mode: 'break', reason: 'breakpoint', function: 'Main', file: 'C:\\a.cs', line: 9 });
  check('调试状态渲染', dbg.indexOf('break') >= 0 && dbg.indexOf('Main') >= 0, dbg);
}
