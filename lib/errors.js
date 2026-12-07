export class ToolError extends Error {
  constructor(code, message, hint, details) {
    super(message);
    this.name = 'ToolError';
    this.code = code;
    this.hint = hint || null;
    this.details = details || null;
  }
  toString() {
    const hint = this.hint ? ' — ' + this.hint : '';
    return this.code + ': ' + this.message + hint;
  }
}

export function toolError(code, message, hint, details) {
  return new ToolError(code, message, hint, details);
}

/** 把任意异常收敛成带 code 的 ToolError，保证模型读到的是稳定错误码。 */
export function normalizeError(error, op) {
  if (error instanceof ToolError) return error;
  const message = error && error.message ? error.message : String(error);
  const code = error && error.code && typeof error.code === 'string' ? error.code : 'INTERNAL_ERROR';
  return new ToolError(code, '调用 ' + op + ' 失败：' + message, '查看 DSH 日志中的 vsbridge stderr 尾部');
}

export const ERROR_CODES = {
  VS_NOT_INSTALLED: '本机没有安装 Visual Studio，调试相关能力不可用',
  VS_NOT_RUNNING: '没有正在运行的 Visual Studio 实例',
  VS_NOT_CONNECTED: '尚未连接到实例',
  AMBIGUOUS_INSTANCE: '存在多个实例，需要指定',
  INSTANCE_NOT_FOUND: '指定的实例不存在',
  NO_SOLUTION: '没有打开解决方案',
  NOT_BREAKING: '当前不在断点状态',
  BREAKPOINT_INVALID: '断点位置无效',
  EVAL_FAILED: '表达式求值失败',
  ELEVATION_MISMATCH: 'DSH 与 VS 的权限级别不一致',
  REMOTE_UNSUPPORTED: '不支持跨机器调试',
  NO_INTERACTIVE_SESSION: '没有交互式桌面会话',
  HELPER_BUILD_FAILED: 'helper 编译失败',
  HELPER_CRASHED: 'helper 进程异常退出',
  PROTOCOL_MISMATCH: '协议版本不匹配',
  CAPABILITY_UNAVAILABLE: '本机缺少该能力',
  TIMEOUT: '请求超时',
  PROCESS_NOT_FOUND: '找不到目标进程',
  PROCESS_EXITED: '目标进程已退出',
  INVALID_ARGUMENT: '参数不合法',
  UNKNOWN_OP: '未知操作'
};
