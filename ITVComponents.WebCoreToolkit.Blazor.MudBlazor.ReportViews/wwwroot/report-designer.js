// Pointer interactions of the report designer (ReportDesigner.razor).
// Blazor renders every band as <svg data-rd-band="id" viewBox in mm>; its elements are
// <g data-rd-el="id" data-x data-y data-w data-h transform="translate(x,y)"> with an outline
// <rect data-rd-outline> and, when selected, a resize handle <rect data-rd-handle>. The band has a
// height handle <rect data-rd-bandhandle>.
// Dragging runs here (Blazor Server would lag if every frame went over the wire); on release the
// final values go to .NET, which stays authoritative and re-renders.

const MOVE_THRESHOLD_PX = 3;
const instances = new Map();

function toMm(svg, evt) {
    const pt = svg.createSVGPoint();
    pt.x = evt.clientX;
    pt.y = evt.clientY;
    const m = svg.getScreenCTM();
    if (!m) return { x: 0, y: 0 };
    const p = pt.matrixTransform(m.inverse());
    return { x: p.x, y: p.y };
}

function snap(value, grid, free) {
    if (free || !grid) return Math.round(value * 10) / 10;
    return Math.round(value / grid) * grid;
}

function num(el, name) {
    return parseFloat(el.getAttribute(name)) || 0;
}

