import { text, optString, optNumber, optStringArray } from './shared.js';
import { formatEvaluate, formatLocals, formatStack } from '../format/text.js';

export function createInspectTools({ bridge }) {
  return [
    {
      name: 'vs_stack',
      description: '读取调用栈：当前线程（或指定 threadId）的帧列表（函数名、模块、语言、返回类型），并给出当前位置。前置条件：调试器处于断点状态。',
      parameters: {
        threadId: optNumber('指定线程 ID；省略则用当前线程'),
        maxFrames: optNumber('最多返回多少帧，默认 64'),
        frameIndex: optNumber('切换当前栈帧到该序号，用于查看上层变量')
      },
      output: {
        schema: { type: 'object', additionalProperties: true, properties: {} },
        render(args, value) { return text(formatStack(value)); }
      },
      async execute(args) {
        return bridge.request('inspect.stack', { threadId: args.threadId || 0, maxFrames: args.maxFrames || 64, frameIndex: typeof args.frameIndex === 'number' ? args.frameIndex : -1 });
      }
    },
    {
      name: 'vs_locals',
      description: '读取当前栈帧的局部变量与参数，支持对象展开。前置条件：断点状态。depth 控制递归深度（1-6），maxChildren 控制每层条数（1-200），默认 depth=3、maxChildren=50。',
      parameters: {
        depth: optNumber('对象展开深度，默认 3，最大 6'),
        maxChildren: optNumber('每层最多多少个子项，默认 50，最大 200')
      },
      output: {
        schema: { type: 'object', additionalProperties: true, properties: {} },
        render(args, value) { return text(formatLocals(value)); }
      },
      async execute(args) {
        return bridge.request('inspect.locals', { depth: args.depth || 3, maxChildren: args.maxChildren || 50 });
      }
    },
    {
      name: 'vs_evaluate',
      description: '在当前断点上求值一个或多个表达式（相当于监视窗口）。注意求值会真的执行属性 getter，默认关闭自动展开并带超时。',
      parameters: {
        expressions: optStringArray('要求值的表达式列表，例如 ["i", "list.Count"]'),
        expression: optString('单个表达式（与 expressions 二选一）'),
        timeoutMs: optNumber('求值超时毫秒，默认 1000，最大 5000')
      },
      output: {
        schema: { type: 'object', additionalProperties: true, properties: {} },
        render(args, value) { return text(formatEvaluate(value)); }
      },
      async execute(args) {
        const list = Array.isArray(args.expressions) ? args.expressions : [];
        if (list.length === 0 && !args.expression) throw new Error('INVALID_ARGUMENT: 需要 expressions 数组或 expression 字符串');
        return bridge.request('inspect.evaluate', { expressions: list, expression: args.expression, timeoutMs: args.timeoutMs || 1000 });
      }
    }
  ];
}
