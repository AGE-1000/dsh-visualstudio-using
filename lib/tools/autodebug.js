import { text, optString, optNumber, optBoolean, optStringArray } from './shared.js';
import { formatAutoDebug } from '../format/text.js';

function delay(ms) { return new Promise((resolve) => setTimeout(resolve, ms)); }

export function createAutoDebugTools({ bridge }) {
  return [
    {
      name: 'vs_auto_debug',
      description: '自动调试：启动/继续调试，循环等待断点命中，每次命中抓快照（栈+局部变量+监视表达式+输出），按 maxBreaks 与 maxDurationMs 收敛，产出报告与 JSONL 轨迹。waitMs 大于 0 时阻塞等待结束并直接返回报告。',
      parameters: {
        action: { type: 'string', enum: ['start', 'status', 'cancel'], description: 'start 启动，status 查询，cancel 取消' },
        maxBreaks: optNumber('最多命中几次后停止，默认 20'),
        maxDurationMs: optNumber('总预算毫秒，默认 120000'),
        watches: optStringArray('每次命中都要求值的表达式，例如 ["i", "state"]'),
        start: optBoolean('启动时若处于设计模式是否自动开始调试，默认 true'),
        tracePath: optString('JSONL 轨迹路径；省略则写到系统临时目录'),
        waitMs: optNumber('等待结束的毫秒数，0 表示不等待而立刻返回会话 id')
      },
      output: {
        schema: { type: 'object', additionalProperties: true, properties: {} },
        render(args, value) { return text(formatAutoDebug(value)); }
      },
      async execute(args) {
        const action = args.action || 'start';
        if (action === 'status') return bridge.request('autodebug.status', {});
        if (action === 'cancel') return bridge.request('autodebug.cancel', {});
        const started = await bridge.request('autodebug.start', {
          maxBreaks: args.maxBreaks || 20,
          maxDurationMs: args.maxDurationMs || 120000,
          watches: Array.isArray(args.watches) ? args.watches : [],
          start: args.start !== false,
          tracePath: args.tracePath
        });
        const waitMs = typeof args.waitMs === 'number' ? args.waitMs : 0;
        if (waitMs <= 0) return started;
        const deadline = Date.now() + waitMs;
        let last = started;
        while (Date.now() < deadline) {
          await delay(400);
          last = await bridge.request('autodebug.status', {});
          if (last.state === 'done' || last.state === 'idle') break;
        }
        return last;
      }
    }
  ];
}
