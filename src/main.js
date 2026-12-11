const path = require('node:path');
const { spawn } = require('node:child_process');
const { createInterface } = require('node:readline');
const { deflateSync } = require('node:zlib');
const { app, BrowserWindow, ipcMain, Menu, nativeImage, screen, Tray } = require('electron');
const store = require('./store');

// Allow the click-through, non-focusable HUD window to play subtle Web Audio feedback without a click gesture.
app.commandLine.appendSwitch('autoplay-policy', 'no-user-gesture-required');

const HUD_WIDTH = 520;
const HUD_HEIGHT = 240;
const REPEAT_WINDOW_MS = 1100;
const CLIPBOARD_WINDOW_MS = 420;
const HOOK_RESTART_DELAY_MS = 1500;
const HOOK_MAX_RESTARTS = 5;
const HOOK_STABLE_MS = 10000;
const HOOK_PATH = path.join(__dirname, '..', 'native', 'KeyHook.exe');
const PRELOAD_PATH = path.join(__dirname, 'preload.js');

const demos = {
  copy: { keys: ['Ctrl', 'C'], combo: 'Ctrl+C', action: 'copy' },
  save: { keys: ['Ctrl', 'S'], combo: 'Ctrl+S', action: 'save' },
  undo: { keys: ['Ctrl', 'Z'], combo: 'Ctrl+Z', action: 'undo' },
  combo: { keys: ['Ctrl', 'Shift', 'P'], combo: 'Ctrl+Shift+P', action: 'default' },
};

let config;
let hudWin;
let settingsWin;
let tray;
let quitting = false;
let openSettingsOnReady = false;
let hookProcess;
let hookRestartTimer;
let hookRestarts = 0;
let hookRestartRequested = false;
let shortcutId = 0;
let lastShortcut;
let pendingClipboard;
const clipboardTimers = new Set();
const demoTimers = new Set();

function createWindow(options, page) {
  const win = new BrowserWindow({
    ...options,
    webPreferences: {
      preload: PRELOAD_PATH,
      contextIsolation: true,
      nodeIntegration: false,
      sandbox: true,
    },
  });
  win.webContents.setWindowOpenHandler(() => ({ action: 'deny' }));
  win.webContents.on('will-navigate', (event) => event.preventDefault());
  win.webContents.on('did-finish-load', () => win.webContents.send('config-changed', config));
  win.loadFile(path.join(__dirname, page, 'index.html')).catch((error) => {
    if (!win.isDestroyed()) console.error(`[KeyPulse] Failed to load ${page}:`, error.message);
  });
  return win;
}

function positionHud() {
  if (!hudWin) return;
  const { workArea } = screen.getDisplayNearestPoint(screen.getCursorScreenPoint());
  const width = Math.min(HUD_WIDTH, workArea.width);
  const height = Math.min(HUD_HEIGHT, workArea.height);
  const horizontalSpace = workArea.width - width;
  const verticalSpace = workArea.height - height;
  const margin = 16;
  const [vertical, horizontal = 'center'] = config.position.split('-');
  const horizontalOffsets = {
    center: Math.round(horizontalSpace / 2),
    left: Math.min(margin, horizontalSpace),
    right: Math.max(0, horizontalSpace - margin),
  };
  const verticalOffsets = {
    center: Math.round(verticalSpace / 2),
    top: Math.min(margin, verticalSpace),
    bottom: Math.max(0, verticalSpace - margin),
  };
  const x = workArea.x + Math.min(horizontalSpace, Math.max(0, horizontalOffsets[horizontal] + config.offsetX));
  const y = workArea.y + Math.min(verticalSpace, Math.max(0, verticalOffsets[vertical] + config.offsetY));
  hudWin.setBounds({ x, y, width, height });
}

function createHud() {
  hudWin = createWindow({
    width: HUD_WIDTH,
    height: HUD_HEIGHT,
    transparent: true,
    frame: false,
    resizable: false,
    movable: false,
    minimizable: false,
    maximizable: false,
    skipTaskbar: true,
    focusable: false,
    hasShadow: false,
    show: false,
    alwaysOnTop: true,
  }, 'hud');
  hudWin.setAlwaysOnTop(true, 'screen-saver');
  hudWin.setVisibleOnAllWorkspaces(true);
  hudWin.setIgnoreMouseEvents(true, { forward: true });
  hudWin.once('ready-to-show', () => hudWin.showInactive());
  hudWin.on('closed', () => { hudWin = null; });
  positionHud();
}

