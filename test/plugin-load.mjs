import { apply, name, inject } from '../lib/index.js';

export async function run(check) {
  check('插件名', name === 'dsh-visualstudio-using', name);
  check('声明注入 tools', Array.isArray(inject) && inject.indexOf('tools') >= 0, JSON.stringify(inject));

  const registered = [];
  const disposers = [];
  const effects = [];
  const ctx = {
    logger: { info: () => {}, warn: () => {}, error: () => {} },
    effect(fn) { effects.push(fn); const d = fn(); return typeof d === 'function' ? d : () => {}; },
    inject(deps, cb) {
      if (deps.indexOf('tools') >= 0) {
        cb({ tools: { register(def) { registered.push(def); return () => {}; } }, logger: { info: () => {} } });
      }
      if (deps.indexOf('systemPrompt') >= 0) {
        cb({ systemPrompt: { section(text) { effects.push(text); return () => {}; } } });
      }
    }
  };

  apply(ctx, { requestTimeoutMs: 30000 });
  check('注册了 18 个工具', registered.length === 18, String(registered.length));
  check('注册的工具都有 execute', registered.every((d) => typeof d.execute === 'function'));
  check('注册的工具名以 vs_ 开头', registered.every((d) => d.name.indexOf('vs_') === 0));

  const names = registered.map((d) => d.name);
  const expect = ['vs_capabilities', 'vs_status', 'vs_connect', 'vs_solution', 'vs_debug', 'vs_step', 'vs_breakpoints', 'vs_stack', 'vs_locals', 'vs_evaluate', 'vs_output', 'vs_metrics', 'vs_profile', 'vs_auto_debug', 'vs_gpu', 'vs_hotspots', 'vs_frame_report', 'vs_profiler'];
  for (const name of expect) check('包含工具 ' + name, names.indexOf(name) >= 0);
}