// The WebAssembly shell configures an opaque key after its authentication state resolves.
(() => {
    const root = document.documentElement;
    let enabled = false;
    let key = null;
    const normalize = value => value === 'dark' ? 'dark' : 'light';

    function syncControls() {
        const dark = root.dataset.theme === 'dark';
        const label = `Switch to ${dark ? 'light' : 'dark'} mode`;
        document.querySelectorAll('[data-console-theme-toggle]').forEach(button => {
            button.setAttribute('aria-pressed', String(dark));
            button.setAttribute('aria-label', label);
            button.setAttribute('title', label);
        });
    }

    function apply(value) {
        root.dataset.theme = normalize(value);
        syncControls();
    }

    function savedPreference() {
        try { return key ? localStorage.getItem(key) : null; } catch { return null; /* Storage may be disabled. */ }
    }

    function enable(storageKey) {
        const nextKey = storageKey ?? null;
        if (enabled && key === nextKey) return;
        enabled = true;
        key = nextKey;
        root.dataset.consoleThemeEnabled = 'true';
        apply(savedPreference());
    }

    function disable() {
        if (!enabled && key === null) return;
        enabled = false;
        key = null;
        root.dataset.consoleThemeEnabled = 'false';
        apply(null);
    }
    window.honuaConsoleTheme = { enable, disable };
    apply(null);
    document.addEventListener('click', event => {
        if (!enabled || !event.target.closest?.('[data-console-theme-toggle]')) return;
        apply(root.dataset.theme === 'dark' ? 'light' : 'dark');
        try { if (key) localStorage.setItem(key, root.dataset.theme); } catch { /* Keep the in-memory choice. */ }
    });
    window.addEventListener('storage', event => {
        if (key && event.key === key) apply(event.newValue);
    });
    // Blazor can replace the navigation after the initial page has painted.
    new MutationObserver(syncControls).observe(root, { childList: true, subtree: true });
})();
