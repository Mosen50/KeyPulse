const { contextBridge, ipcRenderer } = require('electron');

function subscribe(channel, callback) {
  if (typeof callback !== 'function') throw new TypeError('Expected a callback');
  const listener = (_event, payload) => callback(payload);
  ipcRenderer.on(channel, listener);
  return () => {
    ipcRenderer.removeListener(channel, listener);
  };
}

contextBridge.exposeInMainWorld('keypulse', {
  onShortcut: (callback) => subscribe('shortcut', callback),
  onClipboardConfirmed: (callback) => subscribe('clipboard-confirmed', callback),
  onClipboardUnchanged: (callback) => subscribe('clipboard-unchanged', callback),
  onConfigChanged: (callback) => subscribe('config-changed', callback),
  getConfig: () => ipcRenderer.invoke('get-config'),
  updateConfig: (partial) => ipcRenderer.invoke('update-config', partial),
  testShortcut: (kind) => ipcRenderer.send('test-shortcut', kind),
  resetConfig: () => ipcRenderer.invoke('reset-config'),
});
