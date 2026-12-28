import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createController } from './desktop-harness.mjs';

function setCircuitState(h, state) {
    h.doc.dispatchEvent(new CustomEvent('components-reconnect-state-changed', { detail: { state } }));
}

test('credentials are sent once to the current same-origin viewer after Ready', t => {
    const h = createController(t);
    assert.equal(h.fields.disabled, false);
    h.connect();
    assert.equal(h.username.value, '');
    assert.equal(h.password.value, '');
    assert.equal(h.domain.value, '');
    assert.equal(h.fields.disabled, true);
    assert.match(h.frame.src, /^\/remote-desktop\/viewer\.html\?session=[a-f\d-]+$/);
    const id = h.sessionId();
    h.emit('Ready', id, 'https://unrelated.test');
    h.emit('Ready', id, location.origin, {});
    assert.equal(h.sent.length, 0);
    h.emit('Ready');
    h.emit('Ready');
    assert.equal(h.sent.length, 1);
    assert.equal(h.sent[0].origin, location.origin);
    assert.equal(h.sent[0].data.sessionId, id);
    assert.deepEqual(h.sent[0].data.options, {
        pcId: 'office', username: 'tester', password: 'synthetic-only', domain: 'example', microphone: true, audio: true
    });
});

test('microphone permission is limited to the session and denial keeps the desktop open', t => {
    const h = createController(t);
    assert.match(h.frame.allow, /microphone 'none'/);
    h.audio.checked = false;
    h.connect();
    h.emit('Ready');
    assert.equal(h.sent[0].data.options.microphone, true);
    assert.equal(h.sent[0].data.options.audio, false);
    assert.match(h.frame.allow, /microphone 'self'/);
    h.emit('MicrophoneUnavailable');
    h.emit('Connected');
    assert.equal(h.status.textContent, 'Connected');
    assert.match(h.message.textContent, /microphone/i);
    h.disconnect();
    assert.equal(h.microphone.checked, true);
    assert.match(h.frame.allow, /microphone 'none'/);
    h.microphone.checked = false;
    h.connect();
    h.emit('Ready');
    h.emit('Connected');
    assert.equal(h.sent[1].data.options.microphone, false);
    assert.match(h.frame.allow, /microphone 'none'/);
    assert.doesNotMatch(h.message.textContent, /microphone/i);
    h.disconnect();
    assert.equal(h.microphone.checked, false);
});

test('a microphone warning keeps the playback hint unless audio is also unavailable', t => {
    const h = createController(t);
    h.connect();
    h.emit('Ready');
    h.emit('Connected');
    h.emit('MicrophoneUnavailable');
    assert.match(h.message.textContent, /microphone/i);
    assert.match(h.hint.textContent, /enable audio/);
    h.emit('AudioUnavailable');
    assert.match(h.message.textContent, /playback is unavailable/);
    assert.doesNotMatch(h.hint.textContent, /enable audio/);
    assert.match(h.hint.textContent, /keyboard and mouse/);
});

for (const touch of [true, false]) {
    test(`${touch ? 'touch' : 'mouse'} hint clears only on current input, independently of warnings`, t => {
        const h = createController(t, { touch });
        h.connect();
        h.emit('Ready');
        h.emit('Connected');
        const initial = h.hint.textContent;
        assert.match(initial, touch ? /^Tap/ : /^Click/);
        assert.match(initial, /enable audio/);
        h.emit('Interacted', 'stale');
        h.emit('Interacted', h.sessionId(), 'https://unrelated.test');
        h.emit('Interacted', h.sessionId(), location.origin, {});
        assert.equal(h.hint.textContent, initial);
        h.emit('MicrophoneUnavailable');
        h.emit('Interacted');
        assert.equal(h.hint.textContent, '');
        assert.match(h.message.textContent, /microphone/i);
        h.emit('AudioUnavailable');
        assert.equal(h.hint.textContent, '');
        assert.match(h.message.textContent, /playback is unavailable/);
        assert.equal(h.sent.length, 1);
        assert.equal(h.status.textContent, 'Connected');
        h.disconnect();
        h.audio.checked = false;
        h.connect();
        h.emit('Ready');
        h.emit('Connected');
        assert.match(h.hint.textContent, touch ? /^Tap/ : /^Click/);
        assert.doesNotMatch(h.hint.textContent, /audio/);
        assert.equal(h.message.textContent, '');
        h.disconnect();
        assert.equal(h.hint.textContent, '');
    });
}

