// CV carousel for the Documents page: first-page previews drawn with PDF.js, and the carousel arrows.
// The Blazor page calls these functions through JS interop.
window.cvs = (() => {
    // PDF.js 3.11.174 is loaded from cdnjs the first time a preview is needed, so no other page pays for it.
    // If it can't be loaded (offline, or the host is blocked) the cards keep their "PDF" label, and clicking still works.
    const BASE = 'https://cdnjs.cloudflare.com/ajax/libs/pdf.js/3.11.174/';
    const PREVIEW_CSS_WIDTH = 240;

    let loading = null;

    function loadLib() {
        if (window.pdfjsLib) return Promise.resolve(window.pdfjsLib);
        loading ??= new Promise((resolve, reject) => {
            const s = document.createElement('script');
            s.src = BASE + 'pdf.min.js';
            s.crossOrigin = 'anonymous';
            s.referrerPolicy = 'no-referrer';
            s.onload = () => {
                window.pdfjsLib.GlobalWorkerOptions.workerSrc = BASE + 'pdf.worker.min.js';
                resolve(window.pdfjsLib);
            };
            s.onerror = () => { loading = null; s.remove(); reject(new Error('PDF.js could not be loaded')); };
            document.head.appendChild(s);
        });
        return loading;
    }

    // Draws page 1 of each CV that has no preview yet. Safe to call after every render.
    async function renderThumbs() {
        const canvases = [...document.querySelectorAll('canvas.cv-thumb[data-cv]:not([data-state])')];
        if (canvases.length === 0) return;
        canvases.forEach(c => { c.dataset.state = 'loading'; });

        let lib;
        try { lib = await loadLib(); }
        catch (e) {
            console.warn(e.message);
            canvases.forEach(c => { c.dataset.state = 'failed'; });
            return;
        }

        for (const c of canvases) {
            try {
                const pdf = await lib.getDocument('api/cvs/' + encodeURIComponent(c.dataset.cv) + '/pdf').promise;
                const page = await pdf.getPage(1);
                const base = page.getViewport({ scale: 1 });
                const viewport = page.getViewport({ scale: PREVIEW_CSS_WIDTH / base.width * (window.devicePixelRatio || 1) });
                c.width = Math.floor(viewport.width);
                c.height = Math.floor(viewport.height);
                await page.render({ canvasContext: c.getContext('2d'), viewport }).promise;
                c.dataset.state = 'ready';
                pdf.destroy();
            } catch (e) {
                console.warn('CV preview failed', e);
                c.dataset.state = 'failed';
            }
        }
    }

    function scroll(track, direction) {
        track.scrollBy({ left: direction * track.clientWidth * 0.8, behavior: 'smooth' });
    }

    return { renderThumbs, scroll };
})();
