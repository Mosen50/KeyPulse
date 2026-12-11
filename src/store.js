const fs = require('node:fs');
const path = require('node:path');
const { app } = require('electron');

const defaults = Object.freeze({
  enabled: true,
  theme: 'obsidian',
  position: 'bottom-center',
  offsetX: 0,
  offsetY: 0,
  scale: 1.0,
  opacity: 0.96,
  borderRadius: 20,
  glassIntensity: 0.8,
  density: 'comfortable',
  showActionLabel: true,
  showRepeatBadge: true,
  durationMs: 1800,
  clipboardConfirm: true,
  showClipboardPreview: true,
  soundEnabled: true,
  soundVolume: 0.35,
  soundStyle: 'soft',
  showAllKeys: false,
  launchAtLogin: false,
  shortcutFilters: Object.freeze({
    copy: true,
    cut: true,
    paste: true,
    undo: true,
    redo: true,
    save: true,
    select_all: true,
    find: true,
    close: true,
    screenshot: true,
    clipboard_history: true,
    switch_app: true,
    lock: true,
    function_keys: true,
    other_combos: true,
  }),
  ignoredCombos: Object.freeze([]),
});

const choices = {
  theme: ['obsidian', 'porcelain', 'neon', 'minimal', 'liquid-glass', 'liquid-glass-dark'],
  position: [
    'top-left', 'top-center', 'top-right',
    'center-left', 'center', 'center-right',
    'bottom-left', 'bottom-center', 'bottom-right',
  ],
  density: ['compact', 'comfortable', 'spacious'],
  soundStyle: ['soft', 'glass', 'mechanical'],
};

const ranges = {
  offsetX: [-400, 400],
  offsetY: [-400, 400],
  scale: [0.7, 1.5],
  opacity: [0.4, 1.0],
  borderRadius: [10, 28],
  glassIntensity: [0.2, 1.0],
  durationMs: [600, 5000],
  soundVolume: [0, 1],
};
const integerFields = new Set(['offsetX', 'offsetY', 'borderRadius']);
const MAX_IGNORED_COMBOS = 64;

let config;

function configPath() {
  return path.join(app.getPath('userData'), 'config.json');
}

function mergeShortcutFilters(input, fallback) {
  if (!input || typeof input !== 'object' || Array.isArray(input)) return fallback;

  const result = { ...fallback };
  for (const key of Object.keys(defaults.shortcutFilters)) {
    if (Object.hasOwn(input, key) && typeof input[key] === 'boolean') result[key] = input[key];
  }
  return result;
}

function normalizeIgnoredCombos(input) {
  const result = [];
  const seen = new Set();
  for (const value of input) {
    if (typeof value !== 'string') continue;
    const combo = value.trim();
    const normalized = combo.toLowerCase();
    if (!combo || seen.has(normalized)) continue;
    seen.add(normalized);
    result.push(combo);
    if (result.length === MAX_IGNORED_COMBOS) break;
  }
  return result;
}

function validate(input, fallback) {
  const result = { ...fallback };
  if (!input || typeof input !== 'object' || Array.isArray(input)) return result;

  for (const key of Object.keys(defaults)) {
    if (!Object.hasOwn(input, key)) continue;
    const value = input[key];

    switch (typeof defaults[key]) {
      case 'boolean':
        if (typeof value === 'boolean') result[key] = value;
        break;
      case 'string':
        if (key === 'position' && value === 'center-center') result[key] = 'center';
        else if (choices[key].includes(value)) result[key] = value;
        break;
      case 'number':
        if (Number.isFinite(value)) {
          const [min, max] = ranges[key];
          const clamped = Math.min(max, Math.max(min, value));
          result[key] = integerFields.has(key) ? Math.round(clamped) : clamped;
        }
        break;
      case 'object':
        if (key === 'shortcutFilters') result[key] = mergeShortcutFilters(value, fallback[key]);
        if (key === 'ignoredCombos' && Array.isArray(value)) result[key] = normalizeIgnoredCombos(value);
        break;
    }
  }
  return result;
}

function getConfig() {
  if (!config) {
    try {
      config = validate(JSON.parse(fs.readFileSync(configPath(), 'utf8')), defaults);
    } catch {
      config = { ...defaults };
    }
  }
  return structuredClone(config);
}

function saveConfig(next) {
  const file = configPath();
  const temporaryFile = `${file}.tmp`;
  fs.mkdirSync(path.dirname(file), { recursive: true });
  try {
    fs.writeFileSync(temporaryFile, `${JSON.stringify(next, null, 2)}\n`, 'utf8');
    fs.renameSync(temporaryFile, file);
  } catch (error) {
    try {
      fs.rmSync(temporaryFile, { force: true });
    } catch {
      // Keep the original persistence error.
    }
    throw error;
  }
  config = next;
  return getConfig();
}

function updateConfig(partial) {
  return saveConfig(validate(partial, getConfig()));
}

function resetConfig() {
  return saveConfig({ ...defaults });
}

module.exports = { getConfig, updateConfig, resetConfig };