function showSettings() {
  if (quitting) return;
  if (settingsWin) {
    if (settingsWin.isMinimized()) settingsWin.restore();
    if (settingsWin.isVisible()) settingsWin.focus();
    return;
  }

  settingsWin = createWindow({
    width: 520,
    height: 700,
    minWidth: 460,
    minHeight: 560,
    title: 'KeyPulse',
    autoHideMenuBar: true,
    backgroundColor: '#0f1117',
    show: false,
  }, 'settings');
  settingsWin.removeMenu();
  settingsWin.once('ready-to-show', () => settingsWin.show());
  settingsWin.on('closed', () => { settingsWin = null; });
}

function pngChunk(type, data) {
  const header = Buffer.alloc(8);
  header.writeUInt32BE(data.length);
  header.write(type, 4, 'ascii');
  const payload = Buffer.concat([header.subarray(4), data]);
  let crc = 0xffffffff;
  for (const byte of payload) {
    crc ^= byte;
    for (let bit = 0; bit < 8; bit++) {
      crc = (crc >>> 1) ^ ((crc & 1) ? 0xedb88320 : 0);
    }
  }
  const checksum = Buffer.alloc(4);
  checksum.writeUInt32BE((crc ^ 0xffffffff) >>> 0);
  return Buffer.concat([header, data, checksum]);
}

function pulseDistance(x, y, points) {
  let distance = Infinity;
  for (let i = 1; i < points.length; i++) {
    const [ax, ay] = points[i - 1];
    const [bx, by] = points[i];
    const dx = bx - ax;
    const dy = by - ay;
    const projection = ((x - ax) * dx + (y - ay) * dy) / (dx * dx + dy * dy);
    const fraction = Math.max(0, Math.min(1, projection));
    distance = Math.min(distance, Math.hypot(x - ax - fraction * dx, y - ay - fraction * dy));
  }
  return distance;
}

function createTrayIcon() {
  const size = 32;
  const pulse = [[6, 17], [10, 17], [14, 10], [18, 22], [21, 15], [26, 15]];
  const stride = size * 4 + 1;
  const pixels = Buffer.alloc(stride * size);
  for (let row = 0; row < size; row++) {
    for (let col = 0; col < size; col++) {
      const x = col + 0.5;
      const y = row + 0.5;
      const cornerX = Math.max(0, Math.abs(x - 16) - 8);
      const cornerY = Math.max(0, Math.abs(y - 16) - 8);
      const alpha = Math.max(0, Math.min(1, 7.5 - Math.hypot(cornerX, cornerY)));
      const stroke = 1.8 - pulseDistance(x, y, pulse);
      const dot = 2.6 - Math.hypot(x - 26, y - 15);
      const highlight = Math.max(0, Math.min(1, Math.max(stroke, dot)));
      const shade = (size - row) / size;
      const offset = row * stride + 1 + col * 4;
      pixels[offset] = Math.round(15 + 12 * shade + 94 * highlight);
      pixels[offset + 1] = Math.round(20 + 17 * shade + 205 * highlight);
      pixels[offset + 2] = Math.round(27 + 22 * shade + 148 * highlight);
      pixels[offset + 3] = Math.round(255 * alpha);
    }
  }

  const header = Buffer.alloc(13);
  header.writeUInt32BE(size, 0);
  header.writeUInt32BE(size, 4);
  header[8] = 8;
  header[9] = 6;
  return nativeImage.createFromBuffer(Buffer.concat([
    Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]),
    pngChunk('IHDR', header),
    pngChunk('IDAT', deflateSync(pixels)),
    pngChunk('IEND', Buffer.alloc(0)),
  ]));
}

function refreshTrayMenu() {
  tray.setContextMenu(Menu.buildFromTemplate([
    { label: '开启/暂停显示', type: 'checkbox', checked: config.enabled,
      click: (item) => applyConfig(store.updateConfig({ enabled: item.checked })) },
    { label: '偏好设置...', click: showSettings },
    { label: '测试 Ctrl+C 反馈', click: () => testShortcut('copy') },
    { type: 'separator' },
    { label: '开机自动启动', type: 'checkbox', checked: config.launchAtLogin,
      click: (item) => applyConfig(store.updateConfig({ launchAtLogin: item.checked })) },
    { label: '退出 KeyPulse', click: () => app.quit() },
  ]));
}

