import { spawn, execFile } from 'node:child_process';
import { existsSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { ToolError, toolError } from '../errors.js';

const here = path.dirname(fileURLToPath(import.meta.url));
export const pkgRoot = path.resolve(here, '..', '..');
export const PROTOCOL = 1;

const BUILD_TIMEOUT_MS = 240000;
const HANDSHAKE_TIMEOUT_MS = 25000;
const STDERR_TAIL = 200;

function runOnce(exe, args, timeoutMs) {
  return new Promise((resolve) => {
    execFile(exe, args, { timeout: timeoutMs, windowsHide: true, maxBuffer: 16 * 1024 * 1024 }, (error, stdout, stderr) => {
      resolve({ ok: !error, code: error && error.code, stdout: stdout || '', stderr: stderr || '' });
    });
  });
}

/**
 * 单例桥：一个 helper 子进程、NDJSON 帧、请求超时、崩溃重启。
 * 任何工具都只通过 request() 访问 Visual Studio。
 */
export function createBridge(options) {
  const config = (options && options.config) || {};
  const logger = (options && options.logger) || {};
  const state = {
    child: null,
    seq: 0,
    pending: new Map(),
    listeners: new Map(),
    stderr: [],
    hello: null,
    booting: null,
    disposed: false,
    crashes: 0,
    fallback: false,
    degraded: false,
    buildError: null
  };

  function log(level, message) {
    const fn = logger[level];
    if (typeof fn === 'function') fn.call(logger, '[dsh-visualstudio-using] ' + message);
  }

  function helperExe() {
    if (config.helperPath && String(config.helperPath).length > 0) return String(config.helperPath);
    return path.join(pkgRoot, 'helper', 'bin', 'VsBridge.exe');
  }
  function fallbackScript() { return path.join(pkgRoot, 'helper', 'fallback', 'bridge.ps1'); }
  function buildScript() { return path.join(pkgRoot, 'helper', 'build-helper.ps1'); }

  function tail(list, n) { return list.slice(Math.max(0, list.length - n)).join('\n'); }

  async function buildHelper() {
    const script = buildScript();
    if (!existsSync(script)) throw toolError('HELPER_BUILD_FAILED', '找不到编译脚本 helper/build-helper.ps1', '重新安装插件包');
    log('warn', 'helper 不存在，开始用 csc 编译（首次约 10-30 秒）');
    let result = await runOnce('powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', script], BUILD_TIMEOUT_MS);
    if (!result.ok || !existsSync(helperExe())) {
      result = await runOnce('pwsh.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', script], BUILD_TIMEOUT_MS);
    }
    if (!result.ok || !existsSync(helperExe())) {
      state.buildError = result;
      throw toolError(
        'HELPER_BUILD_FAILED',
        'helper 编译失败（csc 退出码 ' + String(result.code) + '）',
        '确认本机安装了 Visual Studio（提供 EnvDTE 与 Microsoft.VisualStudio.Interop）以及 .NET Framework 4.8；构建日志见 details',
        (result.stdout + result.stderr).split('\n').slice(-25).join('\n')
      );
    }
    log('info', 'helper 编译完成：' + helperExe());
  }

  function onLine(line) {
    let frame;
    try {
      frame = JSON.parse(line);
    } catch (error) {
      log('warn', 'helper 输出了非 JSON 行：' + line.slice(0, 200));
      return;
    }
    if (frame && frame.id !== undefined && frame.id !== null && state.pending.has(frame.id)) {
      const entry = state.pending.get(frame.id);
      state.pending.delete(frame.id);
      clearTimeout(entry.timer);
      if (frame.ok) entry.resolve(frame.data === undefined ? {} : frame.data);
      else {
        const err = frame.error || {};
        entry.reject(toolError(err.code || 'INTERNAL_ERROR', err.message || '未知错误', err.hint));
      }
      return;
    }
    if (frame && typeof frame.event === 'string') {
      const handlers = state.listeners.get(frame.event);
      if (handlers) for (const fn of Array.from(handlers)) { try { fn(frame.data); } catch (error) { log('warn', '事件处理失败：' + error.message); } }
      return;
    }
    log('warn', '无法归属的帧：' + line.slice(0, 200));
  }

  function failAllPending(code, message, hint) {
    for (const [, entry] of state.pending) {
      clearTimeout(entry.timer);
      entry.reject(toolError(code, message, hint));
    }
    state.pending.clear();
  }

  function spawnChild() {
    const exe = helperExe();
    const custom = Array.isArray(config.helperCommand) && config.helperCommand.length > 0 ? config.helperCommand : null;
    let cmd;
    let args;
    if (custom) {
      cmd = custom[0];
      args = custom.slice(1);
      state.fallback = false;
    } else if (!existsSync(exe)) {
      state.fallback = true;
      state.degraded = true;
      cmd = 'powershell.exe';
      args = ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-STA', '-File', fallbackScript()];
    } else {
      state.fallback = false;
      cmd = exe;
      args = [];
    }

    const proc = spawn(cmd, args, { stdio: ['pipe', 'pipe', 'pipe'], windowsHide: true });
    state.child = proc;
    let buffer = '';

    proc.stdout.on('data', (chunk) => {
      buffer += chunk.toString('utf8');
      let idx;
      while ((idx = buffer.indexOf('\n')) !== -1) {
        const line = buffer.slice(0, idx).replace(/\r$/, '').trim();
        buffer = buffer.slice(idx + 1);
        if (line.length > 0) onLine(line);
      }
    });
    proc.stderr.on('data', (chunk) => {
      const text = chunk.toString('utf8');
      for (const raw of text.split('\n')) {
        const line = raw.trim();
        if (!line) continue;
        state.stderr.push(line);
        while (state.stderr.length > STDERR_TAIL) state.stderr.shift();
      }
    });
    proc.on('error', (error) => {
      log('warn', 'helper 启动失败：' + error.message);
      if (state.child === proc) state.child = null;
      failAllPending('HELPER_CRASHED', 'helper 无法启动：' + error.message, '检查 helper 路径与权限');
    });
    proc.on('exit', (code, signal) => {
      if (state.child !== proc) return;
      state.child = null;
      state.hello = null;
      state.crashes += 1;
      const hint = tail(state.stderr, 10);
      log('warn', 'helper 退出 code=' + String(code) + ' signal=' + String(signal));
      failAllPending('HELPER_CRASHED', 'helper 进程退出（code=' + String(code) + '）', hint || '查看 stderr 尾部');
    });
    proc.stdin.on('error', () => { /* 管道关闭由 exit 统一处理 */ });
  }

  function send(frame) {
    if (!state.child || !state.child.stdin.writable) return false;
    try {
      state.child.stdin.write(JSON.stringify(frame) + '\n');
      return true;
    } catch (error) {
      log('warn', '写 helper 失败：' + error.message);
      return false;
    }
  }

  function rawRequest(op, args, timeoutMs) {
    const id = ++state.seq;
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        state.pending.delete(id);
        send({ id: id, op: 'cancel', args: { id: id } });
        reject(toolError('TIMEOUT', '请求 ' + op + ' 超过 ' + timeoutMs + 'ms 未返回', 'VS 可能卡在模态对话框或正在构建；可重试或先 vs_status 检查'));
      }, timeoutMs);
      state.pending.set(id, { resolve: resolve, reject: reject, timer: timer });
      if (!send({ id: id, op: op, args: args || {} })) {
        state.pending.delete(id);
        clearTimeout(timer);
        reject(toolError('HELPER_CRASHED', 'helper 管道不可写', '重新调用即可自动重启 helper'));
      }
    });
  }

  async function handshake() {
    const info = await rawRequest('hello', {}, HANDSHAKE_TIMEOUT_MS);
    if (!info || info.protocol !== PROTOCOL) {
      throw toolError('PROTOCOL_MISMATCH', 'helper 协议版本不匹配（期望 ' + PROTOCOL + '，实际 ' + String(info && info.protocol) + '）', '重新安装插件包或删除 helper/bin 后重试');
    }
    return info;
  }

  async function ensure() {
    if (state.disposed) throw toolError('HELPER_CRASHED', '桥已关闭', '重新加载插件');
    if (state.child && state.hello) return state.hello;
    if (state.booting) return state.booting;
    state.booting = (async () => {
      const custom = Array.isArray(config.helperCommand) && config.helperCommand.length > 0;
      if (!custom && !existsSync(helperExe()) && !state.fallback) {
        await buildHelper();
      }
      if (!existsSync(helperExe()) && !existsSync(fallbackScript())) {
        throw toolError('HELPER_BUILD_FAILED', '既没有 helper 可执行文件，也没有兜底脚本', '重新安装插件包');
      }
      spawnChild();
      state.hello = await handshake();
      return state.hello;
    })();
    try {
      return await state.booting;
    } finally {
      state.booting = null;
    }
  }

  function timeoutFor(op, opts) {
    if (opts && typeof opts.timeoutMs === 'number') return opts.timeoutMs;
    if (op === 'solution.exec' || op === 'profile.start') return Math.max(120000, config.requestTimeoutMs || 0);
    if (op === 'vs.capabilities' || op === 'vs.status') return 60000;
    if (op === 'autodebug.start') return 45000;
    return config.requestTimeoutMs || 30000;
  }

  async function request(op, args, opts) {
    await ensure();
    return rawRequest(op, args, timeoutFor(op, opts));
  }

  function on(event, handler) {
    if (!state.listeners.has(event)) state.listeners.set(event, new Set());
    state.listeners.get(event).add(handler);
    return () => { const set = state.listeners.get(event); if (set) set.delete(handler); };
  }

  function status() {
    return {
      running: !!state.child,
      connected: !!state.hello,
      hello: state.hello,
      fallback: state.fallback,
      degraded: state.degraded,
      crashes: state.crashes,
      stderrTail: state.stderr.slice(-20)
    };
  }

  async function dispose() {
    state.disposed = true;
    failAllPending('HELPER_CRASHED', '插件正在关闭', null);
    const proc = state.child;
    state.child = null;
    state.hello = null;
    if (proc) {
      try { proc.stdin.end(); } catch (error) { /* ignore */ }
      try { proc.kill(); } catch (error) { /* ignore */ }
    }
    state.listeners.clear();
  }

  return { request: request, on: on, status: status, dispose: dispose, ensure: ensure, helperPath: helperExe };
}

export function isToolError(error) { return error instanceof ToolError; }
