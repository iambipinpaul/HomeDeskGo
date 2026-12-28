// The two loopback listeners accept initial FreeRDP traffic without impersonating Windows.
import { spawn } from 'node:child_process';
import { createHmac, randomUUID } from 'node:crypto';
import { once } from 'node:events';
import { createServer } from 'node:net';
import { setTimeout as delay } from 'node:timers/promises';
import { chromium } from 'playwright-core';

const origin = 'https://127.0.0.1:7443';
const ownerPassword = randomUUID();
const totpPeriod = 30_000;
const targets = [];
const connections = [];
let portal, browser;
let stage = 'test configuration';

try {
    if (process.env.GITHUB_ACTIONS !== 'true' || process.env.ASPNETCORE_URLS !== origin ||
        !process.env.ConnectionStrings__appDb?.startsWith('Host=127.0.0.1;Port=5432;Database=homedeskgo_browser;')) {
        throw new Error();
    }
    const env = { ...process.env, Bootstrap__RootPassword: ownerPassword };
    for (const [index, id] of ['desk', 'laptop'].entries()) {
        const server = createServer(socket => {
            const entry = { id, socket, received: false };
            connections.push(entry);
            socket.on('data', () => { entry.received = true; });
            socket.on('error', () => socket.destroy());
        });
        targets.push(server);
        server.listen(0, '127.0.0.1');
        await once(server, 'listening');
        const prefix = 'Rdp__Computers__' + index + '__';
        env[prefix + 'Id'] = id;
        env[prefix + 'Name'] = id === 'desk' ? id : 'Test laptop with a long display name for narrow screens';
        env[prefix + 'Host'] = '127.0.0.1';
        env[prefix + 'Port'] = String(server.address().port);
        env[prefix + 'UserName'] = 'legacy-user';
    }

    stage = 'combined host startup';
    portal = spawn('dotnet', ['bin/Release/net10.0/HomeDeskGo.UI.Web.dll'], {
        cwd: 'src/UI/HomeDeskGo.UI.Web', env, stdio: 'ignore'
    });
    browser = await chromium.launch({ channel: 'chrome' });
    const context = await browser.newContext({ ignoreHTTPSErrors: true });
    await context.route('**/*', route => new URL(route.request().url()).origin === origin
        ? route.continue() : route.abort());
    await waitFor(async () => {
        const response = await context.request.get(origin + '/configuration/urls', { timeout: 1500 }).catch(() => null);
        return response?.ok();
    });

    stage = 'anonymous catalog denial';
    const page = await context.newPage();
    const catalog = origin + '/api/rdp/computers';
    if ((await context.request.get(catalog)).status() !== 401) throw new Error();
    stage = 'login document';
    const login = await page.goto(origin + '/login');
    if (!login?.ok()) throw new Error();
    stage = 'portal content security policy';
    const policy = await login.headerValue('content-security-policy');
    const nonce = await page.locator('script[type=importmap]').evaluate(script => script.nonce);
    if (!nonce || !policy?.includes("'nonce-" + nonce + "'") || !policy.includes("frame-ancestors 'none'")) throw new Error();
    stage = 'login hydration';
    await page.locator('#webassembly-loading-spinner').waitFor({ state: 'detached' });
    stage = 'local Inter font and responsive light and dark sign-in';
    await verifySignInTheme(page);
    stage = 'first password challenge';
    await submitPassword(page, catalog);
    stage = 'initial authenticator setup';
    await page.getByRole('button', { name: 'Set up authenticator', exact: true }).click();
    const setupKey = (await page.locator('#first-setup-key').innerText()).trim();
    const setupStep = Math.floor(Date.now() / totpPeriod);
    await page.locator('input[name=FirstCode], input#FirstCode').fill(authenticatorCode(setupKey, setupStep));
    stage = 'authenticator confirmation';
    await page.getByRole('button', { name: 'Confirm setup', exact: true }).click();
    await page.locator('#first-recovery-codes code').first().waitFor();
    if ((await context.request.get(catalog)).status() !== 401) throw new Error();
    stage = 'recovery code acknowledgement';
    await page.getByText('I have saved my recovery codes.', { exact: true }).click();
    await page.getByRole('button', { name: 'Sign in again', exact: true }).click();
    stage = 'enrolled password challenge';
    await submitPassword(page, catalog);
    stage = 'authenticator sign-in';
    const verification = page.locator('input[name=VerificationCode], input#VerificationCode');
    await verification.waitFor();
    // Setup consumed the first code. Wait just past its expiry before generating the next one.
    const wait = (setupStep + 1) * totpPeriod + 1000 - Date.now();
    if (wait > 0) await delay(wait);
    await verification.fill(authenticatorCode(setupKey, Math.floor(Date.now() / totpPeriod)));
    await page.getByRole('button', { name: 'Verify', exact: true }).click();

    const profile = page.locator('.header-desktop-only .rz-button-text');
    const profileName = await profile.innerText();
    for (const id of ['desk', 'laptop']) {
        stage = 'picker link for ' + id;
        const link = page.locator('a[href="/desktop/' + id + '"]');
        await link.waitFor();
        stage = 'picker navigation to ' + id;
        await link.click();
        await page.waitForURL(origin + '/desktop/' + id, { waitUntil: 'domcontentloaded' });
        stage = 'isolation and viewer initialization';
        await page.locator('.desktop-viewer').waitFor();
        if (!await page.evaluate(() => crossOriginIsolated)) throw new Error();
        stage = 'empty Windows credentials and default media choices for ' + id;
        const username = page.locator('[data-username]');
        const password = page.locator('.desktop-viewer input[type=password]');
        await page.locator('[data-username]:enabled').waitFor();
        if (await username.inputValue() || await password.inputValue()) throw new Error();
        if (!await username.evaluate(input => input.validity.valueMissing) ||
            !await password.evaluate(input => input.validity.valueMissing)) throw new Error();
        const audio = page.getByLabel('Play remote audio');
        const microphone = page.getByLabel('Share microphone for this session');
        if (!await audio.isChecked() || !await microphone.isChecked()) throw new Error();
        if (id === 'laptop') {
            await microphone.uncheck();
            await audio.uncheck();
        }
        stage = 'credential screen navigation';
        const sidebar = page.locator('.rz-sidebar:not(.kr-settings)');
        const computers = sidebar.locator('a[href="/"]');
        await computers.waitFor();
        if (!await computers.evaluate(link => link.getAttribute('aria-current') === 'page' &&
            getComputedStyle(link).backgroundColor !== 'rgba(0, 0, 0, 0)')) throw new Error();
        await sidebar.getByText('Account', { exact: true }).waitFor();
        await page.getByRole('button', { name: 'Notifications', exact: true }).waitFor();
        if (!profileName.trim() || await profile.innerText() !== profileName) throw new Error();
        await username.fill('fixture');
        await password.fill(randomUUID());
        stage = 'viewer content security policy';
        const [viewer] = await Promise.all([
            page.waitForResponse(response => new URL(response.url()).pathname === '/remote-desktop/viewer.html'),
            page.getByRole('button', { name: 'Connect', exact: true }).click()
        ]);
        const viewerPolicy = await viewer.headerValue('content-security-policy');
        if (!viewerPolicy?.includes("frame-ancestors 'self'") || !viewerPolicy.includes("'wasm-unsafe-eval'")) throw new Error();
        stage = 'FreeRDP relay to ' + id;
        await waitFor(() => connections[0]?.received);
        if (connections.length !== 1 || connections[0].id !== id || await username.inputValue() || await password.inputValue()) throw new Error();
        stage = 'viewer microphone policy and processor';
        const viewerFrame = page.frameLocator('.desktop-viewer iframe');
        const allowed = await viewerFrame.locator('canvas').evaluate(async () => {
            const context = new AudioContext();
            try {
                await context.audioWorklet.addModule('/vendor/freerdp/audin-worklet.js');
            } finally {
                await context.close();
            }
            return document.featurePolicy.allowsFeature('microphone');
        });
        if (allowed !== (id === 'desk')) throw new Error();
        stage = 'preserving the viewer and relay across desktop and mobile menu toggles';
        await verifyViewerNavigation(page);
        stage = 'fullscreen desktop and controls';
        const fullscreen = page.locator('[data-fullscreen]');
        await fullscreen.click();
        await page.locator('.desktop-viewer:fullscreen').waitFor();
        const viewport = page.viewportSize();
        await page.mouse.move(viewport.width / 2, viewport.height / 2);
        const frame = await page.locator('.desktop-viewer iframe').boundingBox();
        const toolbar = await page.locator('.desktop-toolbar').boundingBox();
        if (frame.width !== viewport.width || frame.height !== viewport.height || toolbar.y + toolbar.height > 0) throw new Error();
        // Simulate a smaller framebuffer and the inline CSS size SDL can write.
        const canvas = viewerFrame.locator('canvas');
        await canvas.evaluate(element => {
            element.width = 640;
            element.height = 360;
            element.style.width = '800px';
            element.style.height = '600px';
        });
        const display = await canvas.boundingBox();
        if (display.width !== viewport.width || display.height !== viewport.height) throw new Error();
        await page.mouse.move(viewport.width / 2, 2);
        if ((await page.locator('.desktop-toolbar').boundingBox()).y !== 0) throw new Error();
        await canvas.click();
        await page.keyboard.press('Control+Alt+Home');
        await page.locator('[data-fullscreen]:focus').waitFor();
        await fullscreen.click();
        await page.locator('.desktop-viewer:fullscreen').waitFor({ state: 'detached' });
        stage = 'disconnect and release of ' + id;
        await page.locator('[data-disconnect]').click();
        await waitFor(() => connections[0].socket.destroyed);
        if (await username.inputValue() || await password.inputValue() || await microphone.isChecked() !== (id === 'desk')) throw new Error();
        connections.shift();
        if (id === 'laptop') {
            stage = 'manual connection before leaving via the sidebar';
            await username.fill('fixture');
            await password.fill(randomUUID());
            await page.getByRole('button', { name: 'Connect', exact: true }).click();
            await waitFor(() => connections[0]?.received);
        }
        stage = 'restoring the portal session after ' + id;
        const back = id === 'desk' ? page.getByRole('link', { name: /All computers/ }) : computers;
        const [session] = await Promise.all([
            page.waitForResponse(origin + '/api/tokens/current'),
            back.click()
        ]);
        if (!session.ok() || await page.evaluate(() => crossOriginIsolated)) throw new Error();
        await link.waitFor();
        if (id === 'laptop') {
            stage = 'sidebar navigation releases the relay';
            await waitFor(() => connections[0].socket.destroyed);
            connections.shift();
            stage = 'returning to a PC requires a new manual connection';
            await link.click();
            await page.locator('[data-username]:enabled').waitFor();
            if (await username.inputValue() || await password.inputValue() ||
                await page.locator('.desktop-viewer iframe').getAttribute('src') !== 'about:blank' || connections.length) throw new Error();
            stage = 'profile navigation leaves the isolated desktop';
            await profile.click();
            await page.getByText('Appearance', { exact: true }).filter({ visible: true }).click();
            await page.getByRole('heading', { name: 'Appearance' }).waitFor();
            if (await page.evaluate(() => crossOriginIsolated) || await page.locator('.desktop-viewer').count()) throw new Error();
        }
    }

    stage = 'portal logout';
    if (!await page.evaluate(async () => (await fetch('/api/tokens/logout', { method: 'POST' })).ok)) throw new Error();
    if ((await context.request.get(catalog)).status() !== 401 || connections.length) throw new Error();
    console.log('Portal smoke passed for MFA, picker, isolated FreeRDP, navigation, media permissions, fullscreen, both targets, disconnect and logout.');
} catch (error) {
    // Playwright error details can contain form input or request credentials.
    const category = error.name === 'TimeoutError' ? 'timeout'
        : error.message.includes('strict mode violation') ? 'ambiguous control'
        : error.message.includes('interrupted by another navigation') ? 'redirect'
        : error.message.includes('closed') ? 'closed'
        : error.message.includes('net::ERR_') ? 'network'
        : 'unexpected result';
    console.error('Portal smoke failed during ' + stage + ' (' + category + ').');
    process.exitCode = 1;
} finally {
    await browser?.close();
    portal?.kill();
    for (const entry of connections) entry.socket.destroy();
    for (const server of targets) server.close();
}

