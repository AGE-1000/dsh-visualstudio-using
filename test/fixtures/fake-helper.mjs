import readline from 'node:readline';

const rl = readline.createInterface({ input: process.stdin });
let seq = 0;
const pending = new Set();

function send(frame) {
  process.stdout.write(JSON.stringify(frame) + '\n');
}

rl.on('line', (line) => {
  if (!line.trim()) return;
  let frame;
  try { frame = JSON.parse(line); } catch { send({ id: null, ok: false, error: { code: 'PROTOCOL_MISMATCH', message: 'bad json' } }); return; }
  const id = frame.id;
  const op = frame.op;
  switch (op) {
    case 'hello':
      send({ id, ok: true, data: { protocol: 1, helperVersion: 'fake', clr: 'fake', osVersion: 'fake', arch: 'x64', elevated: false, degraded: false, pid: process.pid } });
      break;
    case 'shell.ping':
      send({ id, ok: true, data: { pong: 'fake' } });
      break;
    case 'fail.op':
      send({ id, ok: false, error: { code: 'FAKE_FAIL', message: '失败了', hint: '这是假 helper' } });
      break;
    case 'slow.op':
      setTimeout(() => send({ id, ok: true, data: { pong: 'late' } }), 3000);
      break;
    case 'crash.op':
      process.exit(7);
      break;
    case 'metrics.sample':
      send({ id, ok: true, data: { pid: frame.args && frame.args.pid || process.pid, processName: 'fake', samples: [], count: 0, intervalMs: 200, cpuAvg: 0, cpuPeak: 0, source: 'fake' } });
      break;
    case 'event.op':
      send({ event: 'fake.event', data: { n: ++seq } });
      send({ id, ok: true, data: { sent: true } });
      break;
    default:
      send({ id, ok: false, error: { code: 'UNKNOWN_OP', message: '未知操作：' + op } });
  }
});
