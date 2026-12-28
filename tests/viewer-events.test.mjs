import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import vm from 'node:vm';

const source = await readFile(new URL('../src/UI/HomeDeskGo.UI.Web/wwwroot/remote-desktop/viewer.js', import.meta.url), 'utf8');

function createViewer({ isolated = true, throwDuringStartup = false, screen, AudioContext } = {}) {
    const location = new URL('https://portal.test/remote-desktop/viewer.html?session=one');
    const reports = [];
    const diagnostics = [];
    const handlers = new Map();
    const socket = new Map();
    const canvas = Object.assign(new EventTarget(), { focus() {}, style: { setProperty() {} } });
    const parent = { postMessage: (data, origin) => reports.push({ ...data, origin }) };
    const starts = [];
    const options = { pcId: 'office', username: 'tester', password: 'synthetic only', domain: 'example' };
    let runtime;
    const context = vm.createContext({
        URL, URLSearchParams, location, parent, screen, AudioContext, crossOriginIsolated: isolated,
        MutationObserver: class { observe() {} },
        document: { getElementById: () => canvas },
        window: { addEventListener: (name, handler) => handlers.set(name, handler) },
        console: new Proxy({}, { get: () => (...args) => diagnostics.push(args) }),
        createFreeRDP: async settings => {
            runtime = settings;
            return {
                websocket: { on: (name, handler) => socket.set(name, handler) },
                FS: { mkdirTree() {}, writeFile() {} },
                callMain(args) {
                    starts.push([...args]);
                    if (throwDuringStartup) throw new Error(options.password);
                }
            };
        }
    });
    vm.runInContext(source, context, { filename: 'viewer.js' });
    return {
        reports, diagnostics, socket, parent, starts, options, handlers, canvas,
        get runtime() { return runtime; },
        async connect(origin = location.origin, source = parent, sessionId = 'one') {
            handlers.get('message')({
                origin, source,
                data: { channel: 'homedeskgo-desktop', sessionId, action: 'connect', options }
            });
            await new Promise(setImmediate);
        }
    };
}

for (const type of ['keydown', 'pointerdown']) {
    test(`first ${type} after connection dismisses the hint once without forwarding input`, async () => {
        const h = createViewer();
        await h.connect();
        h.canvas.dispatchEvent(new Event(type));
        h.runtime.print('[gdi_init_ex]: Remote framebuffer format');
        const input = Object.assign(new Event(type, { cancelable: true }), { key: 'private', clientX: 42 });
        assert.ok(h.canvas.dispatchEvent(input));
        h.canvas.dispatchEvent(new Event('keydown'));
        h.canvas.dispatchEvent(new Event('pointerdown'));
        assert.deepEqual(h.reports.map(r => r.state), ['Ready', 'Connected', 'Interacted']);
        assert.deepEqual(Object.keys(h.reports.at(-1)).sort(), ['channel', 'origin', 'sessionId', 'state']);
        assert.equal(h.starts.length, 1);
    });
}

test('the viewer accepts a single command from the matching same-origin parent', async () => {
    const h = createViewer();
    await h.connect('https://unrelated.test');
    await h.connect(undefined, {});
    await h.connect(undefined, undefined, 'old');
    assert.equal(h.runtime, undefined);
    await h.connect();
    await h.connect();
    assert.equal(h.starts.length, 1);
    assert.equal(h.options.password, '');
    assert.equal(h.runtime.websocket.url, 'wss://portal.test/api/rdp/ws?pcId=office');
    assert.equal(h.runtime.websocket.subprotocol, 'binary');
    const args = h.starts[0];
    assert.ok(args.includes('/p:synthetic only'));
    assert.ok(args.includes('/d:example'));
    assert.ok(args.includes('/size:1280x720'));
    assert.ok(args.includes('/cert:tofu'));
    assert.ok(args.includes('/sec:rdp:off'));
    assert.ok(args.includes('-auto-reconnect'));
    assert.ok(!args.includes('/cert:ignore'));
    assert.ok(!args.includes('/microphone'));
});

test('microphone requests use a same-origin worklet and a failed capture releases tracks without leaking diagnostics', async () => {
    const h = createViewer();
    h.options.microphone = true;
    await h.connect();
    assert.ok(h.starts[0].includes('/microphone'));
    assert.equal(h.runtime.freerdpAudin.workletUrl, 'https://portal.test/vendor/freerdp/audin-worklet.js');
    let stopped = false;
    h.runtime.freerdpAudin[1] = { stream: { getTracks: () => [{ stop() { stopped = true; } }] } };
    h.runtime.printErr('[audin] microphone capture failed: synthetic device name');
    assert.ok(stopped);
    h.runtime.print('[gdi_init_ex]: Remote framebuffer format');
    assert.deepEqual(h.reports.map(r => r.state), ['Ready', 'MicrophoneUnavailable', 'Connected']);
    assert.doesNotMatch(JSON.stringify(h.reports), /synthetic/);
});

test('teardown cancels pending microphone permission and releases active tracks without freeing WASM buffers', async () => {
    for (const close of [h => h.handlers.get('pagehide')(), h => h.socket.get('close')()]) {
        const h = createViewer();
        h.options.microphone = true;
        await h.connect();
        const pending = { stopped: false, stream: null, stop: () => assert.fail('FreeRDP owns the buffer') };
        let released = false;
        h.runtime.freerdpAudin[1] = pending;
        h.runtime.freerdpAudin[2] = { stream: { getTracks: () => [{ stop() { released = true; } }] } };
        close(h);
        assert.equal(pending.stopped, true);
        assert.equal(released, true);
    }
});

