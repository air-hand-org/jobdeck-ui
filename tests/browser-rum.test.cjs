const { test } = require('node:test');
const assert = require('node:assert/strict');
const { readFileSync } = require('node:fs');
const vm = require('node:vm');

function run(path, resources = [], paints = [{ name: 'first-contentful-paint', startTime: 50 }]) {
    const listeners = {};
    const sent = [];
    const metrics = {};
    let paintObserver;
    const listen = (name, fn) => { (listeners[name] ??= []).push(fn); };
    const fire = (name) => { for (const fn of listeners[name] ?? []) { fn(); } };
    const location = new URL(path, 'https://example.test');
    const document = {
        addEventListener: listen,
        querySelector: () => ({ content: 'token' }),
        visibilityState: 'visible',
    };
    const context = vm.createContext({
        URL, location, document, addEventListener: listen, setTimeout: (fn) => fn(),
        PerformanceObserver: class {
            static supportedEntryTypes = ['paint'];
            constructor(callback) { paintObserver = callback; }
            observe() {}
            disconnect() {}
        },
        performance: {
            addEventListener: listen,
            now: () => 400,
            mark: () => ({ startTime: 400 }),
            getEntriesByType: (type) => ({
                navigation: [{ responseStart: 30, domContentLoadedEventEnd: 80, loadEventEnd: 120 }],
                paint: paints,
                resource: resources,
            })[type],
        },
        Blazor: { addEventListener: listen },
        webVitals: Object.fromEntries(['LCP', 'INP', 'CLS'].map((name) => [
            `on${name}`, (callback) => { metrics[name] = callback; },
        ])),
        fetch: (url, options) => {
            sent.push({ url, data: JSON.parse(options.body), options });
            return Promise.resolve();
        },
    });
    vm.runInContext(readFileSync(`${__dirname}/../src/bff/wwwroot/browser-rum.js`, 'utf8'), context);
    context.jobdeckRum.attachBlazor();
    return { context, document, metrics, sent, fire, paint: entries => paintObserver?.({ getEntries: () => entries }) };
}

test('sends late first contentful paint once when it was unavailable at load', () => {
    const { sent, fire, paint } = run('/', [], []);
    fire('load');
    paint([{ name: 'first-contentful-paint', startTime: 175 }]);
    paint([{ name: 'first-contentful-paint', startTime: 175 }]);
    assert.deepEqual(sent.map(({ data }) => data.fcpMs), [undefined, 175]);
});

for (const [path, page] of [['/?ignored=secret', 'home'], ['/account/login', 'login']]) {
    test(`reports ${page} document on load and final vitals on hide, without WASM`, () => {
        const { sent, metrics, fire, document } = run(path, [{
            name: 'https://example.test/app.css?ignored=secret', initiatorType: 'link',
            startTime: 30, responseEnd: 70, transferSize: 900, decodedBodySize: 600,
        }]);
        fire('load');
        metrics.LCP({ value: 150 });
        metrics.CLS({ value: 0 });
        document.visibilityState = 'hidden';
        fire('visibilitychange');
        fire('pagehide');
        assert.deepEqual(sent.map(({ data }) => data), [{
            page, ttfbMs: 30, fcpMs: 50, domContentLoadedMs: 80,
            assets: { durationMs: 40, transferBytes: 900, classifiableCount: 1, cachedCount: 0 },
        }, { page, lcpMs: 150, cls: 0 }]);
        assert.ok(sent.every(({ url, options }) => url === '/rum/v1/metrics' && options.keepalive && options.headers['X-CSRF-TOKEN'] === 'token'));
    });
}

test('startup captures only direct framework entries and only once', () => {
    const { context, fire } = run('/jobs/private-id/edit', [
        { name: 'https://example.test/_framework/a.wasm', startTime: 110, responseEnd: 240, transferSize: 200, decodedBodySize: 500 },
        { name: 'https://example.test/_framework/b.wasm', startTime: 90, responseEnd: 280, transferSize: 0, decodedBodySize: 700 },
        { name: 'https://example.test/_framework/c.wasm', startTime: 95, responseEnd: 220, transferSize: 0, decodedBodySize: 0 },
        { name: 'https://elsewhere.test/_framework/a.wasm', startTime: 1, responseEnd: 350, transferSize: 3500 },
    ]);
    const sample = JSON.parse(context.jobdeckRum.captureStartup());
    assert.equal(sample.page, 'jobs');
    assert.equal(sample.durationMs, 400);
    assert.deepEqual(sample.resources.map(({ transferSize }) => transferSize), [200, 0, 0]);
    fire('enhancedload');
    assert.equal(context.jobdeckRum.captureStartup(), null);
    const deferred = run('/');
    deferred.context.location.pathname = '/jobs';
    deferred.fire('enhancedload');
    assert.equal(deferred.context.jobdeckRum.captureStartup(), null);
    assert.equal(deferred.sent.length, 0);
});

test('omits resource rollups when resource timing buffer filled', () => {
    const { context, sent, fire } = run('/jobs');
    fire('resourcetimingbufferfull');
    fire('load');
    assert.equal(sent[0].data.assets, undefined);
    assert.equal(JSON.parse(context.jobdeckRum.captureStartup()).resources, null);
});