async function verifyViewerNavigation(page) {
    const toggle = page.getByRole('button', { name: 'Toggle navigation' });
    const sidebar = page.locator('.rz-sidebar:not(.kr-settings)');
    const iframe = page.locator('.desktop-viewer iframe');
    const original = page.frames().find(frame => new URL(frame.url()).pathname === '/remote-desktop/viewer.html');
    const desktop = page.viewportSize();
    const initialWidth = (await iframe.boundingBox()).width;

    async function checkViewerLayout(fullscreen = false) {
        const toolbar = page.locator('.desktop-toolbar');
        const frame = await iframe.boundingBox();
        const bottomGap = page.viewportSize().height - frame.y - frame.height;
        if (await toolbar.evaluate(el => el.scrollWidth > el.clientWidth || el.clientHeight > 56 && !el.closest(':fullscreen')) ||
            frame.height <= 0 || bottomGap < 0 || bottomGap > 16) throw new Error();
        for (const name of [fullscreen ? 'Exit fullscreen' : 'Fullscreen', 'Disconnect']) {
            const button = await page.getByRole('button', { name, exact: true }).boundingBox();
            if (!button || button.y < 0 || button.x < frame.x || button.x + button.width > frame.x + frame.width) throw new Error();
            if (page.viewportSize().width < 500 && (button.width < 44 || button.height < 44)) throw new Error();
        }
    }

    async function checkMenu(open) {
        await waitFor(async () => await toggle.getAttribute('aria-expanded') === String(open) &&
            await sidebar.evaluate((element, expanded) =>
                !element.getAnimations().length && (element.clientWidth > 0) === expanded, open));
        if (await sidebar.evaluate(element => element.inert) === open ||
            !original || original.isDetached() || connections.length !== 1 || connections[0].socket.destroyed) throw new Error();
    }

    await checkMenu(true);
    await checkViewerLayout();
    await page.getByRole('button', { name: 'Settings', exact: true }).click();
    await page.getByRole('button', { name: 'Close settings' }).click();
    await toggle.click();
    await checkMenu(false);
    if ((await iframe.boundingBox()).width <= initialWidth) throw new Error();
    await toggle.click();
    await checkMenu(true);

    await page.setViewportSize({ width: 390, height: 844 });
    await checkMenu(false);
    await checkViewerLayout();
    const mobileWidth = (await iframe.boundingBox()).width;
    await toggle.click();
    await checkMenu(true);
    if ((await iframe.boundingBox()).width !== mobileWidth) throw new Error();
    await page.getByRole('button', { name: 'Close navigation' }).click({ position: { x: 360, y: 80 } });
    await checkMenu(false);
    await page.getByRole('button', { name: 'Fullscreen', exact: true }).click();
    await page.locator('.desktop-viewer:fullscreen').waitFor();
    await page.mouse.move(195, 2);
    await checkViewerLayout(true);
    await page.getByRole('button', { name: 'Exit fullscreen', exact: true }).click();
    await page.locator('.desktop-viewer:fullscreen').waitFor({ state: 'detached' });
    await page.setViewportSize(desktop);
    await checkMenu(true);
}

