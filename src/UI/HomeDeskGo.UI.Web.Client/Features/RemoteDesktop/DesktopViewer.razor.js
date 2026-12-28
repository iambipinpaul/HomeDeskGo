const CHANNEL = 'homedeskgo-desktop';

// Keep the desktop independent of Blazor circuit recovery. Only a user submit starts a session.
export function initialize(panel, pcId) {
    const form = panel.querySelector('form');
    const fields = form.querySelector('fieldset');
    const username = form.querySelector('[data-username]');
    const password = form.querySelector('[type=password]');
    const domain = form.querySelector('[data-domain]');
    const audio = form.querySelector('[data-audio]');
    const microphone = form.querySelector('[data-microphone]');
    const frame = panel.querySelector('iframe');
    const defaultPermissions = frame.allow;
    const status = panel.querySelector('.desktop-status');
    const message = panel.querySelector('.desktop-message');
    const hint = panel.querySelector('.desktop-hint');
    const actions = panel.querySelector('.desktop-actions');
    const fullscreen = panel.querySelector('[data-fullscreen]');
    const fullscreenLabel = fullscreen.querySelector('span');
    const disconnect = panel.querySelector('[data-disconnect]');
    const events = new AbortController();
    const { signal } = events;
    let sessionId;
    let fullscreenOwner;
    let fullscreenActive = false;
    let pending;
    let timeout;
    const mediaWarnings = new Set();

    function inputHint() {
        const enableAudio = audio.checked && !mediaWarnings.has('AudioUnavailable');
        if (window.matchMedia('(pointer: coarse)').matches) {
            return enableAudio ? 'Tap the desktop to enable audio and interact.' : 'Tap the desktop to interact.';
        }
        return enableAudio
            ? 'Click the desktop to enable audio and use your keyboard and mouse.'
            : 'Click the desktop to use your keyboard and mouse.';
    }

    function mediaMessage() {
        const messages = [];
        if (mediaWarnings.has('AudioUnavailable')) messages.push('Audio playback is unavailable in this browser.');
        if (mediaWarnings.has('MicrophoneUnavailable')) {
            messages.push('Microphone unavailable. Check browser permissions and reconnect to try again.');
        }
        return messages.join(' ');
    }

    function show(state, text) {
        panel.dataset.state = state;
        status.textContent = state;
        message.textContent = text;
        fields.disabled = form.hidden = !!sessionId;
        actions.hidden = frame.hidden = !sessionId;
    }

    function clearCredentialFields() {
        username.value = '';
        password.value = '';
        domain.value = '';
    }

    function discardPendingCredentials() {
        if (pending) pending.password = '';
        pending = undefined;
    }

    function finish(state, text) {
        sessionId = undefined;
        fullscreenOwner = undefined;
        clearTimeout(timeout);
        discardPendingCredentials();
        clearCredentialFields();
        mediaWarnings.clear();
        hint.textContent = '';
        frame.allow = defaultPermissions;
        // Navigating away discards the WASM filesystem, workers and WebSocket.
        frame.src = 'about:blank';
        if (document.fullscreenElement === panel) {
            void document.exitFullscreen().catch(() => {});
        }
        show(state, text);
        if (panel.isConnected && !signal.aborted) username.focus();
    }

    form.addEventListener('submit', event => {
        event.preventDefault();
        if (sessionId) return;
        sessionId = crypto.randomUUID();
        pending = {
            pcId, username: username.value, password: password.value, domain: domain.value,
            microphone: microphone.checked, audio: audio.checked
        };
        if (microphone.checked) {
            frame.allow = defaultPermissions.replace("microphone 'none'", "microphone 'self'");
        }
        clearCredentialFields();
        show('Connecting', 'Opening your desktop…');
        frame.src = `/remote-desktop/viewer.html?session=${sessionId}`;
        timeout = setTimeout(() => finish('Error', 'The connection timed out. Try again.'), 60000);
    }, { signal });

    window.addEventListener('message', event => {
        if (!sessionId || event.origin !== location.origin || event.source !== frame.contentWindow ||
            event.data?.channel !== CHANNEL || event.data.sessionId !== sessionId) return;

        switch (event.data.state) {
            case 'Ready':
                if (!pending) return;
                try {
                    frame.contentWindow.postMessage({ channel: CHANNEL, sessionId, action: 'connect', options: pending }, location.origin);
                } catch {
                    finish('Error', 'The viewer could not start. Try again.');
                } finally {
                    discardPendingCredentials();
                }
                break;
            case 'Connected':
                if (pending) return;
                clearTimeout(timeout);
                show('Connected', mediaMessage());
                hint.textContent = inputHint();
                break;
            case 'Interacted':
                hint.textContent = '';
                break;
            case 'ShowControls':
                if (document.fullscreenElement === panel) fullscreen.focus();
                break;
            case 'AudioUnavailable':
            case 'MicrophoneUnavailable':
                mediaWarnings.add(event.data.state);
                if (panel.dataset.state === 'Connected') {
                    message.textContent = mediaMessage();
                    if (hint.textContent) hint.textContent = inputHint();
                }
                break;
            case 'Error':
                finish('Error', 'Could not connect. Check your Windows credentials and your portal session, then try again.');
                break;
            case 'Disconnected':
                finish('Disconnected', 'The remote session ended.');
                break;
        }
    }, { signal });

    disconnect.addEventListener('click', () => finish('Disconnected', 'Session disconnected.'), { signal });
    fullscreen.disabled = !document.fullscreenEnabled || typeof panel.requestFullscreen !== 'function';
    if (fullscreen.disabled) fullscreen.title = 'Fullscreen is unavailable in this browser.';
    fullscreen.addEventListener('click', async () => {
        const owner = sessionId;
        if (!owner) return;
        try {
            // Fullscreen requires the original user gesture, even when Blazor is disconnected.
            if (document.fullscreenElement === panel) {
                await document.exitFullscreen();
                return;
            }
            fullscreenOwner = owner;
            await panel.requestFullscreen();
            // Honor only the current session's outstanding intent. A later session
            // may have entered and left fullscreen before this request completes.
            if (!fullscreenOwner && document.fullscreenElement === panel) {
                await document.exitFullscreen();
            }
        } catch {
            if (owner !== sessionId) return;
            if (document.fullscreenElement !== panel) fullscreenOwner = undefined;
            message.textContent = 'Fullscreen could not be changed. Check browser permissions.';
        }
    }, { signal });

    document.addEventListener('fullscreenchange', () => {
        const active = document.fullscreenElement === panel;
        if (active === fullscreenActive || (active && !fullscreenOwner)) return;
        fullscreenActive = active;
        fullscreenLabel.textContent = active ? 'Exit fullscreen' : 'Fullscreen';
        fullscreen.setAttribute('aria-pressed', String(active));
        if (active) frame.focus();
        else {
            if (sessionId && fullscreenOwner === sessionId) fullscreen.focus();
            fullscreenOwner = undefined;
        }
    }, { signal });

    function dispose() {
        events.abort();
        finish('Disconnected', 'Session disconnected.');
        fields.disabled = true;
    }

    window.addEventListener('pagehide', () => finish('Disconnected', 'Session disconnected.'), { signal });
    fields.disabled = false;
    return { dispose };
}
