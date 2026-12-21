(() => {
    const initialPath = location.pathname;
    const path = initialPath.toLowerCase().replace(/\/$/, '');
    const page = path === '' ? 'home' : path === '/account/login' ? 'login' :
        /^\/jobs(?:\/[^/]+(?:\/(?:edit|delete|executions))?)?$/.test(path) ? 'jobs' : null;
    const token = document.querySelector('meta[name="jobdeck-rum-csrf"]')?.content;
    if (!page || !token || !globalThis.performance) {
        return;
    }

    let enhanced = false;
    let documentSent = false;
    let vitalsSent = false;
    let startupCaptured = false;
    // A full default buffer before this script loaded may already have dropped entries.
    let incomplete = performance.getEntriesByType('resource').length >= 250;
    const resourceLimit = 512;
    const vitals = {};
    const initialDocument = () => !enhanced && location.pathname === initialPath;
    performance.setResourceTimingBufferSize?.(resourceLimit);
    performance.addEventListener?.('resourcetimingbufferfull', () => { incomplete = true; });

    function resourceTimes(end, frameworkOnly) {
        const entries = performance.getEntriesByType('resource');
        if (incomplete || entries.length >= resourceLimit) {
            return null;
        }
        const result = [];
        for (const entry of entries) {
            const url = new URL(entry.name, location.href);
            if (url.origin !== location.origin || entry.startTime > end) {
                continue;
            }
            const framework = url.pathname.startsWith('/_framework/');
            if (!framework && (frameworkOnly || !['link', 'script', 'css', 'img'].includes(entry.initiatorType))) {
                continue;
            }
            if (entry.responseEnd < entry.startTime || entry.responseEnd <= 0 || entry.responseEnd > end) {
                return null;
            }
            const { startTime, responseEnd, transferSize, decodedBodySize } = entry;
            result.push({ startTime, responseEnd, transferSize, decodedBodySize });
        }
        return result;
    }

    function summarize(resources) {
        if (!resources?.length) {
            return undefined;
        }
        return {
            durationMs: Math.max(...resources.map(x => x.responseEnd)) - Math.min(...resources.map(x => x.startTime)),
            transferBytes: resources.reduce((sum, x) => sum + x.transferSize, 0),
            classifiableCount: resources.filter(x => x.transferSize > 0 || x.decodedBodySize > 0).length,
            cachedCount: resources.filter(x => x.transferSize === 0 && x.decodedBodySize > 0).length,
        };
    }

    function send(fields) {
        if (Object.values(fields).some(value => value !== undefined)) {
            void fetch('/rum/v1/metrics', {
                method: 'POST', mode: 'same-origin', credentials: 'same-origin', keepalive: true,
                headers: { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': token },
                body: JSON.stringify({ page, ...fields }),
            }).catch(() => {});
        }
    }

    function sendDocument() {
        if (documentSent || !initialDocument()) {
            return;
        }
        documentSent = true;
        const navigation = performance.getEntriesByType('navigation')[0];
        const fcp = performance.getEntriesByType('paint').find(x => x.name === 'first-contentful-paint');
        send({
            ttfbMs: navigation?.responseStart || undefined,
            fcpMs: fcp?.startTime,
            domContentLoadedMs: navigation?.domContentLoadedEventEnd || undefined,
            assets: summarize(resourceTimes(navigation?.loadEventEnd || performance.now(), false)),
        });
    }

    for (const [name, field] of [['LCP', 'lcpMs'], ['INP', 'inpMs'], ['CLS', 'cls']]) {
        globalThis.webVitals?.[`on${name}`](({ value }) => {
            if (initialDocument() && !vitalsSent && Number.isFinite(value)) {
                vitals[field] = value;
            }
        }, { reportAllChanges: true });
    }

    function finalize() {
        if (!vitalsSent && initialDocument()) {
            sendDocument();
            vitalsSent = true;
            send(vitals);
        }
    }

    if (document.readyState === 'complete') {
        sendDocument();
    } else {
        addEventListener('load', () => setTimeout(sendDocument, 0), { once: true });
    }
    document.addEventListener('visibilitychange', () => {
        if (document.visibilityState === 'hidden') {
            finalize();
        }
    });
    addEventListener('pagehide', finalize);

    globalThis.jobdeckRum = {
        attachBlazor() {
            globalThis.Blazor?.addEventListener('enhancedload', () => { enhanced = true; });
        },
        captureStartup() {
            if (page !== 'jobs' || startupCaptured || !initialDocument()) {
                return null;
            }
            startupCaptured = true;
            const durationMs = performance.mark('jobdeck:first-interactive-wasm-render').startTime;
            return JSON.stringify({ page, token, durationMs, resources: resourceTimes(durationMs, true) });
        },
    };
})();
