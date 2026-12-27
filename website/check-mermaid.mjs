// Verify that every Mermaid diagram in the built site renders an <svg> in both light and dark color schemes
// across all configured locales (en and ja).
// Usage: node check-mermaid.mjs [--build <folder>] [--browser <executable>] [--jobs <n>]
//        node check-mermaid.mjs --offline <folder> [--browser <executable>]
// Only Node.js built-ins are used.
import { spawn } from 'node:child_process';
import { existsSync, mkdtempSync, readdirSync, readFileSync, rmSync, statSync } from 'node:fs';
import { createServer } from 'node:http';
import { tmpdir } from 'node:os';
import { dirname, extname, join, normalize, relative, resolve, sep } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';
import { parseArgs } from 'node:util';

const site = dirname(fileURLToPath(import.meta.url));
const rootBaseUrl = '/Graft/';
const publicOrigin = 'https://yukikeda.github.io';
const schemes = ['light', 'dark'];
const settleMs = 2000;
const pageLimitMs = 30000;
const closeLimitMs = 5000;
const enSourceRoot = join(site, '..', 'docs', 'guide');
const jaSourceRoot = join(site, 'i18n', 'ja', 'docusaurus-plugin-content-docs', 'current');

const { values: options } = parseArgs({
  options: {
    build: { type: 'string', default: join(site, 'build') },
    offline: { type: 'string' },
    browser: { type: 'string', default: process.env.MERMAID_CHECK_BROWSER ?? defaultBrowser() },
    jobs: { type: 'string', default: '4' },
  },
});
const build = resolve(options.build);
const jobs = Number.parseInt(options.jobs, 10);
if (!(jobs >= 1)) {
  throw new Error(`--jobs must be a positive number: ${options.jobs}`);
}

function defaultBrowser() {
  if (process.platform === 'win32') {
    const candidates = [
      'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
      'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe',
      'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
    ];
    return candidates.find((candidate) => existsSync(candidate)) ?? candidates[0];
  }
  if (process.platform === 'darwin') {
    return '/Applications/Google Chrome.app/Contents/MacOS/Google Chrome';
  }
  return 'google-chrome';
}

