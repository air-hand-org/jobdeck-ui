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
        reportBrowserMetrics: (data, token) => {
            sent.push({ data: JSON.parse(JSON.stringify(data)), token });
            return Promise.resolve();
        },
    });
    const source = readFileSync(`${__dirname}/../src/bff/wwwroot/browser-rum.js`, 'utf8');
    const contractImport = "import { reportBrowserMetrics } from '/_content/Jobdeck.Rum.Contracts/metrics.js';\n";
    assert.ok(source.startsWith(contractImport));
    vm.runInContext(source.slice(contractImport.length), context);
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

for (const [path, page] of [
    ['/?ignored=secret', 'home'], ['/account/login', 'login'], ['/jobs/private-id/edit', 'jobs'],
    ['/account/private-id?ignored=secret#fragment', 'other'], ['/jobs-backup', 'other'],
]) {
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
        assert.ok(sent.every(({ token }) => token === 'token'));
    });
}

test('startup sends only direct framework entries and only once', () => {
    const { context, fire, sent } = run('/jobs/private-id/edit', [
        { name: 'https://example.test/_framework/a.wasm', startTime: 110, responseEnd: 240, transferSize: 200, decodedBodySize: 500 },
        { name: 'https://example.test/_framework/b.wasm', startTime: 90, responseEnd: 280, transferSize: 0, decodedBodySize: 700 },
        { name: 'https://example.test/_framework/c.wasm', startTime: 95, responseEnd: 220, transferSize: 0, decodedBodySize: 0 },
        { name: 'https://elsewhere.test/_framework/a.wasm', startTime: 1, responseEnd: 350, transferSize: 3500 },
    ]);
    context.jobdeckRum.firstInteractiveRender();
    context.jobdeckRum.firstInteractiveRender();
    assert.deepEqual(sent, [{ token: 'token', data: {
        page: 'jobs', wasm: { durationMs: 400, framework: {
            durationMs: 190, transferBytes: 200, classifiableCount: 2, cachedCount: 1,
        } },
    } }]);
    fire('enhancedload');
    context.jobdeckRum.firstInteractiveRender();
    assert.equal(sent.length, 1);
    const enhanced = run('/jobs');
    enhanced.fire('enhancedload');
    enhanced.context.jobdeckRum.firstInteractiveRender();
    assert.equal(enhanced.sent.length, 0);
    const deferred = run('/');
    deferred.context.location.pathname = '/jobs';
    deferred.fire('enhancedload');
    deferred.context.jobdeckRum.firstInteractiveRender();
    assert.equal(deferred.sent.length, 0);
});

test('the first interactive render reports startup on other pages too', () => {
    const { context, sent } = run('/settings/private-id?ignored=secret');
    context.jobdeckRum.firstInteractiveRender();
    context.jobdeckRum.firstInteractiveRender();
    assert.deepEqual(sent, [{ token: 'token', data: { page: 'other', wasm: { durationMs: 400 } } }]);
});

test('omits resource rollups when resource timing buffer filled', () => {
    const { context, sent, fire } = run('/jobs');
    fire('resourcetimingbufferfull');
    fire('load');
    assert.equal(sent[0].data.assets, undefined);
    context.jobdeckRum.firstInteractiveRender();
    assert.deepEqual(sent[1].data, { page: 'jobs', wasm: { durationMs: 400 } });
});