test('the desktop fits the screen aspect at connection time and bounds the framebuffer size', async () => {
    for (const [width, height, size] of [[1440, 900, '1440x900'], [3840, 2160, '1920x1080'],
        [2560, 1600, '1920x1200'], [1080, 1920, '1080x1920']]) {
        const h = createViewer({ screen: { width, height } });
        await h.connect();
        assert.ok(h.starts[0].includes('/size:' + size), size);
    }
});

test('a missing isolation boundary prevents startup and discards credentials', async () => {
    const h = createViewer({ isolated: false });
    await h.connect();
    assert.equal(h.options.password, '');
    assert.equal(h.runtime, undefined);
    assert.equal(h.reports.at(-1).state, 'Error');
});

test('an exception during startup cannot echo the password to the parent or console', async () => {
    const h = createViewer({ throwDuringStartup: true });
    await h.connect();
    assert.equal(h.options.password, '');
    assert.equal(h.reports.at(-1).state, 'Error');
    assert.doesNotMatch(JSON.stringify(h.reports), /synthetic only/);
    assert.equal(h.diagnostics.length, 0);
});

test('connection and failed Windows login report fixed states without raw diagnostics', async () => {
    const h = createViewer();
    await h.connect();
    h.runtime.print('[gdi_init_ex]: Remote framebuffer format PIXEL_FORMAT_BGRA32');
    h.runtime.printErr('ERRCONNECT_LOGON_FAILURE /p:"synthetic only" /gp:gateway-only-secret /u:tester');
    assert.deepEqual(h.reports.map(report => report.state), ['Ready', 'Connected', 'Error']);
    assert.ok(h.reports.every(report => report.origin === 'https://portal.test'));
    assert.doesNotMatch(JSON.stringify(h.reports), /synthetic|gateway-only-secret|tester|ERRCONNECT/);
    assert.equal(h.diagnostics.length, 0);
});

for (const [password, method, line, state] of [
    ['Remote', 'print', '[gdi_init_ex]: Remote framebuffer format PIXEL_FORMAT_BGRA32', 'Connected'],
    ['ERRCONNECT_', 'printErr', 'ERRCONNECT_LOGON_FAILURE', 'Error']
]) {
    test(`a password matching the ${state} marker stays private without hiding the event`, async () => {
        const h = createViewer();
        h.options.password = password;
        await h.connect();
        h.runtime[method](line);
        assert.deepEqual(h.reports.map(report => report.state), ['Ready', state]);
        assert.ok(!JSON.stringify(h.reports).includes(password));
        assert.equal(h.diagnostics.length, 0);
    });
}

for (const signal of ['pressed, disconnecting RDP session', 'treat this as a user logoff',
    'ERRINFO_LOGOFF_BY_USER', 'ERRINFO_RPC_INITIATED_DISCONNECT', 'ERRINFO_RPC_INITIATED_LOGOFF']) {
    test(`shutdown without onExit is reported once for ${signal}`, async () => {
        const h = createViewer();
        await h.connect();
        h.runtime.print('[gdi_init_ex]: Remote framebuffer format PIXEL_FORMAT_BGRA32');
        h.runtime.printErr(signal);
        assert.deepEqual(h.reports.map(report => report.state), ['Ready', 'Connected', 'Disconnected']);
        h.runtime.onExit(0);
        assert.equal(h.reports.length, 3, 'late runtime exit must not report a second disconnect');
    });
}

test('pre-login socket failure and post-login socket close end the viewer', async () => {
    const first = createViewer();
    await first.connect();
    first.socket.get('error')();
    first.socket.get('close')();
    assert.deepEqual(first.reports.map(report => report.state), ['Ready', 'Error']);
    const second = createViewer();
    await second.connect();
    second.runtime.print('[gdi_init_ex]: Remote framebuffer format PIXEL_FORMAT_BGRA32');
    second.socket.get('close')();
    assert.equal(second.reports.at(-1).state, 'Disconnected');
});

test('remote playback resumes on a gesture and closes when the desktop ends', async () => {
    class AudioContext {
        state = 'suspended';
        attempts = 0;
        async resume() {
            if (++this.attempts === 1) throw new Error('autoplay blocked');
            this.state = 'running';
        }
        async close() { this.state = 'closed'; }
    }
    const h = createViewer({ AudioContext });
    h.options.audio = true;
    await h.connect();
    assert.ok(h.starts[0].includes('/sound'));
    assert.ok(!h.starts[0].includes('/audio-mode:2'));
    assert.ok(!h.starts[0].includes('/microphone'));
    const audio = h.runtime.freerdpAudioContext;
    assert.equal(audio.state, 'suspended');
    h.handlers.get('pointerdown')();
    assert.equal(audio.state, 'running');
    h.socket.get('close')();
    assert.equal(audio.state, 'closed');
});

test('opting out of playback does not open an audio context or disable microphone input', async () => {
    const h = createViewer({ AudioContext: class {} });
    h.options.microphone = true;
    h.options.audio = false;
    await h.connect();
    assert.equal(h.runtime.freerdpAudioContext, undefined);
    assert.ok(h.starts[0].includes('/audio-mode:2'));
    assert.ok(h.starts[0].includes('/microphone'));
});

test('missing browser playback support leaves the session usable', async () => {
    const h = createViewer();
    h.options.audio = true;
    await h.connect();
    assert.ok(h.starts[0].includes('/audio-mode:2'));
    h.runtime.print('[gdi_init_ex]: Remote framebuffer format');
    assert.deepEqual(h.reports.map(r => r.state), ['Ready', 'AudioUnavailable', 'Connected']);
});