function readSources(root) {
  const counts = new Map();
  if (!existsSync(root)) {
    return counts;
  }
  const walk = (folder) => {
    for (const entry of readdirSync(folder, { withFileTypes: true })) {
      const path = join(folder, entry.name);
      if (entry.isDirectory()) {
        walk(path);
      } else if (entry.name.endsWith('.md')) {
        const id = relative(root, path).slice(0, -'.md'.length).split(sep).join('/');
        const blocks = readFileSync(path, 'utf8').match(/^[ \t]*```mermaid[ \t]*$/gm);
        counts.set(id, blocks?.length ?? 0);
      }
    }
  };
  walk(root);
  return counts;
}

const contentTypes = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json',
  '.xml': 'application/xml',
  '.svg': 'image/svg+xml',
  '.png': 'image/png',
  '.ico': 'image/x-icon',
  '.txt': 'text/plain; charset=utf-8',
  '.woff2': 'font/woff2',
};

function fileFor(urlPath) {
  if (!urlPath.startsWith(rootBaseUrl)) {
    return null;
  }
  const path = normalize(join(build, decodeURIComponent(urlPath.slice(rootBaseUrl.length))));
  if (path !== build && !path.startsWith(build + sep)) {
    return null;
  }
  if (existsSync(path) && statSync(path).isDirectory()) {
    const index = join(path, 'index.html');
    return existsSync(index) ? index : null;
  }
  return existsSync(path) ? path : null;
}

function serve() {
  const server = createServer((request, response) => {
    const file = fileFor(new URL(request.url, 'http://localhost').pathname);
    if (file === null) {
      response.writeHead(404).end();
      return;
    }
    response.writeHead(200, { 'content-type': contentTypes[extname(file)] ?? 'application/octet-stream' });
    response.end(readFileSync(file));
  });
  return new Promise((done) => server.listen(0, '127.0.0.1', () => done(server)));
}

function launch(executable, profile) {
  const args = [
    '--headless',
    '--remote-debugging-pipe',
    `--user-data-dir=${profile}`,
    '--no-first-run',
    '--no-default-browser-check',
    '--disable-extensions',
    '--disable-sync',
    'about:blank',
  ];
  const child = spawn(executable, args, { stdio: ['ignore', 'ignore', 'pipe', 'pipe', 'pipe'] });
  const started = new Promise((done, reject) => {
    child.once('spawn', done);
    child.once('error', (error) => reject(new Error(`cannot start the browser: ${executable} (${error.message})`)));
  });
  started.catch(() => {});
  let stderr = '';
  child.stderr.on('data', (chunk) => {
    stderr = (stderr + chunk).slice(-4000);
  });
  const pending = new Map();
  const listeners = new Set();
  let nextId = 1;
  let buffer = Buffer.alloc(0);
  let closed = null;
  const fail = (error) => {
    closed ??= error;
    for (const { reject } of pending.values()) {
      reject(closed);
    }
    pending.clear();
  };
  child.on('error', (error) =>
    fail(
      child.pid === undefined
        ? new Error(`cannot start the browser: ${executable} (${error.message})`)
        : new Error(`the browser failed: ${error.message}`),
    ),
  );
  child.on('exit', (code, signal) =>
    fail(new Error(`the browser exited (${signal ?? code}) during the check. ${stderr.trim()}`.trim())),
  );
  for (const pipe of [child.stdio[3], child.stdio[4]]) {
    pipe?.on('error', (error) => fail(new Error(`the connection to the browser failed: ${error.message}`)));
  }
  child.stdio[4].on('data', (chunk) => {
    buffer = Buffer.concat([buffer, chunk]);
    let end;
    while ((end = buffer.indexOf(0)) !== -1) {
      const message = JSON.parse(buffer.subarray(0, end).toString('utf8'));
      buffer = buffer.subarray(end + 1);
      if (message.id !== undefined) {
        const call = pending.get(message.id);
        pending.delete(message.id);
        if (message.error) {
          call?.reject(new Error(`${call.method}: ${message.error.message}`));
        } else {
          call?.resolve(message.result);
        }
      } else {
        for (const listener of listeners) {
          listener(message);
        }
      }
    }
  });
  const send = async (method, params = {}, sessionId = undefined) => {
    await started;
    if (closed) {
      throw closed;
    }
    const id = nextId++;
    return new Promise((resolveCall, reject) => {
      pending.set(id, { resolve: resolveCall, reject, method });
      child.stdio[3].write(`${JSON.stringify({ id, method, params, sessionId })}\0`);
    });
  };
  const close = async () => {
    if (child.pid === undefined || child.exitCode !== null || child.signalCode !== null) {
      return;
    }
    const exited = new Promise((done) => child.once('exit', done));
    const exitsWithin = (ms) =>
      new Promise((done) => {
        const timer = setTimeout(() => done(false), ms);
        exited.then(() => {
          clearTimeout(timer);
          done(true);
        });
      });
    send('Browser.close').catch(() => {});
    if (await exitsWithin(closeLimitMs)) {
      return;
    }
    child.kill('SIGKILL');
    if (!(await exitsWithin(closeLimitMs))) {
      throw new Error(`the browser (process ${child.pid}) did not exit after SIGKILL`);
    }
  };
  return { send, listeners, close, started, closed: () => closed };
}

const observer = `(() => {
  window.__mermaidChangedAt = performance.now();
  const touches = (node) =>
    node.nodeType === Node.ELEMENT_NODE &&
    (node.matches('.docusaurus-mermaid-container') || node.querySelector('.docusaurus-mermaid-container') !== null);
  new MutationObserver((records) => {
    for (const record of records) {
      const target = record.target.nodeType === Node.ELEMENT_NODE ? record.target : record.target.parentElement;
      if (target?.closest('.docusaurus-mermaid-container') || [...record.addedNodes, ...record.removedNodes].some(touches)) {
        window.__mermaidChangedAt = performance.now();
        return;
      }
    }
  }).observe(document, { subtree: true, childList: true, attributes: true, characterData: true });
})()`;

const probe = `(() => {
  const containers = [...document.querySelectorAll('.docusaurus-mermaid-container')];
  return {
    hydrated: document.documentElement.dataset.hasHydrated === 'true',
    theme: document.documentElement.dataset.theme ?? null,
    drawn: containers.map((container) => container.querySelector('svg') !== null),
    sinceChange: performance.now() - (window.__mermaidChangedAt ?? 0),
  };
})()`;

const sleep = (ms) => new Promise((done) => setTimeout(done, ms));

function pageError(message) {
  const { method, params } = message;
  if (method === 'Runtime.consoleAPICalled' && params.type === 'error') {
    return `console: ${params.args.map((arg) => arg.value ?? arg.description ?? arg.type).join(' ')}`;
  }
  if (method === 'Runtime.exceptionThrown') {
    const details = params.exceptionDetails;
    return `exception: ${details.exception?.description ?? details.text}`;
  }
  if (method === 'Log.entryAdded' && params.entry.level === 'error') {
    return `log: ${params.entry.text}${params.entry.url ? ` (${params.entry.url})` : ''}`;
  }
  return null;
}

async function checkPage(browser, url, scheme, expected) {
  const { browserContextId } = await browser.send('Target.createBrowserContext');
  const errors = [];
  let listener = null;
  try {
    const { targetId } = await browser.send('Target.createTarget', { url: 'about:blank', browserContextId });
    const { sessionId } = await browser.send('Target.attachToTarget', { targetId, flatten: true });
    listener = (message) => {
      const error = message.sessionId === sessionId ? pageError(message) : null;
      if (error !== null) {
        errors.push(error.replace(/\s+/g, ' ').slice(0, 300));
      }
    };
    browser.listeners.add(listener);
    const send = (method, params) => browser.send(method, params, sessionId);
    await send('Emulation.setEmulatedMedia', { features: [{ name: 'prefers-color-scheme', value: scheme }] });
    await send('Page.enable');
    await send('Runtime.enable');
    await send('Log.enable');
    await send('Page.addScriptToEvaluateOnNewDocument', { source: observer });
    const started = performance.now();
    await send('Page.navigate', { url });
    let state = null;
    let matchedAt = null;
    while (performance.now() - started < pageLimitMs) {
      await sleep(100);
      const { result } = await send('Runtime.evaluate', { expression: probe, returnByValue: true }).catch((error) => {
        if (browser.closed() !== null) {
          throw error;
        }
        return {};
      });
      state = result?.value ?? null;
      if (state === null || !state.hydrated || state.drawn.length !== expected) {
        matchedAt = null;
        continue;
      }
      matchedAt ??= performance.now();
      if (performance.now() - matchedAt >= settleMs && state.sinceChange >= settleMs) {
        break;
      }
    }
    const elapsed = performance.now() - started;
    const problems = [];
    if (state === null || !state.hydrated) {
      problems.push('the page did not hydrate');
    } else {
      if (state.theme !== scheme) {
        problems.push(`data-theme is ${state.theme}`);
      }
      if (state.drawn.length !== expected) {
        problems.push(`${state.drawn.length} containers, ${expected} in the source`);
      }
      const empty = state.drawn.flatMap((drawn, index) => (drawn ? [] : [index + 1]));
      if (empty.length > 0) {
        problems.push(`no svg in container ${empty.join(', ')}`);
      }
    }
    const timedOut = elapsed >= pageLimitMs;
    if (timedOut) {
      problems.push(`not settled within ${pageLimitMs / 1000} s`);
    }
    if (problems.length > 0 && errors.length > 0) {
      const shown = errors.slice(0, 5).join(' | ');
      problems.push(`page errors: ${shown}${errors.length > 5 ? ` | and ${errors.length - 5} more` : ''}`);
    }
    return { containers: state?.drawn.length ?? 0, elapsed, problems, timedOut };
  } finally {
    if (listener !== null) {
      browser.listeners.delete(listener);
    }
    await browser.send('Target.disposeBrowserContext', { browserContextId }).catch(() => {});
  }
}

function sitemapPages(file, expectedBaseUrl) {
  if (!existsSync(file)) {
    throw new Error(`${file} does not exist; build the site first.`);
  }
  const urls = [...readFileSync(file, 'utf8').matchAll(/<loc>([^<]+)<\/loc>/g)].map((match) => match[1]);
  if (urls.length === 0) {
    throw new Error(`${file} lists no page.`);
  }
  return urls.map((url) => {
    const path = new URL(url).pathname;
    if (!url.startsWith(publicOrigin + expectedBaseUrl)) {
      throw new Error(`${file} lists ${url}, outside ${publicOrigin + expectedBaseUrl}.`);
    }
    return path;
  });
}

function collectLocalePages(locale, sitemapFile, expectedBaseUrl, expectedCounts, failures) {
  const pages = [];
  const seen = new Set();
  for (const path of sitemapPages(sitemapFile, expectedBaseUrl)) {
    const file = fileFor(path);
    if (file === null) {
      failures.push(`[${locale}] ${path}: in the sitemap, not in the build`);
      continue;
    }
    const html = readFileSync(file, 'utf8').match(/<html[^>]*>/)?.[0] ?? '';
    const id = html.match(/class="[^"]*\bdocs-doc-id-([^\s"]+)/)?.[1] ?? null;
    if (id !== null) {
      if (!expectedCounts.has(id)) {
        failures.push(`[${locale}] ${path}: doc id ${id} has no source page`);
      }
      seen.add(id);
    }
    pages.push({ locale, path, expected: id === null ? 0 : (expectedCounts.get(id) ?? 0) });
  }
  for (const id of expectedCounts.keys()) {
    if (!seen.has(id)) {
      failures.push(`[${locale}] ${id}.md: no page in the sitemap`);
    }
  }
  return pages;
}

async function checkOfflineBundle(offlineDir) {
  const root = resolve(offlineDir);
  const targets = [
    { locale: 'en', file: join(root, 'index.html'), heading: 'Graft documentation', switcherHref: 'ja/index.html' },
    { locale: 'ja', file: join(root, 'ja', 'index.html'), heading: 'Graft ドキュメント', switcherHref: '../index.html' },
  ];
  const failures = [];
  const profile = mkdtempSync(join(tmpdir(), 'graft-offline-check-'));
  const browser = launch(options.browser, profile);
  try {
    await browser.send('Browser.getVersion').then((version) => console.log(`${version.product}, offline file:// check`));
    for (const target of targets) {
      if (!existsSync(target.file)) {
        failures.push(`[${target.locale}] missing ${target.file}`);
        continue;
      }
      const { browserContextId } = await browser.send('Target.createBrowserContext');
      const errors = [];
      let listener = null;
      try {
        const { targetId } = await browser.send('Target.createTarget', { url: 'about:blank', browserContextId });
        const { sessionId } = await browser.send('Target.attachToTarget', { targetId, flatten: true });
        listener = (message) => {
          const error = message.sessionId === sessionId ? pageError(message) : null;
          if (error !== null) {
            errors.push(error.replace(/\s+/g, ' ').slice(0, 300));
          }
        };
        browser.listeners.add(listener);
        const send = (method, params) => browser.send(method, params, sessionId);
        await send('Page.enable');
        await send('Runtime.enable');
        await send('Log.enable');
        await send('Page.addScriptToEvaluateOnNewDocument', { source: observer });
        const url = pathToFileURL(target.file).href;
        const started = performance.now();
        await send('Page.navigate', { url });
        const offlineProbe = `(() => ({
          hydrated: document.documentElement.dataset.hasHydrated === 'true',
          h1: document.querySelector('h1')?.textContent?.trim() ?? null,
          drawn: [...document.querySelectorAll('.docusaurus-mermaid-container')].map((c) => c.querySelector('svg') !== null),
          switcherHref: [...document.querySelectorAll('nav a')].map((a) => a.getAttribute('href')),
          sinceChange: performance.now() - (window.__mermaidChangedAt ?? 0),
        }))()`;
        let state = null;
        let matchedAt = null;
        while (performance.now() - started < pageLimitMs) {
          await sleep(100);
          const { result } = await send('Runtime.evaluate', { expression: offlineProbe, returnByValue: true }).catch(() => ({}));
          state = result?.value ?? null;
          if (state === null || !state.hydrated || state.h1 !== target.heading || state.drawn.length !== 1) {
            matchedAt = null;
            continue;
          }
          matchedAt ??= performance.now();
          if (performance.now() - matchedAt >= settleMs && state.sinceChange >= settleMs) {
            break;
          }
        }
        const problems = [];
        if (state === null || !state.hydrated) {
          problems.push('the page did not hydrate');
        } else {
          if (state.h1 !== target.heading) {
            problems.push(`h1 is '${state.h1}', expected '${target.heading}'`);
          }
          if (state.drawn.length !== 1 || !state.drawn[0]) {
            problems.push(`mermaid svg missing (${JSON.stringify(state.drawn)})`);
          }
          if (!state.switcherHref.includes(target.switcherHref)) {
            problems.push(`locale switcher href '${target.switcherHref}' missing from ${JSON.stringify(state.switcherHref)}`);
          }
        }
        if (errors.length > 0) {
          problems.push(`page errors: ${errors.slice(0, 5).join(' | ')}`);
        }
        const status = problems.length === 0 ? 'ok  ' : 'FAIL';
        console.log(`${status} offline [${target.locale}] ${target.file}${problems.length === 0 ? '' : `: ${problems.join('; ')}`}`);
        if (problems.length > 0) {
          failures.push(`[${target.locale}] ${problems.join('; ')}`);
        }
      } finally {
        if (listener !== null) {
          browser.listeners.delete(listener);
        }
        await browser.send('Target.disposeBrowserContext', { browserContextId }).catch(() => {});
      }
    }
  } finally {
    try {
      await browser.close();
    } catch (error) {
      console.error(`check-mermaid: warning: browser close failed: ${error.message}`);
    }
    try {
      rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 });
    } catch (error) {
      console.error(`check-mermaid: warning: profile cleanup failed: ${error.message}`);
    }
  }
  if (failures.length > 0) {
    console.error(failures.map((failure) => `- ${failure}`).join('\n'));
    process.exitCode = 1;
  }
}

async function main() {
  if (options.offline !== undefined) {
    await checkOfflineBundle(options.offline);
    return;
  }
  const failures = [];
  const enCounts = readSources(enSourceRoot);
  const jaOwnCounts = readSources(jaSourceRoot);
  const jaCounts = new Map(enCounts);
  for (const [id, count] of jaOwnCounts) {
    jaCounts.set(id, count);
  }

  const locales = [
    { name: 'en', sitemap: join(build, 'sitemap.xml'), baseUrl: rootBaseUrl, counts: enCounts },
    { name: 'ja', sitemap: join(build, 'ja', 'sitemap.xml'), baseUrl: `${rootBaseUrl}ja/`, counts: jaCounts },
  ];

  const pages = locales.flatMap((loc) => collectLocalePages(loc.name, loc.sitemap, loc.baseUrl, loc.counts, failures));
  const sourceTotal = locales.reduce((sum, loc) => sum + [...loc.counts.values()].reduce((a, b) => a + b, 0), 0);

  const server = await serve();
  const origin = `http://127.0.0.1:${server.address().port}`;
  const profile = mkdtempSync(join(tmpdir(), 'graft-mermaid-check-'));
  const browser = launch(options.browser, profile);
  const started = performance.now();
  const totals = { light: 0, dark: 0 };
  try {
    await browser.send('Browser.getVersion').then((version) => console.log(`${version.product}, ${pages.length} locale pages`));
    const work = pages.flatMap((page) => schemes.map((scheme) => ({ page, scheme })));
    let next = 0;
    const worker = async () => {
      while (next < work.length) {
        const { page, scheme } = work[next++];
        let result = await checkPage(browser, origin + page.path, scheme, page.expected);
        let retried = '';
        if (result.timedOut) {
          console.log(`retry ${scheme.padEnd(5)} ${page.path}: ${result.problems.join('; ')}`);
          result = await checkPage(browser, origin + page.path, scheme, page.expected);
          retried = ' (retried)';
        }
        totals[scheme] += result.containers;
        const status = result.problems.length === 0 ? 'ok  ' : 'FAIL';
        const detail = result.problems.length === 0 ? '' : `: ${result.problems.join('; ')}`;
        console.log(
          `${status} ${scheme.padEnd(5)} ${page.path} ${result.containers}/${page.expected} diagrams, ` +
            `${(result.elapsed / 1000).toFixed(1)} s${retried}${detail}`,
        );
        if (result.problems.length > 0) {
          failures.push(`[${page.locale}] ${scheme} ${page.path}${retried}${detail}`);
        }
      }
    };
    await Promise.all(Array.from({ length: Math.min(jobs, work.length) }, worker));
  } finally {
    const steps = [
      () => browser.close(),
      () => {
        server.closeAllConnections();
        server.close();
      },
      () => rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 }),
    ];
    for (const step of steps) {
      try {
        await step();
      } catch (error) {
        console.error(
          `check-mermaid: warning: a cleanup step failed (this does not change the result): ${error.message}`,
        );
      }
    }
  }

  for (const scheme of schemes) {
    if (sourceTotal === 0 || totals[scheme] !== sourceTotal) {
      failures.push(`${scheme}: ${totals[scheme]} containers on the site, ${sourceTotal} mermaid blocks in the source`);
    }
  }
  const seconds = ((performance.now() - started) / 1000).toFixed(1);
  console.log(
    `${pages.length} locale pages x ${schemes.length} schemes in ${seconds} s; containers light ${totals.light}, ` +
      `dark ${totals.dark}, source ${sourceTotal}; ${failures.length} failures`,
  );
  if (failures.length > 0) {
    console.error(failures.map((failure) => `- ${failure}`).join('\n'));
    process.exitCode = 1;
  }
}

try {
  await main();
} catch (error) {
  console.error(`check-mermaid: ${error.message}`);
  process.exitCode = 1;
}
