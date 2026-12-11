// KeyPulse WebView2 Bridge
// Exposes the exact same window.keypulse API over window.chrome.webview.

(() => {
  if (window.keypulse) return;
  const webview = window.chrome && window.chrome.webview;
  if (!webview) return;

  let nextRequestId = 1;
  const pending = new Map();
  const listeners = new Map();

  function addListener(channel, callback) {
    if (typeof callback !== 'function') throw new TypeError('Expected a callback');
    let set = listeners.get(channel);
    if (!set) {
      set = new Set();
      listeners.set(channel, set);
    }
    set.add(callback);
    return () => {
      set.delete(callback);
    };
  }

  webview.addEventListener('message', (event) => {
    let msg = event.data;
    if (typeof msg === 'string') {
      try {
        msg = JSON.parse(msg);
      } catch {
        return;
      }
    }
    if (!msg || typeof msg !== 'object') return;

    if (msg.type === 'response' && pending.has(msg.id)) {
      const { resolve, reject } = pending.get(msg.id);
      pending.delete(msg.id);
      if (msg.error) reject(new Error(msg.error));
      else resolve(msg.result);
      return;
    }

    if (msg.type === 'event' && typeof msg.channel === 'string') {
      const set = listeners.get(msg.channel);
      if (!set) return;
      for (const cb of set) {
        try {
          cb(msg.payload);
        } catch (_) {}
      }
    }
  });

  function invoke(method, ...args) {
    return new Promise((resolve, reject) => {
      const id = nextRequestId++;
      pending.set(id, { resolve, reject });
      webview.postMessage(JSON.stringify({ type: 'invoke', id, method, args }));
    });
  }

  function send(method, ...args) {
    webview.postMessage(JSON.stringify({ type: 'send', method, args }));
  }

  window.keypulse = {
    onShortcut: (cb) => addListener('shortcut', cb),
    onClipboardConfirmed: (cb) => addListener('clipboard-confirmed', cb),
    onClipboardUnchanged: (cb) => addListener('clipboard-unchanged', cb),
    onConfigChanged: (cb) => addListener('config-changed', cb),
    getConfig: () => invoke('getConfig'),
    updateConfig: (partial) => invoke('updateConfig', partial),
    resetConfig: () => invoke('resetConfig'),
    testShortcut: (kind) => send('testShortcut', kind),
  };
})();
