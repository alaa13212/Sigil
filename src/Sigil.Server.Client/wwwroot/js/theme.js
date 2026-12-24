// Loaded synchronously from <head>, so the saved theme applies before the first paint.
(() => {
    const key = 'sigil.theme';
    const systemDark = window.matchMedia('(prefers-color-scheme: dark)');

    const read = () => {
        try { return localStorage.getItem(key) ?? 'system'; } catch { return 'system'; }
    };

    const apply = () => {
        const choice = read();
        const dark = choice === 'dark' || (choice !== 'light' && systemDark.matches);
        document.documentElement.setAttribute('data-theme', dark ? 'sigil-dark' : 'sigil-light');
    };

    window.sigilTheme = {
        get: read,
        set(choice) {
            try { localStorage.setItem(key, choice); } catch { /* storage is unavailable */ }
            apply();
        },
    };

    systemDark.addEventListener('change', apply);
    window.addEventListener('storage', (e) => { if (e.key === key) apply(); });
    apply();
})();
