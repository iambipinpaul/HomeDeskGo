import assert from 'node:assert/strict';
import { initialize } from '../src/UI/HomeDeskGo.UI.Web.Client/Features/RemoteDesktop/DesktopViewer.razor.js';

export function createController(t, { supported = true, denied = false, touch = false } = {}) {
    const doc = globalThis.document = new EventTarget();
    const win = globalThis.window = new EventTarget();
    win.matchMedia = query => ({ matches: touch && query === '(pointer: coarse)' });
    globalThis.location = new URL('https://portal.test/desktop/office');

    const button = new EventTarget();
    const fullscreenLabel = { textContent: 'Fullscreen' };
    button.querySelector = selector => selector === 'span' ? fullscreenLabel : null;
    const disconnect = new EventTarget();
    const form = new EventTarget();
    const sent = [];
    const frame = {
        src: 'about:blank', allow: "cross-origin-isolated; autoplay 'self'; microphone 'none'; fullscreen 'none'",
        focus() { doc.activeElement = frame; },
        contentWindow: {
            postMessage(data, origin) { sent.push({ data: structuredClone(data), origin }); }
        }
    };
    const username = { value: '', focus() { doc.activeElement = username; } };
    const password = { value: '', focus() { doc.activeElement = password; } };
    const domain = { value: '' };
    const microphone = { checked: true };
    const audio = { checked: true };
    const fields = { disabled: true };
    const status = {};
    const message = {};
    const hint = { textContent: '' };
    const elements = {
        form, fieldset: fields, iframe: frame, '.desktop-actions': {}, '.desktop-status': status,
        '.desktop-message': message, '.desktop-hint': hint, '[data-username]': username,
        '[type=password]': password, '[data-domain]': domain, '[data-microphone]': microphone,
        '[data-audio]': audio,
        '[data-fullscreen]': button, '[data-disconnect]': disconnect
    };
    form.querySelector = selector => elements[selector];
    const panel = {
        dataset: {}, isConnected: true,
        querySelector: form.querySelector,
        async requestFullscreen() {
            if (denied) throw new Error('denied');
            doc.fullscreenElement = panel;
            doc.dispatchEvent(new Event('fullscreenchange'));
        }
    };
    button.focus = () => { doc.activeElement = button; };
    button.setAttribute = (key, value) => { button[key] = value; };
    doc.fullscreenEnabled = supported;
    doc.exitFullscreen = async () => {
        doc.fullscreenElement = null;
        doc.dispatchEvent(new Event('fullscreenchange'));
    };

    const controller = initialize(panel, 'office');
    t.after(() => {
        controller.dispose();
        delete globalThis.document;
        delete globalThis.window;
        delete globalThis.location;
    });
    const sessionId = () => new URL(frame.src, location.origin).searchParams.get('session');
    return {
        doc, win, panel, button, fullscreenLabel, sent, frame, form, username, password, domain, microphone, audio,
        status, message, hint, fields, sessionId,
        dispose: controller.dispose,
        connect() {
            username.value = 'tester';
            password.value = 'synthetic-only';
            domain.value = 'example';
            const event = new Event('submit', { cancelable: true });
            form.dispatchEvent(event);
            assert.equal(event.defaultPrevented, true);
        },
        disconnect() { disconnect.dispatchEvent(new Event('click')); },
        emit(state, id = sessionId(), origin = location.origin, source = frame.contentWindow) {
            const data = { channel: 'homedeskgo-desktop', sessionId: id, state };
            win.dispatchEvent(Object.assign(new Event('message'), { origin, source, data }));
        }
    };
}
