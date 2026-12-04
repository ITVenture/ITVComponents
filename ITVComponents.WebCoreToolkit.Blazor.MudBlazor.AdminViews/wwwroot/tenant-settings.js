// Tenant settings page (Leitfaden §137): the tab container fills the window from where it starts down to the bottom,
// so the tab bar and the content scroll on their own and the page itself does not move when the tab changes.
// fit() measures where the container starts (host app bar, page title, paddings) and keeps it up to date.

const fitted = new WeakMap();

export function fit(element) {
    if (!element || fitted.has(element)) {
        return;
    }

    const update = () => {
        const top = element.getBoundingClientRect().top + window.scrollY;
        element.style.setProperty('--itv-tenant-settings-measured', `${Math.max(0, Math.round(top))}px`);
    };

    // Body changes (drawer opens, banner appears) move the start; the own height change settles after one round,
    // because the measured value stays the same.
    const observer = new ResizeObserver(update);
    observer.observe(document.body);
    window.addEventListener('resize', update);
    fitted.set(element, { observer, update });
    update();
}

export function unfit(element) {
    const entry = element && fitted.get(element);
    if (!entry) {
        return;
    }

    entry.observer.disconnect();
    window.removeEventListener('resize', entry.update);
    element.style.removeProperty('--itv-tenant-settings-measured');
    fitted.delete(element);
}
