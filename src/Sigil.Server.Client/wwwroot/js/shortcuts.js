// Keyboard shortcuts for triage. Pages opt in through attributes:
//   data-search            the page's search box, focused by "/"
//   tr[data-row]           a row "j" and "k" move through
//   a[data-row-link]       what Enter opens in the active row
//   [data-row-select]      the checkbox "x" toggles in the active row
//   data-shortcut="<key>"  a button the key presses
// "g" followed by another key goes to a page, which ShortcutsHost decides.
const PREFIX_TIMEOUT_MS = 1500;
const ROW_ACTIONS = ['e', 'i'];

let handler = null;
let prefixPressedAt = -PREFIX_TIMEOUT_MS;

const isTyping = (el) => el instanceof HTMLElement &&
    (el.isContentEditable || (el.matches('input, textarea, select') && !el.matches('[type=checkbox], [type=radio]')));

const activeRow = () => document.querySelector('tr[data-row][data-active]');

function move(step) {
    const rows = [...document.querySelectorAll('tr[data-row]')];
    if (rows.length === 0) return;

    const current = rows.indexOf(activeRow());
    const next = current < 0 ? (step > 0 ? 0 : rows.length - 1) : Math.min(rows.length - 1, Math.max(0, current + step));
    rows[current]?.removeAttribute('data-active');
    rows[next].setAttribute('data-active', '');
    rows[next].scrollIntoView({ block: 'nearest' });
}

const shortcutButton = (key) => [...document.querySelectorAll('[data-shortcut]')]
    .find((el) => el.dataset.shortcut === key && !el.disabled);

// The buttons that change issues only exist while some are selected, so select the active row and wait for them.
function runOnActiveRow(key) {
    const checkbox = activeRow()?.querySelector('[data-row-select]');
    if (!checkbox || checkbox.checked) return;

    const deadline = performance.now() + 1000;
    checkbox.click();
    const press = () => {
        const button = shortcutButton(key);
        if (button) button.click();
        else if (performance.now() < deadline) requestAnimationFrame(press);
    };
    requestAnimationFrame(press);
}

export function register(dotNetRef) {
    handler = (e) => {
        if (e.defaultPrevented || e.ctrlKey || e.metaKey || e.altKey) return;
        if (isTyping(e.target) || document.querySelector('dialog[open]')) return;

        const afterPrefix = performance.now() - prefixPressedAt < PREFIX_TIMEOUT_MS;
        prefixPressedAt = -PREFIX_TIMEOUT_MS;
        if (afterPrefix) {
            e.preventDefault();
            dotNetRef.invokeMethodAsync('GoTo', e.key);
            return;
        }

        switch (e.key) {
            case 'g': prefixPressedAt = performance.now(); return;
            case '?':
                e.preventDefault();
                dotNetRef.invokeMethodAsync('ShowShortcuts');
                return;
            case '/': {
                const search = document.querySelector('[data-search]');
                if (!search) return;
                e.preventDefault();
                search.focus();
                search.select();
                return;
            }
            case 'j': move(1); return;
            case 'k': move(-1); return;
            case 'x': activeRow()?.querySelector('[data-row-select]')?.click(); return;
            case 'Enter':
                // Enter still belongs to a focused control. After a navigation the focus is on the heading.
                if (!document.activeElement?.closest('a, button, input, summary')) activeRow()?.querySelector('a[data-row-link]')?.click();
                return;
        }

        if (e.repeat) return;

        const target = shortcutButton(e.key);
        if (target) {
            e.preventDefault();
            target.click();
        } else if (ROW_ACTIONS.includes(e.key)) {
            runOnActiveRow(e.key);
        }
    };
    document.addEventListener('keydown', handler);
}

export function unregister() {
    if (handler) document.removeEventListener('keydown', handler);
    handler = null;
}
