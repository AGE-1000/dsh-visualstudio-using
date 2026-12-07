import { text, optString, optNumber, optBoolean } from './shared.js';
import { formatBreakpoints } from '../format/text.js';

export function createBreakpointTools({ bridge }) {
  return [
    {
      name: 'vs_breakpoints',
      description: '断点管理：list、add（file+line 或 function，可带 condition 与命中次数）、remove（index 或 file+line）、enable/disable、clear。返回断点列表与实际命中次数。',
      parameters: {
        action: { type: 'string', enum: ['list', 'add', 'remove', 'enable', 'disable', 'clear'], description: '断点动作' },
        file: optString('源文件绝对路径'),
        line: optNumber('断点行号（1 起）'),
        function: optString('按函数名下断点（与 file+line 二选一）'),
        condition: optString('条件表达式，例如 i == 5'),
        conditionType: { type: 'string', enum: ['true', 'changed'], description: '条件类型：true=条件为真时中断，changed=值变化时中断' },
        hitCount: optNumber('命中次数阈值，0 表示不限'),
        hitCountType: { type: 'string', enum: ['equal', 'greaterOrEqual', 'multiple'], description: '命中次数比较方式' },
        index: optNumber('remove/enable/disable 时的断点序号（list 返回的 index）')
      },
      output: {
        schema: { type: 'object', additionalProperties: true, properties: {} },
        render(args, value) { return text(formatBreakpoints(value)); }
      },
      async execute(args) {
        if (!args.action) throw new Error('INVALID_ARGUMENT: 缺少 action');
        if (args.action === 'add' && !(args.file && args.line) && !args.function) {
          throw new Error('INVALID_ARGUMENT: add 需要 file+line 或 function');
        }
        return bridge.request('breakpoint.exec', {
          action: args.action,
          file: args.file,
          line: args.line || 0,
          function: args.function,
          condition: args.condition,
          conditionType: args.conditionType || 'true',
          hitCount: args.hitCount || 0,
          hitCountType: args.hitCountType || 'equal',
          index: typeof args.index === 'number' ? args.index : -1
        });
      }
    }
  ];
}
