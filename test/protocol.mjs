import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createBridge, pkgRoot } from '../lib/bridge/client.js';

const here = path.dirname(fileURLToPath(import.meta.url));

function delay(ms) { return new Promise((resolve) => setTimeout(resolve, ms)); }

export async function run(check) {
  const fake = path.join(here, 'fixtures', 'fake-helper.mjs');
  const bridge = createBridge({
    config: { helperCommand: [process.execPath, fake], requestTimeoutMs: 5000 },
    logger: { warn: () => {}, info: () => {} }
  });

  try {
    const hello = await bridge.request('hello', {});
    check('协议握手', hello.protocol === 1, JSON.stringify(hello));

    const ping = await bridge.request('shell.ping', {});
    check('正常请求', ping.pong === 'fake', JSON.stringify(ping));

    let code = null;
    try { await bridge.request('fail.op', {}); } catch (error) { code = error.code; }
    check('错误帧映射为 code', code === 'FAKE_FAIL', String(code));

    let timeoutCode = null;
    try { await bridge.request('slow.op', {}, { timeoutMs: 300 }); } catch (error) { timeoutCode = error.code; }
    check('超时产生 TIMEOUT', timeoutCode === 'TIMEOUT', String(timeoutCode));

    let crashCode = null;
    try { await bridge.request('crash.op', {}); } catch (error) { crashCode = error.code; }
    check('崩溃映射为 HELPER_CRASHED', crashCode === 'HELPER_CRASHED', String(crashCode));

    await delay(300);
    const after = await bridge.request('shell.ping', {});
    check('崩溃后自动重启', after.pong === 'fake', JSON.stringify(after));
    check('记录了崩溃次数', bridge.status().crashes >= 1, String(bridge.status().crashes));

    let eventSeen = null;
    bridge.on('fake.event', (data) => { eventSeen = data; });
    await bridge.request('event.op', {});
    await delay(200);
    check('事件帧可订阅', eventSeen && eventSeen.n >= 1, JSON.stringify(eventSeen));
  } finally {
    await bridge.dispose();
  }
}