async function verifySignInTheme(page) {
    const desktop = page.viewportSize();
    const ink = 'rgb(17, 17, 17)';
    const white = 'rgb(255, 255, 255)';
    if (!await page.evaluate(async () => (await document.fonts.load('500 14px Inter')).length > 0)) throw new Error();

    for (const mode of ['dark', 'light']) {
        await page.setViewportSize(mode === 'dark' ? { width: 360, height: 740 } : desktop);
        await page.emulateMedia({ colorScheme: mode });
        await page.waitForFunction(([background, foreground]) => {
            const button = document.querySelector('form button[type="submit"]');
            if (!button) return false;
            const style = getComputedStyle(button);
            return style.backgroundColor === background && style.color === foreground;
        }, mode === 'dark' ? [white, ink] : [ink, white]);
        const form = await page.locator('form').boundingBox();
        if (!form || form.x < 0 || form.x + form.width > page.viewportSize().width) throw new Error();
    }

    // With a light system, a manual dark choice must survive a full document navigation.
    await page.getByRole('button', { name: 'Settings', exact: true }).click();
    await page.getByText('Dark', { exact: true }).click();
    await page.waitForFunction(() => localStorage.themePreference === 'dark');
    const response = await page.reload();
    if (!(await response.text()).includes('/css/standard-dark-base.css')) throw new Error();
    await page.locator('#webassembly-loading-spinner').waitFor({ state: 'detached' });
    if (!await page.evaluate(() => getComputedStyle(document.documentElement).colorScheme === 'dark')) throw new Error();
}

