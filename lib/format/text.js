const MAX_ITEMS = 40;

function clip(value, max) {
  if (value === null || value === undefined) return '';
  const text = String(value);
  if (text.length <= max) return text;
  return text.slice(0, max) + '…';
}

function list(items, map, empty) {
  if (!items || items.length === 0) return [empty];
  const out = [];
  const shown = Math.min(items.length, MAX_ITEMS);
  for (let i = 0; i < shown; i++) out.push(map(items[i], i));
  if (items.length > shown) out.push('…其余 ' + (items.length - shown) + ' 项未显示');
  return out;
}

export function formatCapabilities(v) {
  if (!v) return '无数据';
  const vs = v.vs || {};
  const perf = v.perf || {};
  const os = v.os || {};
  const helper = v.helper || {};
  const lines = [];
  lines.push('helper: v' + clip(helper.version, 20) + ' 协议 ' + clip(helper.protocol, 5) + ' · CLR ' + clip(helper.clr, 20) + ' · ' + clip(os.arch, 6) + ' · 提权 ' + (v.elevation && v.elevation.self ? '是' : '否'));
  lines.push('系统: ' + clip(os.version, 60) + ' · 逻辑核 ' + clip(os.processorCount, 4));
  lines.push('Visual Studio: ' + (vs.installed ? '已安装 ' + (vs.instances || []).length + ' 个实例' : '未安装（调试能力不可用，指标仍可用）'));
  for (const line of list(vs.instances || [], (it) => '  - ' + clip(it.displayName, 60) + ' ' + clip(it.installationVersion, 20) + (it.piaPresent ? '' : ' [缺少 EnvDTE]'))) lines.push(line);
  lines.push('性能来源: OS 采样可用' + (perf.dotnetCounters ? ' · dotnet-counters 可用' : ' · dotnet-counters 不可用') + (perf.dotnetTrace ? ' · dotnet-trace 可用' : ' · dotnet-trace 不可用'));
  if (v.current) lines.push('当前实例: ' + clip(v.current.instanceId, 80) + ' · ' + clip(v.current.mode, 10));
  return lines.join('\n');
}

export function formatStatus(v) {
  if (!v) return '无数据';
  const lines = [];
  lines.push('实例数: ' + clip(v.count, 4) + (v.connected ? ' · 已连接' : ' · 未连接'));
  for (const line of list(v.instances || [], (it) => '  - ' + clip(it.versionName, 8) + ' pid=' + it.pid + ' ' + clip(it.instanceId, 60) + (it.mode ? ' [' + it.mode + ']' : '') + (it.solution ? ' ' + clip(it.solution, 80) : ''))) lines.push(line);
  return lines.join('\n');
}

export function formatConnect(v) {
  if (!v) return '无数据';
  return '已连接: ' + clip(v.instanceId, 80) + ' · VS ' + clip(v.versionName, 8) + ' · 模式 ' + clip(v.mode, 10) + (v.solution ? ' · 解决方案 ' + clip(v.solution, 100) : ' · 未打开解决方案');
}

export function formatSolution(v) {
  if (!v) return '无数据';
  const lines = [];
  if (v.solution) lines.push('解决方案: ' + clip(v.solution, 120));
  if (v.buildState) lines.push('构建: ' + clip(v.buildState, 20) + ' · 错误 ' + clip(v.buildErrors, 5) + (v.succeeded ? ' · 成功' : ''));
  for (const line of list(v.projects || [], (p) => '  - ' + clip(p.name, 60) + ' ' + clip(p.fullName, 100))) lines.push(line);
  if (v.startupProjects && v.startupProjects.length) lines.push('启动项目: ' + v.startupProjects.map((x) => clip(x, 60)).join(', '));
  return lines.join('\n') || '已完成';
}

export function formatDebug(v) {
  if (!v) return '无数据';
  const parts = ['模式: ' + clip(v.mode, 10), '原因: ' + clip(v.reason, 20)];
  if (v.function) parts.push('函数: ' + clip(v.function, 80));
  if (v.file) parts.push('位置: ' + clip(v.file, 100) + ':' + clip(v.line, 6));
  if (v.threadId) parts.push('线程: ' + v.threadId + ' ' + clip(v.threadName, 40));
  return parts.join(' · ');
}

export function formatStep(v) {
  if (!v) return '无数据';
  return '单步 ' + clip(v.kind, 20) + ' → ' + clip(v.function, 80) + ' @ ' + clip(v.file, 100) + ':' + clip(v.line, 6) + ' · ' + clip(v.elapsedMs, 8) + 'ms';
}

export function formatBreakpoints(v) {
  if (!v) return '无数据';
  const lines = [];
  if (v.added) lines.push('已添加: ' + clip(v.added.file, 100) + ':' + clip(v.added.line, 6) + (v.added.condition ? ' 条件 ' + clip(v.added.condition, 60) : ''));
  if (typeof v.removed === 'number') lines.push('已删除: ' + v.removed + ' 个');
  if (typeof v.changed === 'number') lines.push('已变更: ' + v.changed + ' 个');
  lines.push('断点共 ' + clip(v.count, 5) + ' 个');
  for (const line of list(v.breakpoints || [], (b) => '  [' + b.index + '] ' + clip(b.file, 90) + ':' + clip(b.line, 6) + (b.enabled ? '' : ' (禁用)') + (b.condition ? ' 条件:' + clip(b.condition, 40) : '') + (b.currentHits >= 0 ? ' 命中:' + b.currentHits : ''), '  （无断点）')) lines.push(line);
  return lines.join('\n');
}

