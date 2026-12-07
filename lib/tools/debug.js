import { text, optString, optNumber } from './shared.js';
import { formatDebug, formatStep } from '../format/text.js';

export function createDebugTools({ bridge }) {
  return [
    {
      name: 'vs_debug',
      description: '控制调试会话：start（启动调试）、continue、break（暂停）、stop、detach（只分离不杀进程）、restart、state（只读当前状态）。返回操作后的模式、中断原因与位置。',
      parameters: {
        action: { type: 'string', enum: ['start', 'continue', 'break', 'stop', 'detach', 'restart', 'state'], description: '调试动作' }
      },
      output: {
        schema: { type: 'object', additionalProperties: true, properties: {} },
        render(args, value) { return text(formatDebug(value)); }
      },
      async execute(args) {
        if (!args.action) throw new Error('INVALID_ARGUMENT: 缺少 action');
        return bridge.request('debug.exec', { action: args.action });
      }
    },
    {
      name: 'vs_step',
      description: '单步执行：into（步入）、over（步过）、out（步出）、runToCursor（运行到光标，可传 file+line）、setNextStatement（设置下一条语句）。前置条件：调试器处于断点状态。',
      parameters: {
        kind: { type: 'string', enum: ['into', 'over', 'out', 'runToCursor', 'setNextStatement'], description: '单步方式' },
        file: optString('runToCursor 时的绝对路径'),
        line: optNumber('runToCursor 时的行号')
      },
      output: {
        schema: { type: 'object', additionalProperties: true, properties: {} },
        render(args, value) { return text(formatStep(value)); }
      },
      async execute(args) {
        if (!args.kind) throw new Error('INVALID_ARGUMENT: 缺少 kind（into/over/out/runToCursor/setNextStatement）');
        return bridge.request('debug.step', { kind: args.kind, file: args.file, line: args.line || 0 });
      }
    }
  ];
}
