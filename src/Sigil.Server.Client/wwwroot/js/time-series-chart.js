const instances = new WeakMap();

function buildTooltip() {
    const tip = document.createElement('div');
    tip.className = 'pointer-events-none fixed z-50 hidden panel px-2 py-1 text-xs shadow-lg whitespace-nowrap';

    const label = document.createElement('div');
    label.className = 'text-muted';

    const value = document.createElement('div');
    value.className = 'font-semibold whitespace-pre';

    tip.append(label, value);
    document.body.appendChild(tip);

    return { tip, label, value };
}

function place(tooltip, clientX, clientY) {
    const left = Math.min(clientX + 14, window.innerWidth - tooltip.tip.offsetWidth - 8);
    const top = Math.max(8, clientY - tooltip.tip.offsetHeight - 14);
    tooltip.tip.style.left = `${Math.max(8, left)}px`;
    tooltip.tip.style.top = `${top}px`;
}

function hide(tooltip) {
    tooltip.tip.classList.add('hidden');
}

// Reports the width of the frame to the component and shows a tooltip over its bars.
export function attach(frame, chart) {
    if (!frame || instances.has(frame)) return;

    const tooltip = buildTooltip();

    const onMove = (e) => {
        const target = e.target instanceof Element ? e.target.closest('[data-tip-label]') : null;
        if (!target) {
            hide(tooltip);
            return;
        }

        tooltip.label.textContent = target.getAttribute('data-tip-label');
        tooltip.value.textContent = target.getAttribute('data-tip-value');
        tooltip.tip.classList.remove('hidden');
        place(tooltip, e.clientX, e.clientY);
    };

    const onLeave = () => hide(tooltip);

    frame.addEventListener('pointermove', onMove);
    frame.addEventListener('pointerleave', onLeave);

    const resize = new ResizeObserver(([entry]) => chart.invokeMethodAsync('OnWidthChanged', Math.floor(entry.contentRect.width)));
    resize.observe(frame);

    instances.set(frame, { tooltip, onMove, onLeave, resize });
}

export function detach(frame) {
    const instance = instances.get(frame);
    if (!instance) return;

    instance.resize.disconnect();
    frame.removeEventListener('pointermove', instance.onMove);
    frame.removeEventListener('pointerleave', instance.onLeave);
    instance.tooltip.tip.remove();
    instances.delete(frame);
}