export function formatStack(v) {
  if (!v) return '无数据';
  const lines = [];
  lines.push('线程 ' + clip(v.threadId, 6) + ' ' + clip(v.threadName, 40) + ' · 共 ' + clip(v.totalFrames, 5) + ' 帧');
  for (const line of list(v.frames || [], (f) => '  #' + f.index + ' ' + clip(f.function, 100) + (f.module ? ' [' + clip(f.module, 40) + ']' : ''))) lines.push(line);
  if (v.file) lines.push('当前位置: ' + clip(v.file, 100) + ':' + clip(v.line, 6) + ' (' + clip(v.lineSource, 20) + ')');
  return lines.join('\n');
}

function formatVar(item, indent) {
  const pad = new Array(indent + 1).join('  ');
  const lines = [pad + clip(item.name, 60) + ' : ' + clip(item.type, 60) + ' = ' + clip(item.value, 120)];
  if (item.children && item.children.length) {
    for (const child of item.children) lines.push(formatVar(child, indent + 1));
  }
  return lines.join('\n');
}

export function formatLocals(v) {
  if (!v) return '无数据';
  const lines = [];
  lines.push('函数: ' + clip(v.function, 80) + ' · 深度 ' + clip(v.depth, 3) + ' · 每层上限 ' + clip(v.maxChildren, 4));
  lines.push('局部变量:');
  if (!v.locals || v.locals.length === 0) lines.push('  （空）');
  else for (const item of v.locals) lines.push(formatVar(item, 1));
  if (v.arguments && v.arguments.length) {
    lines.push('参数:');
    for (const item of v.arguments) lines.push(formatVar(item, 1));
  }
  return lines.join('\n');
}

export function formatEvaluate(v) {
  if (!v) return '无数据';
  const lines = [];
  for (const r of v.results || []) {
    if (r.isValid) lines.push(clip(r.expression, 80) + ' = ' + clip(r.value, 200) + (r.type ? ' (' + clip(r.type, 60) + ')' : ''));
    else lines.push(clip(r.expression, 80) + ' → 求值失败: ' + clip(r.error, 120));
  }
  return lines.join('\n') || '无结果';
}

export function formatOutput(v) {
  if (!v) return '无数据';
  const lines = [];
  lines.push('面板: ' + clip(v.pane, 20) + ' · 已读 ' + clip(v.text ? v.text.length : 0, 8) + ' 字符 · nextOffset=' + clip(v.nextOffset, 10) + (v.reset ? ' · 面板已重置' : '') + (v.truncated ? ' · 已截断' : ''));
  lines.push(clip(v.text, 20000) || '（空）');
  return lines.join('\n');
}

export function formatMetrics(v) {
  if (!v) return '无数据';
  const lines = [];
  lines.push('进程: ' + clip(v.processName, 40) + ' pid=' + clip(v.pid, 8) + ' · 来源 ' + clip(v.source, 20) + ' · 间隔 ' + clip(v.intervalMs, 6) + 'ms');
  lines.push('CPU: 平均 ' + clip(v.cpuAvg, 8) + '% · 峰值 ' + clip(v.cpuPeak, 8) + '%（按逻辑核归一）');
  lines.push('内存: 工作集峰值 ' + clip(v.workingSetPeakMB, 10) + 'MB · 末次 ' + clip(v.workingSetLastMB, 10) + 'MB');
  for (const line of list(v.samples || [], (s, i) => '  #' + (i + 1) + ' cpu ' + clip(s.cpuPercent, 6) + '% · ws ' + clip(s.workingSetMB, 8) + 'MB · priv ' + clip(s.privateMB, 8) + 'MB · 句柄 ' + clip(s.handles, 6) + ' · 线程 ' + clip(s.threads, 4))) lines.push(line);
  if (v.warnings && v.warnings.length) lines.push('提示: ' + v.warnings.join('；'));
  return lines.join('\n');
}

export function formatProfile(v) {
  if (!v) return '无数据';
  const lines = [];
  lines.push('模式: ' + clip(v.mode, 20) + ' · 工具 ' + clip(v.tool, 20) + (v.degraded ? ' · 已降级' : ''));
  if (v.output) lines.push('产物: ' + clip(v.output, 200));
  if (v.summary) lines.push(formatMetrics(v.summary));
  if (v.warnings && v.warnings.length) lines.push('提示: ' + v.warnings.join('；'));
  return lines.join('\n');
}

export function formatAutoDebug(v) {
  if (!v) return '无数据';
  const lines = [];
  lines.push('会话 ' + clip(v.sessionId, 30) + ' · 状态 ' + clip(v.state, 12) + ' · 断点次数 ' + clip(v.breaks, 5) + '/' + clip(v.maxBreaks, 5) + (v.timedOut ? ' · 超时' : '') + (v.stoppedBy ? ' · 结束原因 ' + clip(v.stoppedBy, 20) : ''));
  if (v.tracePath) lines.push('trace: ' + clip(v.tracePath, 200));
  for (const line of list(v.hits || [], (h) => '  #' + h.seq + ' ' + clip(h.reason, 20) + ' ' + clip(h.function || '', 60) + ' ' + clip(h.file, 80) + ':' + clip(h.line, 6))) lines.push(line);
  if (v.warnings && v.warnings.length) lines.push('提示: ' + v.warnings.join('；'));
  return lines.join('\n');
}
