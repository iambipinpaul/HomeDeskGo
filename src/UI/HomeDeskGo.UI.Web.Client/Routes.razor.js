const system = window.matchMedia('(prefers-color-scheme: dark)');
let onChange;

export async function watch(listener) {
    let preference = 'auto';
    try {
        preference = localStorage.getItem('themePreference') ?? 'auto';
    } catch {
        // Storage may be blocked in a private window. Follow the system in that case.
    }

    onChange = event => listener.invokeMethodAsync('OnSystemThemeChanged', event.matches, null);
    system.addEventListener('change', onChange);
    await listener.invokeMethodAsync('OnSystemThemeChanged', system.matches, preference);
}

export function save(preference, cookieName, theme) {
    // The server-rendered desktop needs the resolved theme before the portal starts.
    try {
        document.cookie = cookieName + '=' + encodeURIComponent(theme) + '; Path=/; Max-Age=31536000; Secure; SameSite=Lax';
        localStorage.setItem('themePreference', preference);
    } catch {
        // Changes still apply to this tab if persistence is unavailable.
    }
}

export function stop() {
    system.removeEventListener('change', onChange);
}
