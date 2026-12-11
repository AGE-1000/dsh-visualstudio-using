import { createBridge } from './bridge/client.js';
import { createAllTools } from './tools/index.js';

export const name = 'dsh-visualstudio-using';
export const inject = ['tools'];

const GUIDE = [
  '调试本机 Visual Studio 里的程序时，用 dsh-visualstudio-using 这组工具，不要猜状态：',
  '顺序是 vs_capabilities → vs_status → vs_connect → vs_solution(open/build) → vs_breakpoints(add) → vs_debug(start)。',
  '停在断点后：vs_stack 看调用栈、vs_locals 看局部变量、vs_evaluate 求值、vs_step 单步、vs_output 读输出、vs_metrics 看 CPU/内存。',
  '批量排障用 vs_auto_debug（它自己循环命中、抓快照、出报告）。收尾用 vs_debug(action=detach) 只分离，不杀用户的进程。',
  '排查掉帧：vs_frame_report 先判断 CPU-bound 还是 GPU-bound，vs_gpu 看哪个 GPU 引擎在吃，vs_hotspots 抓栈顶热点函数。',
  '没装 Visual Studio 的机器上，只有 vs_metrics / vs_profile 可用，其余会返回 VS_NOT_INSTALLED——如实说明，不要假装调试成功。'
].join('\n');

export function apply(ctx, config) {
  const cfg = config || {};
  const bridge = createBridge({ config: cfg, logger: ctx && ctx.logger ? ctx.logger : console });

  if (typeof ctx.effect === 'function') {
    ctx.effect(() => () => { void bridge.dispose(); });
  }

  ctx.inject(['tools'], (sctx) => {
    const defs = createAllTools({ bridge: bridge, ctx: ctx, config: cfg });
    for (const def of defs) {
      ctx.effect(() => sctx.tools.register(def));
    }
    if (typeof sctx.logger === 'object' && sctx.logger && typeof sctx.logger.info === 'function') {
      sctx.logger.info('dsh-visualstudio-using: 已注册 ' + defs.length + ' 个工具');
    }
  });

  // 提示词段落：静态文本，不随请求变化，避免反复失效上下文缓存
  ctx.inject(['systemPrompt'], (sctx) => {
    if (!sctx.systemPrompt || typeof sctx.systemPrompt.section !== 'function') return;
    sctx.systemPrompt.section({ name: 'dsh-visualstudio-using', order: 60, text: GUIDE });
  });
}