export function attach(host, dotnet) {
    if (instances.has(host)) return;
    let drag = null;

    function onDown(evt) {
        if (evt.button !== 0) return;
        const svg = evt.target.closest('svg[data-rd-band]');
        if (!svg || !host.contains(svg)) return;
        const grid = parseFloat(host.getAttribute('data-rd-grid')) || 1;
        const start = toMm(svg, evt);
        const bandHandle = evt.target.closest('[data-rd-bandhandle]');
        const el = evt.target.closest('[data-rd-el]');
        if (bandHandle) {
            drag = { mode: 'band', svg, grid, start, h: num(svg, 'data-rd-height'), sx: evt.clientX, sy: evt.clientY, moved: false };
        } else if (el) {
            drag = {
                mode: evt.target.closest('[data-rd-handle]') ? 'resize' : 'move', svg, el, grid, start,
                x: num(el, 'data-x'), y: num(el, 'data-y'), w: num(el, 'data-w'), h: num(el, 'data-h'),
                sx: evt.clientX, sy: evt.clientY, moved: false
            };
        } else {
            drag = { mode: 'band-click', svg, sx: evt.clientX, sy: evt.clientY, start, moved: false };
        }

        svg.setPointerCapture(evt.pointerId);
        evt.preventDefault();
        // preventDefault keeps the focus away; the keys (Del, arrows, Ctrl+Z) need it on the designer
        host.focus({ preventScroll: true });
    }

    function onMove(evt) {
        if (!drag) return;
        if (!drag.moved && Math.abs(evt.clientX - drag.sx) + Math.abs(evt.clientY - drag.sy) < MOVE_THRESHOLD_PX) return;
        drag.moved = true;
        const p = toMm(drag.svg, evt);
        const dx = p.x - drag.start.x;
        const dy = p.y - drag.start.y;
        const free = evt.altKey;
        if (drag.mode === 'move') {
            drag.nx = Math.max(0, snap(drag.x + dx, drag.grid, free));
            drag.ny = Math.max(0, snap(drag.y + dy, drag.grid, free));
            drag.el.setAttribute('transform', `translate(${drag.nx},${drag.ny})`);
        } else if (drag.mode === 'resize') {
            drag.nw = Math.max(1, snap(drag.w + dx, drag.grid, free));
            drag.nh = Math.max(0, snap(drag.h + dy, drag.grid, free));
            const outline = drag.el.querySelector('[data-rd-outline]');
            if (outline) {
                outline.setAttribute('width', drag.nw);
                outline.setAttribute('height', Math.max(drag.nh, 0.5));
            }
            const handle = drag.el.querySelector('[data-rd-handle]');
            if (handle) {
                handle.setAttribute('x', drag.nw - 1);
                handle.setAttribute('y', Math.max(drag.nh, 0.5) - 1);
            }
        } else if (drag.mode === 'band') {
            drag.nh = Math.max(0, snap(drag.h + dy, drag.grid, free));
            const vb = drag.svg.viewBox.baseVal;
            const scale = parseFloat(drag.svg.getAttribute('data-rd-scale')) || 1;
            const shown = Math.max(drag.nh, num(drag.svg, 'data-rd-minheight'));
            drag.svg.setAttribute('viewBox', `${vb.x} ${vb.y} ${vb.width} ${shown}`);
            drag.svg.setAttribute('height', shown * scale);
            const handle = drag.svg.querySelector('[data-rd-bandhandle]');
            if (handle) handle.setAttribute('y', drag.nh - 1);
        }
    }

    function onUp(evt) {
        if (!drag) return;
        const d = drag;
        drag = null;
        try { d.svg.releasePointerCapture(evt.pointerId); } catch (e) { console.debug('report designer: pointer capture already released', e); }
        const bandId = parseInt(d.svg.getAttribute('data-rd-band'));
        if (d.mode === 'band-click') {
            dotnet.invokeMethodAsync('OnBandClicked', bandId, d.start.x, d.start.y);
            return;
        }
        if (d.mode === 'band') {
            if (d.moved) dotnet.invokeMethodAsync('OnBandHeight', bandId, d.nh);
            return;
        }
        const id = parseInt(d.el.getAttribute('data-rd-el'));
        if (!d.moved) {
            dotnet.invokeMethodAsync('OnElementClicked', id);
        } else if (d.mode === 'move') {
            dotnet.invokeMethodAsync('OnElementBounds', id, d.nx, d.ny, d.w, d.h);
        } else {
            dotnet.invokeMethodAsync('OnElementBounds', id, d.x, d.y, d.nw, d.nh);
        }
    }

    function onKey(evt) {
        const tag = (evt.target.tagName || '').toLowerCase();
        if (tag === 'input' || tag === 'textarea' || evt.target.isContentEditable) return;
        if (evt.key === 'Delete') {
            dotnet.invokeMethodAsync('OnDeleteKey');
            evt.preventDefault();
        } else if (evt.key.startsWith('Arrow')) {
            const step = evt.shiftKey ? 5 : (parseFloat(host.getAttribute('data-rd-grid')) || 1);
            const dx = evt.key === 'ArrowLeft' ? -step : evt.key === 'ArrowRight' ? step : 0;
            const dy = evt.key === 'ArrowUp' ? -step : evt.key === 'ArrowDown' ? step : 0;
            dotnet.invokeMethodAsync('OnNudge', dx, dy);
            evt.preventDefault();
        } else if ((evt.ctrlKey || evt.metaKey) && evt.key.toLowerCase() === 'z') {
            dotnet.invokeMethodAsync(evt.shiftKey ? 'OnRedo' : 'OnUndo');
            evt.preventDefault();
        } else if ((evt.ctrlKey || evt.metaKey) && evt.key.toLowerCase() === 'y') {
            dotnet.invokeMethodAsync('OnRedo');
            evt.preventDefault();
        }
    }

    host.addEventListener('pointerdown', onDown);
    host.addEventListener('pointermove', onMove);
    host.addEventListener('pointerup', onUp);
    host.addEventListener('keydown', onKey);
    instances.set(host, { onDown, onMove, onUp, onKey });
}

export function detach(host) {
    const i = instances.get(host);
    if (!i) return;
    host.removeEventListener('pointerdown', i.onDown);
    host.removeEventListener('pointermove', i.onMove);
    host.removeEventListener('pointerup', i.onUp);
    host.removeEventListener('keydown', i.onKey);
    instances.delete(host);
}

export function downloadBytes(filename, contentType, bytes) {
    const blob = new Blob([bytes], { type: contentType || 'application/octet-stream' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = filename || 'report.pdf';
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
    URL.revokeObjectURL(url);
}

export function downloadText(filename, text) {
    const blob = new Blob([text], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = filename || 'report.json';
    document.body.appendChild(a);
    a.click();
    document.body.removeChild(a);
    URL.revokeObjectURL(url);
}