function syncLoginItem() {
  app.setLoginItemSettings({
    name: 'KeyPulse',
    openAtLogin: config.launchAtLogin,
    path: `"${process.execPath}"`,
    args: process.defaultApp ? [`"${app.getAppPath()}"`] : [],
  });
}

function applyConfig(next) {
  const previous = config;
  config = next;
  if (previous.launchAtLogin !== config.launchAtLogin) syncLoginItem();
  if (!config.enabled || !config.clipboardConfirm) clearPendingClipboard();
  if (previous.showAllKeys !== config.showAllKeys) restartHook();
  if (previous.position !== config.position ||
      previous.offsetX !== config.offsetX || previous.offsetY !== config.offsetY) positionHud();
  refreshTrayMenu();
  sendToHud('config-changed', config);
  settingsWin?.webContents.send('config-changed', config);
  return config;
}

function sendToHud(channel, payload) {
  hudWin?.webContents.send(channel, payload);
}

function emitShortcut(event, expectClipboard) {
  const { keys, combo, action, timestamp } = event;
  const elapsed = lastShortcut ? timestamp - lastShortcut.timestamp : Infinity;
  const repeatCount = lastShortcut?.combo === combo && elapsed >= 0 && elapsed <= REPEAT_WINDOW_MS
    ? lastShortcut.repeatCount + 1
    : 1;
  const id = ++shortcutId;
  lastShortcut = { combo, timestamp, repeatCount };
  positionHud();
  sendToHud('shortcut', { id, keys, combo, action, repeatCount, timestamp, expectClipboard });
  return id;
}

function clearPendingClipboard() {
  for (const timer of clipboardTimers) clearTimeout(timer);
  clipboardTimers.clear();
  pendingClipboard = null;
}

function shouldShowShortcut({ combo, action, keys }) {
  const normalized = combo.toLowerCase();
  if (config.ignoredCombos.some((ignored) => ignored.toLowerCase() === normalized)) return false;

  const filters = config.shortcutFilters;
  if (action !== 'function_keys' && action !== 'other_combos' && Object.hasOwn(filters, action)) {
    return filters[action] === true;
  }
  if (keys.length === 1) {
    const isFunctionKey = /^(?:F(?:[1-9]|1[0-2])|PrtSc|Pause|Insert)$/.test(keys[0]);
    return !isFunctionKey || filters.function_keys === true;
  }
  return filters.other_combos === true;
}

function handleShortcut(event) {
  if (!config.enabled || event.isRepeat === true) return;
  if (!Array.isArray(event.keys) || !event.keys.length ||
      !event.keys.every((key) => typeof key === 'string') ||
      typeof event.combo !== 'string' || typeof event.action !== 'string' ||
      !Number.isFinite(event.timestamp)) return;
  if (!shouldShowShortcut(event)) return;

  const expectClipboard = config.clipboardConfirm && (event.action === 'copy' || event.action === 'cut');
  const id = emitShortcut(event, expectClipboard);
  if (!expectClipboard) return;

  // Supersede any in-flight copy/cut timer so an older press cannot overwrite a newer confirmation.
  clearPendingClipboard();
  const pending = {
    shortcutId: id,
    timestamp: event.timestamp,
    deadline: performance.now() + CLIPBOARD_WINDOW_MS,
    timer: setTimeout(() => {
      clipboardTimers.delete(pending.timer);
      if (pendingClipboard === pending) pendingClipboard = null;
      sendToHud('clipboard-unchanged', { shortcutId: id });
    }, CLIPBOARD_WINDOW_MS),
  };
  clipboardTimers.add(pending.timer);
  pendingClipboard = pending;
}

function handleClipboard({ kind, summary, preview, timestamp }) {
  const pending = pendingClipboard;
  if (!pending || performance.now() > pending.deadline ||
      !['text', 'image', 'files', 'other'].includes(kind) ||
      typeof summary !== 'string' || typeof preview !== 'string' ||
      !Number.isFinite(timestamp) || timestamp < pending.timestamp) return;

  clearTimeout(pending.timer);
  clipboardTimers.delete(pending.timer);
  pendingClipboard = null;
  sendToHud('clipboard-confirmed', {
    shortcutId: pending.shortcutId,
    kind,
    summary,
    preview: config.showClipboardPreview ? preview : '',
    timestamp,
  });
}

