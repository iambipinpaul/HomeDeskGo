// One same-origin iframe owns one FreeRDP runtime and its temporary certificate store.
const channel = 'homedeskgo-desktop';
const sessionId = new URLSearchParams(location.search).get('session');
const canvas = document.getElementById('canvas');
let started = false;
let connected = false;
let terminal = false;
let microphone;
let playback;

function resumePlayback() {
    // Browsers may require an interaction inside the iframe before playing audio.
    if (playback?.state === 'suspended') playback.resume().catch(() => {});
}

function startPlayback() {
    try {
        playback = new AudioContext({ latencyHint: 'interactive' });
    } catch {
        report('AudioUnavailable');
        return;
    }
    resumePlayback();
    for (const event of ['pointerdown', 'touchend', 'keydown']) {
        window.addEventListener(event, resumePlayback, { capture: true });
    }
}

function stopMicrophone() {
    // Cancel pending permission requests too. FreeRDP's stop() owns the WASM buffers.
    for (const capture of Object.values(microphone ?? {})) {
        if (!capture || typeof capture !== 'object') continue;
        capture.stopped = true;
        capture.stream?.getTracks().forEach(track => track.stop());
    }
}

// Pick one fixed desktop for the current display. Changing fullscreen only scales it.
function desktopSize() {
    const { width, height } = globalThis.screen ?? {};
    if (!width || !height) return [1280, 720];
    const longest = Math.max(width, height);
    const scale = Math.min(1920, Math.max(1280, longest)) / longest;
    const pixels = value => Math.max(480, Math.round(value * scale / 2) * 2);
    return [pixels(width), pixels(height)];
}

// The server can negotiate a different resolution. Fit the actual canvas rectangle
// so SDL receives pointer events in the same coordinates as the visible image.
new MutationObserver(() => {
    if (canvas.width > 1 && canvas.height > 1) canvas.style.setProperty('--aspect', canvas.width / canvas.height);
}).observe(canvas, { attributes: true, attributeFilter: ['width', 'height'] });

function stopMedia() {
    stopMicrophone();
    if (playback) {
        playback.close().catch(() => {});
        playback = undefined;
    }
}

function report(state) {
    if (terminal) return;
    terminal = state === 'Error' || state === 'Disconnected';
    if (terminal) stopMedia();
    parent.postMessage({ channel, sessionId, state }, location.origin);
}

// Startup focuses the canvas automatically. Only actual input dismisses the hint.
function reportInteraction() {
    if (!connected) return;
    canvas.removeEventListener('pointerdown', reportInteraction, { capture: true });
    canvas.removeEventListener('keydown', reportInteraction, { capture: true });
    report('Interacted');
}

function onClientLog(value) {
    // Only forward fixed states. FreeRDP diagnostics can include command-line credentials.
    const line = String(value).replace(/\u001b\[[0-9;]*m/g, '');
    if (microphone && line.startsWith('[audin] microphone capture failed:')) {
        stopMicrophone();
        report('MicrophoneUnavailable');
    } else if (!connected && /\[gdi_init_ex\]: Remote framebuffer format/.test(line)) {
        connected = true;
        report('Connected');
    } else if (/ERRCONNECT_|freerdp_connect.*failed|The connection failed/.test(line)) {
        report('Error');
    } else if (/ERRINFO_LOGOFF_BY_|ERRINFO_RPC_INITIATED_(DISCONNECT|LOGOFF)|pressed, disconnecting RDP session|treat this as a user logoff/.test(line)) {
        report('Disconnected');
    }
}

async function start(options) {
    const args = [];
    try {
        if (!crossOriginIsolated || location.protocol !== 'https:') {
            report('Error');
            return;
        }
        const relay = new URL('/api/rdp/ws', location.origin);
        relay.protocol = 'wss:';
        relay.searchParams.set('pcId', options.pcId);
        const runtimeOptions = {
            canvas,
            noInitialRun: true,
            locateFile: name => new URL(`../vendor/freerdp/${name}`, location.href).href,
            websocket: { url: relay.href, subprotocol: 'binary' },
            preRun: [() => {
                runtimeOptions.ENV.SDL_EMSCRIPTEN_KEYBOARD_ELEMENT = '#canvas';
                runtimeOptions.ENV.XDG_CONFIG_HOME = '/config';
            }],
            print: onClientLog,
            printErr: onClientLog,
            onExit: code => report(code === 0 || connected ? 'Disconnected' : 'Error'),
            onAbort: () => report('Error')
        };
        if (options.audio === true) {
            startPlayback();
            runtimeOptions.freerdpAudioContext = playback;
        }
        if (options.microphone === true) {
            microphone = { workletUrl: runtimeOptions.locateFile('audin-worklet.js') };
            runtimeOptions.freerdpAudin = microphone;
        }
        const runtime = await globalThis.createFreeRDP(runtimeOptions);
        // The pinned browser build can lose its socket without invoking onExit.
        runtime.websocket.on('close', () => report(connected ? 'Disconnected' : 'Error'));
        runtime.websocket.on('error', () => report('Error'));
        runtime.FS.mkdirTree('/config/freerdp');
        runtime.FS.writeFile('/config/freerdp/sdl-freerdp.json', JSON.stringify({
            SDL_KeyModMask: ['KMOD_RALT', 'KMOD_RSHIFT']
        }));

        const [width, height] = desktopSize();
        canvas.style.setProperty('--aspect', width / height);
        // The WebSocket relay selects the real host. Never allow legacy unencrypted RDP.
        args.push('/v:desktop.invalid', `/u:${options.username}`, `/p:${options.password}`,
            `/size:${width}x${height}`, '/bpp:32', '/gfx', '/sec:rdp:off', '/cert:tofu', '/log-level:INFO',
            '-auto-reconnect', '-clipboard', playback ? '/sound' : '/audio-mode:2', '-grab-keyboard');
        if (options.domain) args.push(`/d:${options.domain}`);
        if (microphone) args.push('/microphone');
        runtime.callMain(args);
        canvas.focus();
    } catch {
        report('Error');
    } finally {
        options.password = '';
        args.fill('');
    }
}

window.addEventListener('pagehide', stopMedia);
// SDL takes Tab for the remote PC. Reserve the RDP connection bar shortcut in fullscreen.
window.addEventListener('keydown', event => {
    if (event.code !== 'Home' || !event.ctrlKey || !event.altKey || !window.frameElement?.closest(':fullscreen')) return;
    event.preventDefault();
    event.stopPropagation();
    report('ShowControls');
}, { capture: true });
canvas.addEventListener('contextmenu', event => event.preventDefault());
canvas.addEventListener('pointerdown', reportInteraction, { capture: true });
canvas.addEventListener('keydown', reportInteraction, { capture: true });
canvas.addEventListener('mousedown', () => canvas.focus());
window.addEventListener('message', event => {
    if (started || !sessionId || event.origin !== location.origin || event.source !== parent ||
        event.data?.channel !== channel || event.data.sessionId !== sessionId || event.data.action !== 'connect') return;
    started = true;
    void start(event.data.options);
});
report('Ready');
