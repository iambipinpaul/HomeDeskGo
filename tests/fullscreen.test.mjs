import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createController } from './desktop-harness.mjs';

test('fullscreen is entered directly on click and exited by the same control', t => {
    const h = createController(t);
    h.connect();
    assert.equal(h.button.disabled, false);
    h.button.dispatchEvent(new Event('click'));
    assert.equal(h.doc.fullscreenElement, h.panel);
    assert.equal(h.doc.activeElement, h.frame);
    assert.equal(h.fullscreenLabel.textContent, 'Exit fullscreen');
    assert.equal(h.button['aria-pressed'], 'true');
    h.button.dispatchEvent(new Event('click'));
    assert.equal(h.doc.fullscreenElement, null);
    assert.equal(h.fullscreenLabel.textContent, 'Fullscreen');
    assert.equal(h.button['aria-pressed'], 'false');
    assert.equal(h.doc.activeElement, h.button);
});

test('native fullscreen exit restores focus and disconnect leaves fullscreen', async t => {
    const h = createController(t);
    h.connect();
    h.button.dispatchEvent(new Event('click'));
    await h.doc.exitFullscreen();
    assert.equal(h.doc.activeElement, h.button);
    assert.equal(h.button['aria-pressed'], 'false');
    h.button.dispatchEvent(new Event('click'));
    h.disconnect();
    assert.equal(h.doc.fullscreenElement, null);
    assert.equal(h.doc.activeElement, h.username);
});

test('fullscreen denial preserves the active desktop', async t => {
    const h = createController(t, { denied: true });
    h.connect();
    // The initial accessible state comes from the Razor markup.
    h.button.setAttribute('aria-pressed', 'false');
    const src = h.frame.src;
    h.button.dispatchEvent(new Event('click'));
    await new Promise(setImmediate);
    assert.match(h.message.textContent, /Fullscreen could not be changed/);
    assert.equal(h.frame.src, src);
    assert.equal(h.fullscreenLabel.textContent, 'Fullscreen');
    assert.equal(h.button['aria-pressed'], 'false');
});

test('unavailable fullscreen has an explanation', t => {
    const h = createController(t, { supported: false });
    assert.equal(h.button.disabled, true);
    assert.match(h.button.title, /unavailable/);
});

test('disposal removes fullscreen listeners', t => {
    const h = createController(t);
    h.dispose();
    h.button.dispatchEvent(new Event('click'));
    h.doc.dispatchEvent(new Event('fullscreenchange'));
    assert.equal(h.doc.fullscreenElement, undefined);
    assert.equal(h.button['aria-pressed'], undefined);
});

function startDelayedFullscreen(h) {
    const activate = h.panel.requestFullscreen.bind(h.panel);
    const gate = Promise.withResolvers();
    h.panel.requestFullscreen = async () => {
        await gate.promise;
        await activate();
    };
    h.button.dispatchEvent(new Event('click'));
    h.panel.requestFullscreen = activate;
    return async () => {
        gate.resolve();
        await new Promise(setImmediate);
    };
}

test('late fullscreen completion cannot revive a disconnected viewer', async t => {
    const h = createController(t);
    h.connect();
    const complete = startDelayedFullscreen(h);
    h.disconnect();
    await complete();
    assert.equal(h.doc.fullscreenElement === h.panel, false, 'Disconnected viewer still owns fullscreen');
    assert.equal(h.doc.activeElement, h.username);
});

test('disposal during fullscreen entry releases the panel without moving focus', async t => {
    const h = createController(t);
    h.connect();
    const complete = startDelayedFullscreen(h);
    h.dispose();
    await complete();
    assert.equal(h.doc.fullscreenElement, null);
    assert.equal(h.doc.activeElement, undefined);
});

for (const end of ['disconnect', 'dispose', 'exit', 'denied']) {
    test(`a late request cannot restore fullscreen after a new session's ${end}`, async t => {
        const h = createController(t);
        h.connect();
        const complete = startDelayedFullscreen(h);
        h.disconnect();
        h.connect();
        if (end === 'denied') h.panel.requestFullscreen = async () => { throw new Error('denied'); };
        h.button.dispatchEvent(new Event('click'));
        await new Promise(setImmediate);
        if (end === 'exit') await h.doc.exitFullscreen();
        if (end === 'disconnect') h.disconnect();
        if (end === 'dispose') h.dispose();
        const focused = h.doc.activeElement;
        await complete();
        assert.notEqual(h.doc.fullscreenElement, h.panel);
        assert.equal(h.doc.activeElement, focused);
    });
}

for (const requestAgain of [false, true]) {
    test(`late fullscreen entry respects the reconnected session (new request: ${requestAgain})`, async t => {
        const h = createController(t);
        h.connect();
        const complete = startDelayedFullscreen(h);
        h.disconnect();
        h.connect();
        const newId = h.sessionId();
        if (requestAgain) h.button.dispatchEvent(new Event('click'));
        const focused = h.doc.activeElement = {};
        await complete();
        assert.equal(h.sessionId(), newId);
        assert.equal(h.doc.fullscreenElement, requestAgain ? h.panel : null);
        assert.equal(h.doc.activeElement, focused);
    });
}