test('cancellation and retry ignore queued messages from the old WindowProxy', t => {
    const h = createController(t);
    h.connect();
    const oldId = h.sessionId();
    h.disconnect();
    assert.equal(h.frame.src, 'about:blank');
    h.emit('Ready', oldId);
    h.connect();
    const newId = h.sessionId();
    assert.notEqual(newId, oldId);
    h.emit('Ready', oldId);
    h.emit('Error', oldId);
    h.emit('Connected', oldId);
    assert.equal(h.sent.length, 0);
    assert.equal(h.sessionId(), newId);
    assert.equal(h.status.textContent, 'Connecting');
    h.emit('Ready');
    assert.equal(h.sent[0].data.sessionId, newId);
    h.emit('Connected');
    h.disconnect();
    h.emit('Error', newId);
    assert.equal(h.status.textContent, 'Disconnected');
});

test('a lost and recovered circuit never starts another desktop', t => {
    const h = createController(t);
    h.connect();
    h.emit('Ready');
    const src = h.frame.src;
    setCircuitState(h, 'show');
    h.emit('Connected');
    setCircuitState(h, 'hide');
    assert.equal(h.status.textContent, 'Connected');
    assert.equal(h.frame.src, src);
    assert.equal(h.sent.length, 1);
});

for (const action of ['Error', 'Disconnected', 'manual disconnect']) {
    test(`${action} during a circuit outage ends the desktop immediately and survives recovery`, t => {
        const h = createController(t);
        h.connect();
        h.emit('Ready');
        h.emit('Connected');
        setCircuitState(h, 'show');
        if (action === 'manual disconnect') h.disconnect();
        else h.emit(action);
        const state = action === 'Error' ? 'Error' : 'Disconnected';
        assert.equal(h.status.textContent, state);
        assert.equal(h.frame.src, 'about:blank');
        setCircuitState(h, 'hide');
        assert.equal(h.status.textContent, state);
        assert.equal(h.frame.src, 'about:blank');
        assert.equal(h.form.hidden, false);
        assert.equal(h.sent.length, 1);
    });
}

test('timeout discards pending credentials but does not interrupt an established desktop', t => {
    t.mock.timers.enable({ apis: ['setTimeout'] });
    const h = createController(t);
    h.connect();
    const expired = h.sessionId();
    setCircuitState(h, 'show');
    t.mock.timers.tick(60000);
    assert.equal(h.frame.src, 'about:blank');
    setCircuitState(h, 'hide');
    assert.equal(h.status.textContent, 'Error');
    assert.match(h.message.textContent, /timed out/);
    h.emit('Ready', expired);
    assert.equal(h.sent.length, 0);
    h.connect();
    h.emit('Ready');
    h.emit('Connected');
    t.mock.timers.tick(60000);
    assert.equal(h.status.textContent, 'Connected');
    assert.equal(h.frame.hidden, false);
});

for (const state of ['Error', 'Disconnected']) {
    test(`${state} tears down the viewer and allows a fresh attempt`, t => {
        const h = createController(t);
        h.connect();
        const id = h.sessionId();
        h.emit('Ready');
        h.emit(state);
        assert.equal(h.status.textContent, state);
        assert.equal(h.doc.activeElement, h.username);
        assert.equal(h.username.value, '');
        assert.equal(h.password.value, '');
        assert.equal(h.form.hidden, false);
        assert.equal(h.frame.src, 'about:blank');
        h.connect();
        assert.notEqual(h.sessionId(), id);
    });
}

test('failed credential transfer closes the viewer without displaying exception text', t => {
    const h = createController(t);
    h.frame.contentWindow.postMessage = () => { throw new Error('synthetic-only'); };
    h.connect();
    h.emit('Ready');
    assert.equal(h.status.textContent, 'Error');
    assert.doesNotMatch(h.message.textContent, /synthetic-only/);
    assert.equal(h.frame.src, 'about:blank');
    assert.equal(h.password.value, '');
});

test('leaving a partially filled form clears the Windows credentials', t => {
    const h = createController(t);
    h.username.value = 'tester';
    h.password.value = 'synthetic-only';
    h.domain.value = 'example';
    h.win.dispatchEvent(new Event('pagehide'));
    assert.equal(h.username.value, '');
    assert.equal(h.password.value, '');
    assert.equal(h.domain.value, '');
    assert.equal(h.sent.length, 0);
});

test('navigation and disposal release the iframe and ignore late Ready messages', t => {
    const h = createController(t);
    h.connect();
    const id = h.sessionId();
    h.win.dispatchEvent(new Event('pagehide'));
    assert.equal(h.frame.src, 'about:blank');
    h.emit('Ready', id);
    h.connect();
    const next = h.sessionId();
    h.dispose();
    setCircuitState(h, 'hide');
    h.emit('Ready', next);
    assert.equal(h.sent.length, 0);
    assert.equal(h.frame.src, 'about:blank');
    assert.equal(h.fields.disabled, true);
});