function testShortcut(kind) {
  if (typeof kind !== 'string' || !Object.hasOwn(demos, kind)) return;
  const id = emitShortcut({ ...demos[kind], timestamp: Date.now() }, kind === 'copy');
  if (kind !== 'copy') return;

  const timer = setTimeout(() => {
    demoTimers.delete(timer);
    sendToHud('clipboard-confirmed', {
      shortcutId: id,
      kind: 'text',
      summary: '28 字',
      preview: 'KeyPulse 实时快捷键反馈已就绪 ✨',
      timestamp: Date.now(),
    });
  }, 180);
  demoTimers.add(timer);
}

function startHook() {
  const child = spawn(HOOK_PATH, config.showAllKeys ? ['--all-keys'] : [], {
    stdio: ['pipe', 'pipe', 'pipe'],
    windowsHide: true,
  });
  hookProcess = child;
  child.stdout.setEncoding('utf8');
  child.stderr.resume();

  let readyAt;
  const lines = createInterface({ input: child.stdout, crlfDelay: Infinity });
  lines.on('line', (line) => {
    if (quitting || hookRestartRequested) return;
    let event;
    try {
      event = JSON.parse(line);
    } catch {
      return;
    }
    if (!event || typeof event !== 'object') return;

    switch (event.type) {
      case 'ready':
        readyAt ??= performance.now();
        break;
      case 'shortcut':
        handleShortcut(event);
        break;
      case 'clipboard':
        handleClipboard(event);
        break;
    }
  });
  child.on('error', (error) => console.error('[KeyPulse] KeyHook:', error.message));
  child.once('close', () => {
    lines.close();
    hookProcess = null;
    if (quitting) return;
    if (hookRestartRequested) {
      hookRestartRequested = false;
      startHook();
      return;
    }
    if (readyAt !== undefined && performance.now() - readyAt >= HOOK_STABLE_MS) hookRestarts = 0;
    if (hookRestarts >= HOOK_MAX_RESTARTS) return;

    hookRestarts++;
    hookRestartTimer = setTimeout(() => {
      hookRestartTimer = null;
      startHook();
    }, HOOK_RESTART_DELAY_MS);
  });
}

function restartHook() {
  clearTimeout(hookRestartTimer);
  hookRestartTimer = null;
  hookRestarts = 0;
  if (!hookProcess) {
    startHook();
  } else if (!hookRestartRequested) {
    hookRestartRequested = true;
    hookProcess.kill();
  }
}

function isAppRenderer(event) {
  return (event.sender === hudWin?.webContents || event.sender === settingsWin?.webContents) &&
    event.senderFrame === event.sender.mainFrame;
}

function registerIpc() {
  const handlers = {
    'get-config': () => store.getConfig(),
    'update-config': (partial) => applyConfig(store.updateConfig(partial)),
    'reset-config': () => applyConfig(store.resetConfig()),
  };
  for (const [channel, handler] of Object.entries(handlers)) {
    ipcMain.handle(channel, (event, ...args) => {
      if (!isAppRenderer(event)) throw new Error('Unexpected renderer');
      return handler(...args);
    });
  }
  ipcMain.on('test-shortcut', (event, kind) => {
    if (isAppRenderer(event)) testShortcut(kind);
  });
}

if (!app.requestSingleInstanceLock()) {
  app.quit();
} else {
  app.on('second-instance', () => {
    if (app.isReady()) showSettings();
    else openSettingsOnReady = true;
  });
  app.on('window-all-closed', () => {});
  app.on('before-quit', () => {
    quitting = true;
    clearTimeout(hookRestartTimer);
    clearPendingClipboard();
    for (const timer of demoTimers) clearTimeout(timer);
    demoTimers.clear();
    hookProcess?.kill();
  });
  app.whenReady().then(() => {
    if (quitting) return;
    config = store.getConfig();
    registerIpc();
    createHud();
    tray = new Tray(createTrayIcon());
    tray.setToolTip('KeyPulse — 实时快捷键反馈');
    tray.on('click', showSettings);
    refreshTrayMenu();
    syncLoginItem();
    startHook();
    if (openSettingsOnReady) showSettings();
  }).catch((error) => {
    console.error('[KeyPulse] Startup failed:', error);
    app.quit();
  });
}