async function submitPassword(page, catalog) {
    const form = page.locator('form').filter({ has: page.locator('input[type=password]') });
    await form.locator('input[name=Email], input#Email, input[type=email]').fill('admin@example.com');
    await form.locator('input[type=password]').fill(ownerPassword);
    const [signIn] = await Promise.all([
        page.waitForResponse(response => new URL(response.url()).pathname.replace(/\/$/, '') === '/api/tokens' &&
            response.request().method() === 'POST'),
        form.locator('button[type=submit]').click()
    ]);
    if (!signIn.ok()) throw new Error();
    const { data } = await signIn.json();
    if (!data?.challenge || data.tokens || (await page.context().request.get(catalog)).status() !== 401) throw new Error();
}

// RFC 6238 for the disposable CI account's 20-byte Base32 setup key.
function authenticatorCode(key, step) {
    if (!/^[A-Z2-7]{32}$/.test(key)) throw new Error();
    const bytes = [];
    let bits = 0, value = 0;
    for (const character of key) {
        value = (value << 5) | 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'.indexOf(character);
        bits += 5;
        if (bits >= 8) {
            bits -= 8;
            bytes.push((value >>> bits) & 255);
        }
    }
    const counter = Buffer.alloc(8);
    counter.writeBigUInt64BE(BigInt(step));
    const digest = createHmac('sha1', Buffer.from(bytes)).update(counter).digest();
    const code = digest.readUInt32BE(digest.at(-1) & 15) & 0x7fff_ffff;
    return String(code % 1_000_000).padStart(6, '0');
}

async function waitFor(ready) {
    const deadline = Date.now() + 30000;
    while (Date.now() < deadline && portal.exitCode === null) {
        if (await ready()) return;
        await delay(100);
    }
    throw new Error();
}
